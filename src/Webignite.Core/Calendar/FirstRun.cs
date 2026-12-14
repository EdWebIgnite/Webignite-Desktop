using Webignite.Core.Tools;

namespace Webignite.Core.Calendar;

/// <summary>What the first-run card asks: who you are, who you work for, their time zone and yours, and your hours.</summary>
public sealed record FirstRunAnswers
{
    public string MyName { get; init; } = "";

    /// <summary>The people whose diaries you keep, as typed: "Sam Mercer, Alex Mercer".</summary>
    public string WorkFor { get; init; } = "";

    /// <summary>A shared family diary as well.</summary>
    public bool FamilyDiary { get; init; }

    /// <summary>Your working hours, typed in their time: "11:00" and "15:00".</summary>
    public string Start { get; init; } = "";
    public string End { get; init; } = "";

    public string TheirZone { get; init; } = "Europe/London";
    public string MyZone { get; init; } = "Africa/Johannesburg";
}

/// <summary>
/// The first time Webignite opens on real data: a short card that asks who you are and who you work for, so the
/// Planner can stop saying "Me", the diaries have a calendar each, and the hours you work show in the right zone.
/// Everything can be changed later in Settings; Skip leaves things as they are.
/// </summary>
public static class FirstRun
{
    /// <summary>The time zones offered, the common ones for working with the UK from abroad first.</summary>
    public static readonly IReadOnlyList<(string Id, string Name)> Zones = WithThisPc(
    [
        ("Europe/London", "UK"), ("Africa/Johannesburg", "South Africa"), ("Europe/Dublin", "Ireland"), ("Europe/Paris", "Central Europe"),
        ("Asia/Dubai", "Dubai"), ("America/New_York", "US Eastern"), ("America/Los_Angeles", "US Pacific"), ("Australia/Sydney", "Sydney"),
    ], TimeZones.Pc);

    /// <summary>The zones offered, with this PC's own added at the end when it isn't one of them, so it can always be picked.</summary>
    internal static IReadOnlyList<(string Id, string Name)> WithThisPc(IReadOnlyList<(string Id, string Name)> zones, string pc) =>
        zones.Any(z => z.Id == pc) ? zones : [.. zones, (pc, TimeZones.Label(pc))];

    private static readonly string[] Colours = ["blue", "green", "purple", "orange", "teal", "indigo"];

    /// <summary>The name and diaries to keep, or why not. Calendars are one per person typed, then the family one.</summary>
    public static (string? MyName, DiarySettings? Diaries, string? Problem) Read(FirstRunAnswers answers, DiarySettings current)
    {
        var name = answers.MyName.Trim();
        if (name.Length == 0)
            return (null, null, "Write your name, as the people you work for know you.");
        var people = answers.WorkFor.Split([',', ';', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (people.Count == 0)
            return (null, null, "Write who you work for, with commas between them: Sam Mercer, Alex Mercer.");
        if (QuickCapture.Time(answers.Start) is not { } start || QuickCapture.Time(answers.End) is not { } end)
            return (null, null, "Write your hours like 11:00 and 15:00, in their time.");
        if (end <= start)
            return (null, null, "Your hours end before they start. Write them like 11:00 and 15:00.");
        if (!Zones.Any(z => z.Id == answers.TheirZone) || !Zones.Any(z => z.Id == answers.MyZone))
            return (null, null, "Pick both time zones from the lists.");

        var calendars = new List<DiaryCalendar>();
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var person in people)
        {
            var first = person.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
            var key = KeyOf(first);
            for (var n = 2; !keys.Add(key); n++)
                key = KeyOf(first) + n;
            calendars.Add(new DiaryCalendar(key, first, Colours[(calendars.Count) % Colours.Length]));
        }
        if (answers.FamilyDiary)
            calendars.Add(new DiaryCalendar(keys.Add("family") ? "family" : "family-diary", "Family", "pink", Family: true));
        return (name, current with
        {
            Calendars = calendars,
            WorkStart = start,
            WorkEnd = end,
            TheirZone = answers.TheirZone,
            MyZone = answers.MyZone,
        }, null);
    }

    /// <summary>
    /// The people you work for, one per diary, sharing its key and colour, so a diary's meetings and a person's tasks
    /// line up. Someone already set up keeps their own colour.
    /// </summary>
    public static IReadOnlyList<Projects.Principal> People(DiarySettings diaries, IReadOnlyList<Projects.Principal> before) =>
        [.. diaries.Calendars.Select(c => before.FirstOrDefault(p => p.Id == c.Key) is { } kept
            ? kept with { Name = c.Name, Family = c.Family }
            : new Projects.Principal(c.Key, c.Name, c.Colour, c.Family))];

    private static string KeyOf(string name)
    {
        var key = new string([.. name.ToLowerInvariant().Where(char.IsLetterOrDigit)]);
        return key.Length > 0 ? key : "diary";
    }
}
