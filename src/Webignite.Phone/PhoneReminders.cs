using System.Globalization;
using Webignite.Core;
using Webignite.Core.Calendar;
using Webignite.Core.Phone;

namespace Webignite.Phone;

/// <summary>When the phone reminds: how long before a time (null for not at all), and when in the morning it says what's due (null for not at all).</summary>
public sealed record PhoneReminderSettings
{
    public int? MinutesBefore { get; init; } = 10;
    public TimeOnly? Morning { get; init; } = new(8, 0);
}

/// <summary>Something to say at a time: an appointment or a task coming up, or what's due today.</summary>
/// <param name="Opens">Where a tap goes (<see cref="PhonePlaces"/>).</param>
/// <param name="TaskId">The task Done on it ticks off; null for anything else.</param>
/// <param name="Join">The meeting's link, for Join on it.</param>
public sealed record PhoneReminder(string Key, DateTime When, string Title, string Text, string Opens, string? TaskId = null, string? Join = null);

/// <summary>
/// Reminders on the phone, from my tasks and calendar as my PC last sent them with what was changed here since. Android
/// wakes Ignis for the next one, open or not (<see cref="IPhone.RemindAt"/>); each is said once.
/// </summary>
public static class PhoneReminders
{
    private const string SettingsName = "phone-reminders", SaidName = "phone-reminded";

    /// <summary>One the phone slept through is still said this long after, not later: by then it only confuses.</summary>
    private static readonly TimeSpan Late = TimeSpan.FromMinutes(45);

    public static PhoneReminderSettings Settings(PhoneServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services.Store.GetSetting<PhoneReminderSettings>(SettingsName) ?? new();
    }

    public static void Set(PhoneServices services, PhoneReminderSettings settings)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.Store.SetSetting(SettingsName, settings);
        Plan(services);
    }

    /// <summary>What to say after one moment and up to another, soonest first.</summary>
    public static IReadOnlyList<PhoneReminder> Between(PhoneReminderSettings settings, IReadOnlyList<MyCalendarEntry> entries,
        IReadOnlyList<Core.Projects.MyWorkLine> lines, DateTime after, DateTime upTo, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var all = new List<PhoneReminder>();
        if (settings.MinutesBefore is { } before)
        {
            // A later day of an entry over several days, or over midnight, starts nothing: the PC doesn't remind of it either.
            foreach (var entry in entries.Where(e => e.Start is not null && !e.Continues))
            {
                var at = entry.Date.ToDateTime(entry.Start!.Value);
                var where = entry.Location ?? (entry.JoinLink is null ? null : "online");
                all.Add(new($"entry:{entry.Id}:{at:O}", at.AddMinutes(-before), entry.Title,
                    MyCalendarCopies.Times(entry, culture) + (where is null ? "" : ", " + where), PhonePlaces.Entry(entry.Id), Join: entry.JoinLink));
            }
            foreach (var line in lines.Where(l => l is { Due: not null, DueTime: not null }))
            {
                // The task's own choice on the PC comes first: no reminder, or how long before.
                if (Reminders.LeadFor(line.RemindBefore, before) is not { } lead)
                    continue;
                var at = line.Due!.Value.ToDateTime(line.DueTime!.Value);
                all.Add(new($"task:{line.Id}:{at:O}", at - lead, line.Title, "Due at " + line.DueTime.Value.ToString("t", culture), PhonePlaces.Task(line.Id), line.Id));
            }
        }
        if (settings.Morning is { } morning)
            for (var day = DateOnly.FromDateTime(after); day <= DateOnly.FromDateTime(upTo); day = day.AddDays(1))
            {
                var due = lines.Where(l => l.Due == day).ToList();
                var late = lines.Count(l => l.Due < day);
                if (due.Count == 0)
                    continue;
                all.Add(new($"day:{day:O}", day.ToDateTime(morning), Wording.Count(due.Count, "task") + " due today",
                    string.Join(", ", due.OrderBy(l => l.DueTime ?? TimeOnly.MaxValue).Select(l => l.Title).Take(4)) + (due.Count > 4 ? $" and {due.Count - 4} more" : "")
                        + (late > 0 ? $". {late} overdue." : ""),
                    PhonePlaces.MyDay));
            }
        return [.. all.Where(r => r.When > after && r.When <= upTo).OrderBy(r => r.When).ThenBy(r => r.Title, StringComparer.CurrentCultureIgnoreCase)];
    }

    private static IReadOnlyList<PhoneReminder> Between(PhoneServices services, DateTime after, DateTime upTo) =>
        Between(Settings(services), services.MyCalendar() ?? [], services.MyWork()?.Lines ?? [], after, upTo, CultureInfo.CurrentCulture);

    private static readonly Lock Saying = new();

    /// <summary>What is due to be said now, each once; what came due long ago isn't said any more.</summary>
    public static IReadOnlyList<PhoneReminder> Due(PhoneServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        lock (Saying)
        {
            var now = services.Now.DateTime;
            var said = services.Store.GetSetting<DateTime?>(SaidName);
            services.Store.SetSetting<DateTime?>(SaidName, now);
            // The first look says nothing: what's earlier today was never promised.
            if (said is not { } last || last > now)
                return [];
            return Between(services, last < now - Late ? now - Late : last, now);
        }
    }

    /// <summary>Has Android wake Ignis for the next one. Asked whenever tasks, the calendar or the settings change.</summary>
    public static void Plan(PhoneServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        var now = services.Now.DateTime;
        lock (Saying)
            if (services.Store.GetSetting<DateTime?>(SaidName) is null)
                services.Store.SetSetting<DateTime?>(SaidName, now);
        var next = Between(services, now, now.AddDays(14)).FirstOrDefault();
        services.Phone.RemindAt(next is null ? null : new DateTimeOffset(next.When, services.Clock.LocalTimeZone.GetUtcOffset(next.When)));
    }
}

/// <summary>Screens that open from outside Ignis: a reminder, a widget, or holding its icon.</summary>
public static class PhonePlaces
{
    public const string Inbox = "inbox", MyDay = "my-day", Calendar = "calendar", Write = "write", NewTask = "new-task", NewEntry = "new-entry",
        NewQuote = "new-quote", NewInvoice = "new-invoice";

    public static string Task(string id) => "task:" + id;

    public static string Entry(string id) => "entry:" + id;
}
