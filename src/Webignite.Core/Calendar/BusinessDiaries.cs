using Webignite.Core.Tools;

namespace Webignite.Core.Calendar;

/// <summary>What Settings, Diaries and hours asks when the personal assistant tools are off.</summary>
public sealed record DiaryAnswers
{
    public string MyName { get; init; } = "";

    /// <summary>The diaries, as typed: "Eddie, Annelie". Empty is fine: no diaries yet.</summary>
    public string Diaries { get; init; } = "";

    /// <summary>The working day, typed: "08:00" and "16:00".</summary>
    public string Start { get; init; } = "";
    public string End { get; init; } = "";

    /// <summary>The one time zone the diaries and the working day are in (IANA name).</summary>
    public string Zone { get; init; } = "Africa/Johannesburg";
}

/// <summary>
/// The diaries for a business rather than a personal assistant: a diary per name typed, one time zone and the
/// working day, with nobody to "work for" and no family diary. A diary that keeps its name keeps everything else
/// too (its key, colour, family mark and Google calendar), so editing the list never unhooks Google.
/// </summary>
public static class BusinessDiaries
{
    private static readonly string[] Colours = ["blue", "green", "purple", "orange", "teal", "indigo"];

    /// <summary>
    /// The answers filled from what is saved now. Hours set up by the assistant's card are in the diaries' zone, so
    /// they are shown as your own clock reads them on <paramref name="today"/>, the one zone kept from now on.
    /// </summary>
    public static DiaryAnswers From(string myName, DiarySettings diaries, DateOnly today) => new()
    {
        MyName = myName,
        Diaries = string.Join(", ", diaries.Calendars.Select(c => c.Name)),
        Start = Calendar.Diaries.InMyTime(today, diaries.WorkStart, diaries).ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture),
        End = Calendar.Diaries.InMyTime(today, diaries.WorkEnd, diaries).ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture),
        Zone = diaries.MyZone,
    };

    /// <summary>The name and diaries to keep, or why not.</summary>
    public static (string? MyName, DiarySettings? Diaries, string? Problem) Read(DiaryAnswers answers, DiarySettings current)
    {
        var name = answers.MyName.Trim();
        if (name.Length == 0)
            return (null, null, "Write your name.");
        if (QuickCapture.Time(answers.Start) is not { } start || QuickCapture.Time(answers.End) is not { } end)
            return (null, null, "Write your hours like 08:00 and 16:00.");
        if (end <= start)
            return (null, null, "Your hours end before they start. Write them like 08:00 and 16:00.");
        if (!FirstRun.Zones.Any(z => z.Id == answers.Zone))
            return (null, null, "Pick your time zone from the list.");

        var names = answers.Diaries.Split([',', ';', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var calendars = new List<DiaryCalendar>();
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var kept in names.Select(n => Same(current, n)).OfType<DiaryCalendar>())
            keys.Add(kept.Key);
        foreach (var typed in names)
        {
            if (Same(current, typed) is { } kept)
            {
                calendars.Add(kept);
                continue;
            }
            var first = KeyOf(typed.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0]);
            var key = first;
            for (var n = 2; !keys.Add(key); n++)
                key = first + n;
            calendars.Add(new DiaryCalendar(key, typed, Colours[calendars.Count % Colours.Length]));
        }
        return (name, current with { Calendars = calendars, WorkStart = start, WorkEnd = end, TheirZone = answers.Zone, MyZone = answers.Zone }, null);
    }

    private static DiaryCalendar? Same(DiarySettings current, string name) =>
        current.Calendars.FirstOrDefault(c => c.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    private static string KeyOf(string name)
    {
        var key = new string([.. name.ToLowerInvariant().Where(char.IsLetterOrDigit)]);
        return key.Length > 0 ? key : "diary";
    }
}
