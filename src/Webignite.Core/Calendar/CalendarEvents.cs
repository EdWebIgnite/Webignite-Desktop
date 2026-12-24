using System.Globalization;

namespace Webignite.Core.Calendar;

public static class CalendarEvents
{
    /// <summary>A time typed for an event: "9", "9:30", "14:00", "9h30" or "9.30". False when it isn't a time.</summary>
    public static bool TryParseTime(string? text, out TimeOnly time)
    {
        var cleaned = (text ?? "").Trim().Replace('h', ':').Replace('.', ':');
        if (!cleaned.Contains(':') && int.TryParse(cleaned, NumberStyles.None, CultureInfo.InvariantCulture, out var hour) && hour is >= 0 and < 24)
        {
            time = new TimeOnly(hour, 0);
            return true;
        }
        return TimeOnly.TryParseExact(cleaned, ["H:mm", "HH:mm"], CultureInfo.InvariantCulture, DateTimeStyles.None, out time);
    }

    /// <summary>
    /// When an entry with only a start ends: an hour later, or the last minute of its day for one late at night, as an
    /// entry is on one day and an hour from 23:30 would read as ending before it began.
    /// </summary>
    public static TimeOnly EndOf(TimeOnly start) => start.Hour == 23 ? new TimeOnly(23, 59) : start.AddHours(1);

    /// <summary>
    /// A task put in the diary: its title on the day it is due (today when it has no date or is overdue), at its
    /// time for an hour when it has one, otherwise for the whole day, with the client it is for.
    /// </summary>
    public static CalendarEvent ForTask(string title, DateOnly? due, TimeOnly? time, DateOnly today, string? customer) => new()
    {
        Id = CalendarEvent.NewId(),
        Title = title.Trim().Length > 0 ? title.Trim() : "Task",
        Date = due is { } day && day >= today ? day : today,
        Start = time,
        End = time is { } start ? EndOf(start) : null,
        Customer = customer,
    };

    /// <summary>A to-do made from a diary entry: its title, due on its day, for its client.</summary>
    public static Tasks.TaskItem ToTask(CalendarEvent calendarEvent, DateTimeOffset now) => new()
    {
        Id = Tasks.TaskItem.NewId(),
        Title = calendarEvent.Title,
        Due = calendarEvent.Date,
        Customer = calendarEvent.Customer,
        Notes = calendarEvent.Start is { } start
            ? $"From the diary: {calendarEvent.Date.ToString("dddd d MMMM", CultureInfo.InvariantCulture)} at {start.ToString("HH:mm", CultureInfo.InvariantCulture)}."
            : $"From the diary: {calendarEvent.Date.ToString("dddd d MMMM", CultureInfo.InvariantCulture)}.",
        Created = now,
    };
}
