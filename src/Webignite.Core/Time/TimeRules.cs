using System.Globalization;
using System.Text.RegularExpressions;
using Webignite.Core.Clients;

namespace Webignite.Core.Time;

/// <summary>One line of the time totals: who or what, and how long. Value is the time at its hourly rate, or null when no rate is set for any of it.</summary>
public sealed record TimeTotal(string Label, int Minutes, string? ClientId, string? ProjectId, decimal? Value = null);

/// <summary>Reading typed times, showing them, stopping the timer and adding up a week or month.</summary>
public static partial class TimeRules
{
    /// <summary>Longest single entry: anything more is surely a typo or a timer left running overnight.</summary>
    public const int MaxMinutes = 16 * 60;

    public const string NoClient = "Not for a client";

    /// <summary>
    /// Reads "1.5", "1,5", "1:30", "90m", "90 min", "1h30", "1 h 30 min" or "2h" as minutes.
    /// A plain number is hours. Returns null for anything else, zero, or more than <see cref="MaxMinutes"/>.
    /// </summary>
    public static int? ParseMinutes(string text)
    {
        var plain = text.Trim().ToLowerInvariant().Replace(" ", "");
        if (plain.Length == 0)
            return null;
        // Worked out in decimal and checked before it becomes a whole number, so a long number typed is just too much.
        decimal? minutes = null;
        if (Number(plain) is { } hours)
            minutes = hours <= MaxMinutes ? hours * 60 : decimal.MaxValue;
        else if (Clock().Match(plain) is { Success: true } clock)
            minutes = int.Parse(clock.Groups[1].Value, CultureInfo.InvariantCulture) * 60 + int.Parse(clock.Groups[2].Value, CultureInfo.InvariantCulture);
        else if (HoursAndMinutes().Match(plain) is { Success: true } hm && (hm.Groups[1].Success || hm.Groups[2].Success)
            && Number(hm.Groups[1].Value, 0) is { } h && Number(hm.Groups[2].Value, 0) is { } m && h <= MaxMinutes && m <= MaxMinutes)
            minutes = h * 60 + m;
        return minutes is { } total && Math.Round(total) is > 0 and <= MaxMinutes and var whole ? (int)whole : null;
    }

    // A number as typed, with a comma or a dot; null when it isn't one or is too long to hold.
    private static decimal? Number(string text, decimal? empty = null) =>
        text.Length == 0 ? empty
        : decimal.TryParse(text.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value) ? value : null;

    [GeneratedRegex(@"^([0-9]{1,2}):([0-5][0-9])$")]
    private static partial Regex Clock();

    [GeneratedRegex(@"^(?:([0-9]+(?:[.,][0-9]+)?)(?:h|hr|hrs|hour|hours))?(?:([0-9]+)(?:m|min|mins|minutes)?)?$")]
    private static partial Regex HoursAndMinutes();

    /// <summary>
    /// What to say when a timer that has just stopped looks forgotten (it ran for ten hours or more), or null when it
    /// doesn't: how long it ran, what was kept, and to check it.
    /// </summary>
    public static string? LeftRunning(TimeSpan ran, int kept) => ran < TimeSpan.FromHours(10) ? null
        : $"It ran for {Format((int)Math.Min(ran.TotalMinutes, int.MaxValue))}"
            + (kept < (int)ran.TotalMinutes ? $", and {Format(kept)} is kept, the most one entry can be" : ", and all of it is kept")
            + ". Click to open Time and put it right before it is invoiced.";

    /// <summary>"45 min", "1 h", "2 h 15 min".</summary>
    public static string Format(int minutes)
    {
        var h = minutes / 60;
        var m = minutes % 60;
        return h == 0 ? $"{m} min" : m == 0 ? $"{h} h" : $"{h} h {m} min";
    }

    /// <summary>"1:05:09" for the running timer.</summary>
    public static string Clock(TimeSpan elapsed) =>
        $"{(int)elapsed.TotalHours}:{elapsed.Minutes:00}:{elapsed.Seconds:00}";

    /// <summary>
    /// Turns a stopped timer into an entry, dated the day it started. Rounds to the nearest minute, at least one.
    /// Returns null if it ran for less than 30 seconds (started by mistake).
    /// </summary>
    public static TimeEntry? Stop(RunningTimer timer, DateTimeOffset now)
    {
        var elapsed = now - timer.Started;
        if (elapsed < TimeSpan.FromSeconds(30))
            return null;
        var minutes = Math.Clamp((int)Math.Round(elapsed.TotalMinutes), 1, MaxMinutes);
        return new TimeEntry
        {
            Id = TimeEntry.NewId(),
            Date = DateOnly.FromDateTime(timer.Started.ToLocalTime().DateTime),
            Minutes = minutes,
            Note = timer.Note.Trim(),
            ClientId = timer.ClientId,
            ProjectId = timer.ClientId is null ? null : timer.ProjectId,
            Created = now,
        };
    }

    /// <summary>The periods the Time page totals over, in the order the picker shows them.</summary>
    public enum Period { ThisWeek, LastWeek, ThisMonth, LastMonth }

    /// <summary>The first and last day of a period, both included. Weeks run Monday to Sunday.</summary>
    public static (DateOnly From, DateOnly To) Range(Period period, DateOnly today)
    {
        var week = Dates.WeekStart(today);
        var month = Dates.MonthStart(today);
        return period switch
        {
            Period.LastWeek => (week.AddDays(-7), week.AddDays(-1)),
            Period.ThisMonth => (month, month.AddMonths(1).AddDays(-1)),
            Period.LastMonth => (month.AddMonths(-1), month.AddDays(-1)),
            _ => (week, week.AddDays(6)),
        };
    }

    /// <summary>Clients whose time can be invoiced: a rate on them or one of their projects. By name.</summary>
    public static IReadOnlyList<Client> Invoiceable(IEnumerable<Client> clients) =>
        clients.Where(c => c.HourlyRate is not null || c.Projects.Any(p => p.HourlyRate is not null))
            .OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>
    /// Totals per client, and per project under each client, biggest first. Time not for a client is one line at the end.
    /// Labels read "Karoo Coffee Roasters" or "Karoo Coffee Roasters: New website".
    /// </summary>
    public static IReadOnlyList<TimeTotal> Totals(IEnumerable<TimeEntry> entries, IReadOnlyList<Client> clients)
    {
        var byId = clients.ToDictionary(c => c.Id);
        var lines = new List<TimeTotal>();
        var list = entries.ToList();
        foreach (var client in list.Where(e => e.ClientId is not null).GroupBy(e => e.ClientId!).OrderByDescending(g => g.Sum(e => e.Minutes)))
        {
            var known = byId.GetValueOrDefault(client.Key);
            var name = known?.Name ?? "A removed client";
            lines.Add(new TimeTotal(name, client.Sum(e => e.Minutes), client.Key, null, Worth(client, clients).Value));
            foreach (var project in client.Where(e => e.ProjectId is not null).GroupBy(e => e.ProjectId!).OrderByDescending(g => g.Sum(e => e.Minutes)))
            {
                var projectName = known?.Projects.FirstOrDefault(p => p.Id == project.Key)?.Name ?? "A removed project";
                lines.Add(new TimeTotal($"{name}: {projectName}", project.Sum(e => e.Minutes), client.Key, project.Key, Worth(project, clients).Value));
            }
        }
        var loose = list.Where(e => e.ClientId is null).Sum(e => e.Minutes);
        if (loose > 0)
            lines.Add(new TimeTotal(NoClient, loose, null, null));
        return lines;
    }

    /// <summary>"Karoo Coffee Roasters", "Karoo Coffee Roasters: New website" or "Not for a client".</summary>
    public static string Describe(TimeEntry entry, IReadOnlyList<Client> clients)
    {
        if (entry.ClientId is null)
            return NoClient;
        var client = clients.FirstOrDefault(c => c.Id == entry.ClientId);
        var name = client?.Name ?? "A removed client";
        var project = entry.ProjectId is null ? null : client?.Projects.FirstOrDefault(p => p.Id == entry.ProjectId)?.Name;
        return project is null ? name : $"{name}: {project}";
    }
}
