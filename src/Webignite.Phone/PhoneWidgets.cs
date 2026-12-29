using System.Globalization;
using Webignite.Core.Calendar;
using Webignite.Core.Mail;
using Webignite.Core.Phone;

namespace Webignite.Phone;

/// <summary>One line of a widget: a time or sender in front, what it is, and where a tap goes.</summary>
public sealed record WidgetLine(string Lead, string Text, string Opens, MailTarget? Mail = null, bool IsLate = false);

/// <summary>What a widget on the home screen shows: its heading, a few lines, and words instead when there are none.</summary>
public sealed record WidgetShown(string Heading, IReadOnlyList<WidgetLine> Lines, string More = "", string Empty = "");

/// <summary>
/// What Ignis's widgets on the home screen say, from what is on the phone. Nothing about money is ever on one, as a home
/// screen is there for anybody to see.
/// </summary>
public static class PhoneWidgets
{
    /// <summary>Lines a list widget has room for at its tallest.</summary>
    public const int MostLines = 6;

    private static CultureInfo Culture => CultureInfo.CurrentCulture;

    /// <summary>Today: what's still on in the calendar, then the tasks overdue and due today.</summary>
    public static WidgetShown Today(PhoneServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        var now = services.Now.DateTime;
        var today = DateOnly.FromDateTime(now);
        var heading = now.ToString("dddd d MMMM", Culture);
        if (services.MyWork() is not { } work)
            return new(heading, [], Empty: services.Account.IsSignedIn ? "Your tasks haven't come over yet. Open Ignis on the PC." : "Sign in from the PC, in Ignis's Settings.");
        var time = TimeOnly.FromDateTime(now);
        var entries = (services.MyCalendar() ?? []).Where(e => e.Date == today && (e.Start is null || (e.End ?? e.Start) >= time)).OrderBy(e => e.Start ?? TimeOnly.MinValue)
            .Select(e => new WidgetLine(e.Start?.ToString("t", Culture) ?? "All day", e.Title, PhonePlaces.Entry(e.Id)));
        var tasks = work.Lines.Where(l => l.Due <= today).OrderBy(l => l.Due).ThenBy(l => l.DueTime ?? TimeOnly.MaxValue)
            .Select(l => new WidgetLine(l.Due < today ? "Late" : l.DueTime?.ToString("t", Culture) ?? "Today", l.Title, PhonePlaces.Task(l.Id), IsLate: l.Due < today));
        return Cut(heading, [.. entries, .. tasks], "Nothing left today.");
    }

    /// <summary>Unread mail in every inbox, newest first.</summary>
    public static WidgetShown Mail(PhoneServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        var unread = new List<MailSummary>();
        foreach (var account in services.Store.ListMailAccounts())
        {
            var inbox = services.Store.ListMailFolders(account.Id).FirstOrDefault(f => f.Role == FolderRole.Inbox)?.Path ?? "INBOX";
            unread.AddRange(services.Store.ListMailSummaries(account.Id, inbox, 200).Where(m => !m.Seen));
        }
        var lines = unread.OrderByDescending(m => m.Date)
            .Select(m => new WidgetLine(m.From?.Display ?? "", m.Subject.Trim().Length > 0 ? m.Subject.Trim() : "(no subject)", PhonePlaces.Inbox, new MailTarget(m.AccountId, m.Folder, m.Uid))).ToList();
        return Cut(lines.Count == 0 ? "Mail" : lines.Count == 1 ? "1 unread" : $"{lines.Count} unread", lines, "All read.");
    }

    /// <summary>The next appointment with a time, today or in the week ahead: when, what, and how to join.</summary>
    public static (string When, string What, string Opens, string? Join) Next(PhoneServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        var now = services.Now.DateTime;
        var today = DateOnly.FromDateTime(now);
        var next = (services.MyCalendar() ?? []).Where(e => e.Start is not null && !e.Continues && e.Date <= today.AddDays(7) && e.Date.ToDateTime(e.End ?? e.Start.Value) > now)
            .OrderBy(e => e.Date).ThenBy(e => e.Start).FirstOrDefault();
        if (next is null)
            return ("Next up", "Nothing in the week ahead", PhonePlaces.Calendar, null);
        var day = next.Date == today ? "" : MyCalendarCopies.DayName(next.Date, today, Culture) + ", ";
        return (day + MyCalendarCopies.Times(next, Culture), next.Title, PhonePlaces.Entry(next.Id), next.JoinLink);
    }

    private static WidgetShown Cut(string heading, List<WidgetLine> lines, string empty) =>
        lines.Count > MostLines ? new(heading, [.. lines.Take(MostLines - 1)], $"and {lines.Count - MostLines + 1} more") : new(heading, lines, Empty: lines.Count == 0 ? empty : "");
}
