using System.Globalization;
using Webignite.Core.Calendar;
using Webignite.Core.Mail;

namespace Webignite.Core.Alerts;

/// <summary>The morning sweep's time, days and steps. Kept on this PC.</summary>
public sealed record MorningSweepSettings
{
    public bool On { get; init; } = true;

    /// <summary>When it runs, on this PC's clock.</summary>
    public TimeOnly At { get; init; } = new(8, 0);

    /// <summary>The days it runs on: Monday to Friday unless changed.</summary>
    public IReadOnlyList<DayOfWeek> Days { get; init; } =
        [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday];

    /// <summary>Sorts every mailbox's inbox into the triage groups, as Sort into groups does.</summary>
    public bool SortInbox { get; init; } = true;

    /// <summary>Lists sent mail that asked something and has had no answer.</summary>
    public bool GoneQuiet { get; init; } = true;

    /// <summary>Days with no answer before a sent mail counts as gone quiet.</summary>
    public int QuietAfterDays { get; init; } = Unanswered.DefaultDays;

    /// <summary>Checks today's and tomorrow's diaries, and the next two weeks for clashes.</summary>
    public bool DiaryCheck { get; init; } = true;

    /// <summary>Matches receipts in mail to card spends still wanting one.</summary>
    public bool Receipts { get; init; } = true;

    /// <summary>Lists people with a Keep in touch choice who haven't been in touch for that long.</summary>
    public bool KeepInTouch { get; init; } = true;

    /// <summary>Lists the next working day's meetings with a brief ready for each (<see cref="MeetingBriefs"/>).</summary>
    public bool MeetingBriefs { get; init; } = true;
}

/// <summary>Someone due to be in touch with, as the card lists them: who, their address, and when it last was.</summary>
public sealed record TouchPerson(string PersonId, string Name, string? Email, DateOnly? Last);

/// <summary>A meeting the morning sweep has a brief ready for: which, what, and when (in the diaries' time).</summary>
public sealed record BriefMeeting(string EventId, string Title, DateOnly Date, TimeOnly? Start);

/// <summary>How many mails a run put in each group.</summary>
public sealed record GroupCount(string Keyword, int Count);

/// <summary>A mail a run put in a group, so Undo takes off only what it added.</summary>
public sealed record SortedMail(string AccountId, string Folder, uint Uid, string Keyword);

/// <summary>A sent mail gone quiet, as the card lists it.</summary>
public sealed record QuietMail(string AccountId, string Folder, uint Uid, string? MessageId, string To, string? ToAddress, string Subject, DateTimeOffset Sent, int Days, bool Nudged);

/// <summary>A diary problem the run found: what, which day, and the meetings it is about.</summary>
public sealed record DiaryProblem(DiaryFlagKind Kind, DateOnly Date, string Text, IReadOnlyList<string> EventIds);

/// <summary>A receipt matched from mail: the spend, the mail and its file, how sure, and the receipt the spend had before (for Undo).</summary>
public sealed record ReceiptFound
{
    public required string EntryId { get; init; }
    public required DateOnly EntryDate { get; init; }
    public string? Party { get; init; }
    /// <summary>The bank's own text when the spend was renamed at import (<see cref="MoneyEntry.Original"/>); null when the party is it.</summary>
    public string? Original { get; init; }
    public decimal Amount { get; init; }
    public required string AccountId { get; init; }
    public required string Folder { get; init; }
    public uint Uid { get; init; }
    public int Attachment { get; init; }
    public string FileName { get; init; } = "";
    public string MailKey { get; init; } = "";
    public string From { get; init; } = "";
    public string Why { get; init; } = "";
}

/// <summary>What the morning sweep did and found on one day, for My day's Your morning card, Overview and the connector.</summary>
public sealed record MorningResult
{
    public DateOnly Day { get; init; }
    public DateTimeOffset At { get; init; }

    /// <summary>Dismissed for today: the card goes until tomorrow's run.</summary>
    public bool Dismissed { get; init; }

    /// <summary>The "ready" note has been shown (or wasn't wanted), so it isn't shown again.</summary>
    public bool Told { get; init; }

    public bool Sorted { get; init; }
    public IReadOnlyList<GroupCount> Groups { get; init; } = [];
    public IReadOnlyList<SortedMail> SortedMail { get; init; } = [];
    public bool SortUndone { get; init; }

    /// <summary>Why a step couldn't run, e.g. a mailbox that couldn't be reached.</summary>
    public IReadOnlyList<string> Problems { get; init; } = [];

    public bool QuietChecked { get; init; }
    public IReadOnlyList<QuietMail> Quiet { get; init; } = [];

    public bool DiaryChecked { get; init; }
    public IReadOnlyList<DiaryProblem> Diary { get; init; } = [];

    public bool ReceiptsChecked { get; init; }

    /// <summary>Receipts kept straight away (sure matches).</summary>
    public IReadOnlyList<ReceiptFound> Kept { get; init; } = [];
    public bool KeptUndone { get; init; }

    /// <summary>
    /// This result of a run again on the same day, with what the earlier run sorted and kept and wasn't undone since, so
    /// Undo still takes all of it off.
    /// </summary>
    public MorningResult After(MorningResult earlier)
    {
        if (earlier.Day != Day)
            return this;
        var sorted = earlier.SortUndone ? SortedMail
            : [.. earlier.SortedMail.Where(e => !SortedMail.Any(s => (s.AccountId, s.Folder, s.Uid) == (e.AccountId, e.Folder, e.Uid))), .. SortedMail];
        return this with
        {
            Sorted = Sorted || sorted.Count > 0,
            SortedMail = sorted,
            Groups = [.. sorted.GroupBy(s => s.Keyword).Select(g => new GroupCount(g.Key, g.Count()))],
            Kept = earlier.KeptUndone ? Kept : [.. earlier.Kept.Where(e => !Kept.Any(k => k.EntryId == e.EntryId)), .. Kept],
        };
    }

    /// <summary>Less sure matches, to check with Use this or Not this.</summary>
    public IReadOnlyList<ReceiptFound> ToCheck { get; init; } = [];

    public bool TouchChecked { get; init; }

    /// <summary>People with a Keep in touch choice not in touch for that long.</summary>
    public IReadOnlyList<TouchPerson> Touch { get; init; } = [];

    /// <summary>Whether the briefs step ran, and the meetings on the next working day it found worth a brief.</summary>
    public bool BriefsChecked { get; init; }
    public IReadOnlyList<BriefMeeting> Briefs { get; init; } = [];

    public int SortedCount => Groups.Sum(g => g.Count);
}

/// <summary>
/// When the morning sweep runs: once a day at the time chosen (08:00 unless changed) on the days chosen (Monday to
/// Friday), on this PC's clock. If Webignite wasn't open then, it runs at the first start or wake after it that day,
/// unless the working day is already over (with Keep quiet outside my working day on). Never twice a day: the day
/// of the last run is kept as yyyy-MM-dd.
/// </summary>
public static class MorningSweepSchedule
{
    /// <summary>Whether the morning sweep should run now.</summary>
    /// <param name="last">The day it last ran, on this PC's clock.</param>
    public static bool Due(MorningSweepSettings settings, DateOnly? last, DateTimeOffset now, SweepSettings sweep, DiarySettings diaries)
    {
        if (!settings.On || settings.Days.Count == 0)
            return false;
        var local = now.ToLocalTime();
        var today = DateOnly.FromDateTime(local.DateTime);
        if (last >= today || !settings.Days.Contains(today.DayOfWeek))
            return false;
        if (TimeOnly.FromDateTime(local.DateTime) < settings.At)
            return false;
        // Too late: the working day is over, so today's would only be read tomorrow.
        return !(sweep.QuietOutsideHours && PastDayEnd(diaries, now));
    }

    /// <summary>Whether the working day (in the diaries' time) has ended for today.</summary>
    public static bool PastDayEnd(DiarySettings diaries, DateTimeOffset now)
    {
        var time = TimeOnly.FromDateTime(Sweeps.TheirTime(diaries, now).DateTime);
        return diaries.WorkStart <= diaries.WorkEnd ? time >= diaries.WorkEnd : time >= diaries.WorkEnd && time < diaries.WorkStart;
    }

    /// <summary>The next time it runs after now, for Settings to say; null when it is off.</summary>
    public static DateTimeOffset? Next(MorningSweepSettings settings, DateOnly? last, DateTimeOffset now)
    {
        if (!settings.On || settings.Days.Count == 0)
            return null;
        var local = now.ToLocalTime();
        var today = DateOnly.FromDateTime(local.DateTime);
        for (var day = today; day <= today.AddDays(7); day = day.AddDays(1))
        {
            if (!settings.Days.Contains(day.DayOfWeek) || day <= last)
                continue;
            var at = new DateTimeOffset(day.ToDateTime(settings.At), local.Offset);
            if (at > local)
                return at;
        }
        return null;
    }

    /// <summary>The day kept as the last run, read back; null when there is none or it can't be read.</summary>
    public static DateOnly? ReadLast(string? kept) =>
        DateOnly.TryParseExact(kept, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null;

    public static string ShowLast(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>The days as Settings shows them, Monday first.</summary>
    public static IReadOnlyList<DayOfWeek> Week { get; } =
        [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday];

    /// <summary>The time as typed in Settings, "08:00" or "8"; null when it can't be read.</summary>
    public static TimeOnly? ReadTime(string typed) =>
        TimeOnly.TryParseExact(typed.Trim(), ["H:mm", "HH:mm", "%H", "HH"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) ? time : null;
}

/// <summary>The lines of the Your morning card, from a run's result.</summary>
public static class MorningLines
{
    /// <summary>
    /// How each group reads after a count: "4 quote requests", "1 support", "2 invoices and payments", "3 meetings
    /// and calls", "3 need a decision", "17 FYI"; a group of the person's own by its name.
    /// </summary>
    public static string GroupWords(string keyword, int count, IReadOnlyList<TriageGroupDef>? groups = null) => (Triage.Normalize(keyword), count == 1) switch
    {
        (Triage.Quotes, true) => "1 quote request",
        (Triage.Quotes, false) => $"{count} quote requests",
        (Triage.Support, _) => $"{count} support",
        (Triage.Money, _) => $"{count} invoices and payments",
        (Triage.Meetings, true) => "1 meeting or call",
        (Triage.Meetings, false) => $"{count} meetings and calls",
        (Triage.Decision, true) => "1 needs a decision",
        (Triage.Decision, false) => $"{count} need a decision",
        (Triage.Family, _) => $"{count} family",
        (Triage.Fyi, _) => $"{count} FYI",
        _ => $"{count} {Triage.Name(keyword, groups).ToLowerInvariant()}",
    };

    /// <summary>"Sorted 23 mails: 4 want time, 2 want money, 3 need a decision", or null when the step was off.</summary>
    public static string? Sorting(MorningResult result, IReadOnlyList<TriageGroupDef>? groups = null)
    {
        if (!result.Sorted)
            return null;
        if (result.SortUndone)
            return "The sorting was undone";
        if (result.SortedCount == 0)
            return "The inbox was sorted already";
        var order = (groups ?? Triage.Groups(null, family: true)).Select(g => g.Keyword).ToList();
        var counted = result.Groups.Where(g => g.Count > 0).OrderBy(g => order.IndexOf(Triage.Normalize(g.Keyword)) is var i and >= 0 ? i : 99).Select(g => GroupWords(g.Keyword, g.Count, groups));
        return $"Sorted {Wording.Count(result.SortedCount, "mail")}: {string.Join(", ", counted)}";
    }

    /// <summary>"3 mails have gone quiet", or null when the step was off or found none.</summary>
    public static string? Quiet(MorningResult result) => !result.QuietChecked || result.Quiet.Count == 0 ? null
        : result.Quiet.Count == 1 ? "1 mail has gone quiet" : $"{result.Quiet.Count} mails have gone quiet";

    /// <summary>"2 diary problems today, 1 tomorrow"; the clashes later in the fortnight are counted too.</summary>
    public static string? Diary(MorningResult result)
    {
        if (!result.DiaryChecked || result.Diary.Count == 0)
            return null;
        var today = result.Day;
        var now = result.Diary.Count(d => d.Date == today);
        var tomorrow = result.Diary.Count(d => d.Date == today.AddDays(1));
        var later = result.Diary.Count(d => d.Date > today.AddDays(1));
        var parts = new List<string>();
        if (now > 0)
            parts.Add(Wording.Count(now, "diary problem") + " today");
        if (tomorrow > 0)
            parts.Add(parts.Count == 0 ? Wording.Count(tomorrow, "diary problem") + " tomorrow" : $"{tomorrow} tomorrow");
        if (later > 0)
            parts.Add(parts.Count == 0 ? Wording.Count(later, "clash", "clashes") + " in the next two weeks" : $"{Wording.Count(later, "clash", "clashes")} later");
        return string.Join(", ", parts);
    }

    /// <summary>"Matched 2 receipts to card spends, 1 to check", or null when the step was off or found none.</summary>
    public static string? Receipts(MorningResult result)
    {
        if (!result.ReceiptsChecked)
            return null;
        var kept = result.KeptUndone ? 0 : result.Kept.Count;
        var check = result.ToCheck.Count;
        if (kept + check == 0)
            return result.KeptUndone ? "The receipts kept were taken off again" : null;
        var line = kept > 0 ? $"Matched {Wording.Count(kept, "receipt")} to card spends" : $"Found {Wording.Count(check, "possible receipt")} for card spends";
        return kept > 0 && check > 0 ? $"{line}, {check} to check" : kept == 0 ? line + " to check" : line;
    }

    /// <summary>"2 people to keep in touch with", or null when the step was off or found nobody.</summary>
    public static string? Touch(MorningResult result) => !result.TouchChecked || result.Touch.Count == 0 ? null
        : result.Touch.Count == 1 ? $"Keep in touch with {result.Touch[0].Name}" : $"{result.Touch.Count} people to keep in touch with";

    /// <summary>"Briefs ready for 2 meetings tomorrow", or Monday after a Friday.</summary>
    public static string? Briefs(MorningResult result)
    {
        if (!result.BriefsChecked || result.Briefs.Count == 0)
            return null;
        var day = result.Briefs[0].Date;
        var when = day == result.Day.AddDays(1) ? "tomorrow" : "on " + day.ToString("dddd", CultureInfo.InvariantCulture);
        return $"Briefs ready for {Wording.Count(result.Briefs.Count, "meeting")} {when}";
    }

    /// <summary>Whether the card has anything to say.</summary>
    public static bool HasAnything(MorningResult result) =>
        Sorting(result) is not null || Quiet(result) is not null || Diary(result) is not null || Receipts(result) is not null
        || Touch(result) is not null || Briefs(result) is not null || result.Problems.Count > 0;

    /// <summary>Every line the card has, in order, for Overview's one line and the note.</summary>
    public static IReadOnlyList<string> All(MorningResult result) =>
        [.. new[] { Sorting(result), Quiet(result), Diary(result), Receipts(result), Touch(result), Briefs(result) }.OfType<string>()];

    /// <summary>The note when it ran in the background: the lines, short.</summary>
    public static string Note(MorningResult result)
    {
        var lines = All(result).ToList();
        return lines.Count == 0 ? "Nothing needs you from it. Click to see My day." : string.Join(". ", lines.Take(3)) + ". Click to see it on My day.";
    }
}
