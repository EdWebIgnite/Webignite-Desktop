using System.Globalization;

namespace Webignite.Core.Tools;

/// <summary>
/// An alarm: a time, what it's for, and the weekdays it repeats on (none for once). <see cref="Since"/> is when it was
/// last set or went off, on this PC's clock, so the next time is always after that.
/// </summary>
public sealed record Alarm
{
    public required string Id { get; init; }
    public TimeOnly Time { get; init; }
    public string Label { get; init; } = "";
    public IReadOnlyList<DayOfWeek> Days { get; init; } = [];
    public bool On { get; init; } = true;
    public DateTime Since { get; init; }
}

/// <summary>The clock tool on this PC: its alarms, the countdown that is running and the places whose time is shown.</summary>
public sealed record ClockSettings
{
    public IReadOnlyList<Alarm> Alarms { get; init; } = [];

    /// <summary>When the running countdown reaches nought; null when none runs. Kept, so closing Ignis doesn't lose it.</summary>
    public DateTimeOffset? CountdownEnds { get; init; }

    /// <summary>What a stopped countdown had left, in seconds; 0 when it isn't paused.</summary>
    public int CountdownLeft { get; init; }

    public IReadOnlyList<string> Places { get; init; } = ["Europe/London", "America/New_York", "Asia/Dubai", "Australia/Sydney"];
}

/// <summary>An alarm that went off, or one that came while Ignis was closed or the PC asleep (<see cref="Missed"/>).</summary>
public sealed record AlarmRing(Alarm Alarm, DateTime At, bool Missed);

/// <summary>When alarms go off, and time in words. Times are this PC's own clock.</summary>
public static class Alarms
{
    /// <summary>Later than this after its time, an alarm is said to have been missed.</summary>
    public static readonly TimeSpan LateAfter = TimeSpan.FromMinutes(2);

    /// <summary>When the alarm next goes off: the first time after it was set or last went off, on one of its days. Null when it's off.</summary>
    public static DateTime? Next(Alarm alarm)
    {
        if (!alarm.On)
            return null;
        for (var day = 0; day <= 7; day++)
        {
            var at = alarm.Since.Date.AddDays(day) + alarm.Time.ToTimeSpan();
            if (at > alarm.Since && (alarm.Days.Count == 0 || alarm.Days.Contains(at.DayOfWeek)))
                return at;
        }
        return null;
    }

    /// <summary>
    /// The alarms that are due, and the list as it stands after them: one that goes off once is switched off, and one
    /// that repeats waits for its next day. Several missed days of a repeating alarm ring once, for the last of them.
    /// </summary>
    public static (IReadOnlyList<Alarm> After, IReadOnlyList<AlarmRing> Rings) Due(IReadOnlyList<Alarm> alarms, DateTime now)
    {
        var rings = new List<AlarmRing>();
        var after = new List<Alarm>();
        foreach (var alarm in alarms)
        {
            var current = alarm;
            DateTime? due = null;
            while (Next(current) is { } at && at <= now)
            {
                due = at;
                current = alarm.Days.Count == 0 ? current with { Since = now, On = false }
                    // A PC left off for months doesn't count through every day of it.
                    : current with { Since = now - at > TimeSpan.FromDays(8) ? now.AddDays(-8) : at };
            }
            if (due is { } rang)
                rings.Add(new AlarmRing(alarm, rang, now - rang > LateAfter));
            after.Add(current);
        }
        return (after, rings);
    }

    /// <summary>A time as typed: "7:30", "07h30", "0730", "7" or "7.30 pm". Null when it isn't one.</summary>
    public static TimeOnly? Read(string? typed)
    {
        var text = (typed ?? "").Trim().ToLowerInvariant().Replace(" ", "", StringComparison.Ordinal);
        var afternoon = text.EndsWith("pm", StringComparison.Ordinal);
        var morning = text.EndsWith("am", StringComparison.Ordinal);
        if (afternoon || morning)
            text = text[..^2];
        var parts = text.Split([':', 'h', '.']);
        if (parts is [{ Length: 3 or 4 } run])
            parts = [run[..^2], run[^2..]];
        if (parts.Length > 2 || !Number(parts[0], out var hours) || (parts.Length == 2 && parts[1].Length is not (0 or 2)))
            return null;
        var minutes = 0;
        if (parts.Length == 2 && parts[1].Length == 2 && !Number(parts[1], out minutes))
            return null;
        if (afternoon || morning)
        {
            if (hours is < 1 or > 12)
                return null;
            hours = hours % 12 + (afternoon ? 12 : 0);
        }
        return hours > 23 || minutes > 59 ? null : new TimeOnly(hours, minutes);

        static bool Number(string digits, out int value) => int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }

    /// <summary>"Once", "Every day", "Weekdays", "Weekends" or "Mon, Wed".</summary>
    public static string DaysText(IReadOnlyList<DayOfWeek> days)
    {
        var week = Week.Where(days.Contains).ToList();
        return week.Count switch
        {
            0 => "Once",
            7 => "Every day",
            5 when !week.Contains(DayOfWeek.Saturday) && !week.Contains(DayOfWeek.Sunday) => "Weekdays",
            2 when week.Contains(DayOfWeek.Saturday) && week.Contains(DayOfWeek.Sunday) => "Weekends",
            _ => string.Join(", ", week.Select(d => d.ToString()[..3])),
        };
    }

    /// <summary>The week from Monday.</summary>
    public static IReadOnlyList<DayOfWeek> Week { get; } =
        [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday];

    /// <summary>Time left or gone: "04:59", or "1:04:59" from an hour up. Part of a second left still counts as one.</summary>
    public static string Clock(TimeSpan time, bool tenths = false)
    {
        if (time < TimeSpan.Zero)
            time = TimeSpan.Zero;
        var text = time.TotalHours >= 1
            ? string.Create(CultureInfo.InvariantCulture, $"{(int)time.TotalHours}:{time.Minutes:00}:{time.Seconds:00}")
            : string.Create(CultureInfo.InvariantCulture, $"{time.Minutes:00}:{time.Seconds:00}");
        return tenths ? string.Create(CultureInfo.InvariantCulture, $"{text}.{time.Milliseconds / 100}") : text;
    }

    /// <summary>A countdown as typed: "5" is five minutes, "1:30" a minute and a half, "1:00:00" an hour. Null when it isn't one, or is a day or longer.</summary>
    public static TimeSpan? ReadLength(string? typed)
    {
        var parts = (typed ?? "").Trim().Split(':');
        var numbers = new List<int>();
        foreach (var part in parts)
        {
            if (!int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out var n) || n > 1440)
                return null;
            numbers.Add(n);
        }
        TimeSpan? length = numbers switch
        {
            [var minutes] => TimeSpan.FromMinutes(minutes),
            [var minutes, < 60 and var seconds] => new TimeSpan(0, minutes, seconds),
            [var hours, < 60 and var minutes, < 60 and var seconds] => new TimeSpan(hours, minutes, seconds),
            _ => null,
        };
        return length is { } l && l > TimeSpan.Zero && l < TimeSpan.FromDays(1) ? l : null;
    }
}
