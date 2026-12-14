using System.Globalization;
using Webignite.Core.Calendar;
using Webignite.Core.Documents;
using Webignite.Core.Finance;
using Webignite.Core.Overview;
using Webignite.Core.Projects;

namespace Webignite.Core.Alerts;

/// <summary>When the sweep runs and how it tells you. Kept on this PC.</summary>
public sealed record SweepSettings
{
    public bool On { get; init; } = true;

    /// <summary>The times of day the sweep runs, on this PC's clock.</summary>
    public IReadOnlyList<TimeOnly> Times { get; init; } = [new(7, 0), new(12, 0), new(16, 0)];

    /// <summary>No notes or Windows notifications outside the working day (Settings, Diaries and hours); what is found still waits on Overview and My day.</summary>
    public bool QuietOutsideHours { get; init; } = true;
}

public enum AlertKind { Diary, Receipt, Invoice, Task, Waiting, Budget, WrongCompany, Trip, Family, Birthday, Renewal, Passport }

/// <summary>
/// One thing the sweep found. The key stays the same while it stays a problem, so each is told only once; urgent
/// ones (a clash today) are told as soon as they are found rather than at the next sweep.
/// </summary>
public sealed record SweepAlert(string Key, AlertKind Kind, string Title, string Text, bool Urgent);

/// <summary>Where an alert's row opens: the thing it is about (a trip, a task, a card) by id, or the day in the diary.</summary>
public sealed record AlertLink(AlertKind Kind, string? Id, DateOnly? Day);

/// <summary>What a sweep found, and when.</summary>
public sealed record SweepResult
{
    public DateTimeOffset At { get; init; }
    public IReadOnlyList<SweepAlert> Alerts { get; init; } = [];

    /// <summary>The keys already told, so the same thing isn't told twice. Let go of once it is no longer found.</summary>
    public IReadOnlyList<string> Told { get; init; } = [];
}

/// <summary>What the sweep looks at. Later steps add to it: triage groups, budgets, trip gaps and family dates.</summary>
public sealed record SweepFacts
{
    public IReadOnlyList<CalendarEvent> Events { get; init; } = [];
    public DiarySettings Diaries { get; init; } = new();
    public IReadOnlyList<MoneyEntry> Entries { get; init; } = [];
    public IReadOnlyList<StoredDocument> Documents { get; init; } = [];
    public IReadOnlyList<ProjectTask> Tasks { get; init; } = [];
    public CardSettings Cards { get; init; } = new();
    public People.CompanySettings Companies { get; init; } = new();

    /// <summary>The shops named with their spellings, so a spend counts as its shop however the bank wrote it.</summary>
    public ShopSettings Shops { get; init; } = new();
    public IReadOnlyList<Travel.Trip> Trips { get; init; } = [];
    public IReadOnlyList<Family.FamilyDate> Family { get; init; } = [];

    /// <summary>People in Contacts, for their birthdays two weeks ahead.</summary>
    public IReadOnlyList<Clients.Person> Contacts { get; init; } = [];

    /// <summary>Things that expire or renew (car insurance, passports, the TV licence), each reminded at its days before.</summary>
    public IReadOnlyList<Renewals.Renewal> Renewals { get; init; } = [];

    /// <summary>Travel profiles, so a passport running out near a trip is told.</summary>
    public IReadOnlyList<Travel.TravelProfile> Profiles { get; init; } = [];

    /// <summary>The people worked for, to name whose a renewal is.</summary>
    public IReadOnlyList<Projects.Principal> People { get; init; } = [];

    /// <summary>People's time zones by address and name (<see cref="TimeZones.ByAttendee"/>), so a meeting at 3am for someone is told.</summary>
    public IReadOnlyDictionary<string, string> Zones { get; init; } = new Dictionary<string, string>();
}

/// <summary>
/// The sweep: at the times chosen it checks the diaries, receipts, invoices and tasks and tells you what needs
/// doing, through a note in the corner, Overview and My day, and a Windows notification when the app is behind.
/// Something urgent, such as a clash today, is told straight away. Outside the working day it keeps quiet.
/// </summary>
public static class Sweeps
{
    /// <summary>How many days ahead the diaries are checked.</summary>
    public const int DiaryDays = 2;

    /// <summary>
    /// Whether a sweep is due: a chosen time has passed since the last one ran. The first time it runs, only a time
    /// already passed today counts, so starting the app at night doesn't sweep for the morning.
    /// </summary>
    public static bool Due(SweepSettings settings, DateTimeOffset? last, DateTimeOffset now)
    {
        if (!settings.On || settings.Times.Count == 0)
            return false;
        var from = last ?? now.Date;
        if (from > now)
            return false;
        for (var day = DateOnly.FromDateTime(from.LocalDateTime); day <= DateOnly.FromDateTime(now.LocalDateTime); day = day.AddDays(1))
            foreach (var time in settings.Times)
            {
                var at = new DateTimeOffset(day.ToDateTime(time), now.Offset);
                if (at > from && at <= now)
                    return true;
            }
        return false;
    }

    /// <summary>The next time a sweep runs after <paramref name="now"/>, for Settings to say; null when it is off.</summary>
    public static DateTimeOffset? Next(SweepSettings settings, DateTimeOffset now)
    {
        if (!settings.On || settings.Times.Count == 0)
            return null;
        var today = DateOnly.FromDateTime(now.LocalDateTime);
        return settings.Times.Order()
            .Select(t => new DateTimeOffset(today.ToDateTime(t), now.Offset))
            .Concat(settings.Times.Order().Select(t => new DateTimeOffset(today.AddDays(1).ToDateTime(t), now.Offset)))
            .First(at => at > now);
    }

    /// <summary>Whether now is outside the working day, in the diaries' time zone. An unknown zone counts as the PC's.</summary>
    public static bool IsQuiet(SweepSettings settings, DiarySettings diaries, DateTimeOffset now)
    {
        if (!settings.QuietOutsideHours)
            return false;
        var time = TimeOnly.FromDateTime(TheirTime(diaries, now).DateTime);
        return diaries.WorkStart <= diaries.WorkEnd
            ? time < diaries.WorkStart || time >= diaries.WorkEnd
            : time < diaries.WorkStart && time >= diaries.WorkEnd;
    }

    /// <summary>Now in the diaries' time zone; an unknown zone counts as the PC's.</summary>
    public static DateTimeOffset TheirTime(DiarySettings diaries, DateTimeOffset now) =>
        Zone(diaries.TheirZone) is { } zone ? TimeZoneInfo.ConvertTime(now, zone) : now.ToLocalTime();

    private static TimeZoneInfo? Zone(string id)
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(id);
        }
        catch (Exception e) when (e is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return null;
        }
    }

    /// <summary>Everything that needs doing now, urgent first.</summary>
    public static IReadOnlyList<SweepAlert> Check(SweepFacts facts, DateTimeOffset now)
    {
        var today = DateOnly.FromDateTime(now.LocalDateTime);
        var alerts = new List<SweepAlert>();

        foreach (var flag in Diaries.Check(facts.Events, facts.Diaries, today, today.AddDays(DiaryDays), facts.Zones).Where(f => f.Serious))
        {
            var urgent = flag.Date == today && flag.Kind is DiaryFlagKind.Clash or DiaryFlagKind.NoJoinLink;
            var day = Wording.Day(flag.Date, today);
            var when = char.ToUpperInvariant(day[0]) + day[1..];
            alerts.Add(new(string.Create(CultureInfo.InvariantCulture, $"diary:{flag.Kind}:{flag.Date:yyyy-MM-dd}:{string.Join(",", flag.Events.Select(e => e.Id).Order(StringComparer.Ordinal))}"),
                AlertKind.Diary, flag.Kind switch
                {
                    DiaryFlagKind.Clash => $"{when}: a clash",
                    DiaryFlagKind.OutsideTheirHours => $"{when}: outside someone's day",
                    _ => $"{when}: diary problem",
                }, flag.Text, urgent));
        }

        var late = facts.Entries.Where(e => e.Kind == EntryKind.Expense && e.Receipt is null && e.BillId is null
            && e.Date > today.AddDays(-AssistantCards.ReceiptDays) && now - e.Date.ToDateTime(TimeOnly.MinValue) > AssistantCards.ReceiptWithin).ToList();
        if (late.Count > 0)
            alerts.Add(new(string.Create(CultureInfo.InvariantCulture, $"receipts:{late.Count}:{late.Max(e => e.Date):yyyy-MM-dd}"), AlertKind.Receipt,
                Wording.Count(late.Count, "receipt to get in", "receipts to get in"),
                $"Past the 24 hours: {string.Join(", ", late.OrderBy(e => e.Date).Take(3).Select(e => e.Party ?? "a spend"))}{(late.Count > 3 ? " and more" : "")}.", false));

        var overdue = facts.Documents.Where(d => Receivables.IsOverdue(d, today)).ToList();
        if (overdue.Count > 0)
            alerts.Add(new($"invoices:{string.Join(",", overdue.Select(d => d.Id).Order(StringComparer.Ordinal))}", AlertKind.Invoice,
                Wording.Count(overdue.Count, "invoice overdue", "invoices overdue"),
                $"{Money.Show(Receivables.Overdue(overdue, today))} owed past its date: {string.Join(", ", overdue.Select(d => d.Document.Customer.Name).Distinct().Take(3))}.", false));

        var dueToday = facts.Tasks.Where(t => !t.Done && t.Due is { } due && due < today).ToList();
        if (dueToday.Count > 0)
            alerts.Add(new($"tasks:{string.Join(",", dueToday.Select(t => t.Id).Order(StringComparer.Ordinal))}", AlertKind.Task,
                Wording.Count(dueToday.Count, "task overdue", "tasks overdue"),
                string.Join(", ", dueToday.OrderBy(t => t.Due).Take(3).Select(t => t.Title)) + (dueToday.Count > 3 ? " and more." : "."), false));

        foreach (var waiting in facts.Tasks.Where(t => Waiting.DueANudge(t, today)))
            alerts.Add(new(string.Create(CultureInfo.InvariantCulture, $"waiting:{waiting.Id}:{Waiting.DaysWaiting(waiting, today) / Waiting.NudgeAfterDays}"), AlertKind.Waiting,
                $"Chase {waiting.WaitingFor}", Waiting.Line(waiting, today) + ": " + waiting.Title, false));

        foreach (var over in Cards.Budgets(facts.Cards, facts.Entries, today).Where(b => b.Over))
            alerts.Add(new(string.Create(CultureInfo.InvariantCulture, $"budget:{over.Budget.CardId}:{over.Budget.Category}:{today:yyyy-MM}"), AlertKind.Budget, "Over budget: " + over.Title,
                $"{Money.Show(over.Spent)} spent of {Money.Show(over.Budget.Monthly)} this month.", false));

        var wrong = Cards.WrongCompanies(facts.Entries.Where(e => e.Date > today.AddDays(-31)), facts.Entries, facts.Companies, facts.Shops);
        if (wrong.Count > 0)
            alerts.Add(new($"wrong:{string.Join(",", wrong.Select(w => w.Entry.Id).Order(StringComparer.Ordinal))}", AlertKind.WrongCompany,
                Wording.Count(wrong.Count, "spend on the wrong company?", "spends on the wrong company?"),
                string.Join(" ", wrong.Take(2).Select(w => w.Why + ".")), false));

        // A trip in the next two weeks with something missing: somewhere to stay, a way between, a charge.
        foreach (var trip in facts.Trips.Where(t => t.Ends >= today && t.Starts <= today.AddDays(14)))
            if (Travel.Trips.Gaps(trip) is { Count: > 0 } gaps)
                alerts.Add(new($"trip:{trip.Id}:{string.Join("|", gaps.Select(g => g.Text))}", AlertKind.Trip,
                    $"{trip.Name}: {Wording.Count(gaps.Count, "gap")}", string.Join(" ", gaps.Take(2).Select(g => g.Text + ".")), trip.Starts <= today.AddDays(1)));

        // Family dates coming up: a birthday until its gift is bought, a holiday, an appointment tomorrow.
        foreach (var reminder in Family.FamilyDates.Due(facts.Family, today))
            alerts.Add(new($"family:{reminder.Occasion.Key}", AlertKind.Family, reminder.Title, reminder.Text, false));

        // Birthdays of people in Contacts, two weeks ahead like the family's.
        foreach (var ahead in Clients.PeopleNotes.BirthdaysAhead(facts.Contacts, today))
            alerts.Add(new(string.Create(CultureInfo.InvariantCulture, $"birthday:{ahead.Person.Id}:{ahead.On:yyyy-MM-dd}"), AlertKind.Birthday, Clients.PeopleNotes.BirthdayTitle(ahead, today),
                ahead.Person.Preferences.Count > 0 ? string.Join(" · ", ahead.Person.Preferences) : "A card or a message?", false));

        // Renewals at each of their reminders (30 and 7 days, a passport six months), and any gone past their date.
        foreach (var due in Renewals.RenewalRules.RemindersDue(facts.Renewals, today))
        {
            var who = facts.People.FirstOrDefault(p => p.Id == due.Renewal.For && !p.Family)?.Name;
            alerts.Add(new(due.Key, AlertKind.Renewal, Renewals.RenewalRules.Title(due.Renewal, who) + ": " + Renewals.RenewalRules.DueWords(due.Renewal, today).ToLowerInvariant(),
                string.Join(" ", new[]
                {
                    due.Renewal.RenewsOn.ToString("dddd d MMMM yyyy", CultureInfo.InvariantCulture) + ".",
                    due.Renewal.Provider is { Length: > 0 } p ? $"With {p.Trim()}." : null,
                    due.Renewal.Cost is > 0 and var cost ? $"Last time {Money.Show(cost)}." : null,
                }.OfType<string>()), due.Late || due.DaysLeft <= 1));
        }

        // A passport that runs out before a trip ends, or within six months of coming home.
        foreach (var warning in Travel.TravelProfiles.Warnings(facts.Trips, facts.Profiles, today))
            alerts.Add(new(string.Create(CultureInfo.InvariantCulture, $"passport:{warning.Trip.Id}:{warning.Profile.Id}:{warning.Profile.PassportExpires:yyyy-MM-dd}"),
                AlertKind.Passport, $"{warning.Profile.Name}'s passport and {warning.Trip.Name}", warning.Text + ".", warning.BeforeReturn && warning.Trip.Starts <= today.AddDays(30)));

        return [.. alerts.OrderByDescending(a => a.Urgent)];
    }

    /// <summary>
    /// Where an alert opens, read back from its key: the trip, the first task (or the one waited on), the card of a
    /// budget, or the day of a diary problem. Nothing for the rest, which open their page.
    /// </summary>
    public static AlertLink Link(SweepAlert alert)
    {
        var parts = alert.Key.Split(':');
        string? Part(int i) => parts.Length > i && parts[i].Length > 0 ? parts[i] : null;
        return alert.Kind switch
        {
            AlertKind.Diary => new(alert.Kind, null,
                DateOnly.TryParseExact(Part(2), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null),
            AlertKind.Task => new(alert.Kind, Part(1)?.Split(',')[0], null),
            AlertKind.Waiting or AlertKind.Trip or AlertKind.Budget or AlertKind.Birthday or AlertKind.Renewal or AlertKind.Passport => new(alert.Kind, Part(1), null),
            _ => new(alert.Kind, null, null),
        };
    }

    /// <summary>What to tell now: urgent ones not yet told at any time; at a sweep, everything not yet told. Nothing while quiet.</summary>
    public static IReadOnlyList<SweepAlert> ToTell(IReadOnlyList<SweepAlert> found, IReadOnlyCollection<string> told, bool sweeping, bool quiet) =>
        quiet ? [] : [.. found.Where(a => (sweeping || a.Urgent) && !told.Contains(a.Key))];

    /// <summary>The keys to remember as told: those just told, and the ones told before that are still found.</summary>
    public static IReadOnlyList<string> Remember(IReadOnlyList<SweepAlert> found, IReadOnlyCollection<string> told, IEnumerable<SweepAlert> justTold)
    {
        var still = found.Select(a => a.Key).ToHashSet(StringComparer.Ordinal);
        return [.. told.Where(still.Contains).Concat(justTold.Select(a => a.Key)).Distinct(StringComparer.Ordinal)];
    }

    /// <summary>One note for several things at once: the first named, the rest counted.</summary>
    public static (string Title, string Text) Note(IReadOnlyList<SweepAlert> alerts) => alerts.Count switch
    {
        0 => ("", ""),
        1 => (alerts[0].Title, alerts[0].Text),
        _ => (alerts.Any(a => a.Urgent) ? alerts[0].Title : "The sweep found " + Wording.Count(alerts.Count, "thing", "things"),
            string.Join(" ", alerts.Take(3).Select(a => a.Title + ".")) + (alerts.Count > 3 ? $" And {alerts.Count - 3} more on Overview." : "")),
    };

    /// <summary>The times as typed in Settings, "07:00, 12:00, 16:00"; null when one can't be read.</summary>
    public static IReadOnlyList<TimeOnly>? ReadTimes(string typed)
    {
        var times = new List<TimeOnly>();
        foreach (var part in typed.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries))
        {
            if (!TimeOnly.TryParseExact(part.Trim(), ["H:mm", "HH:mm", "%H", "HH"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
                return null;
            times.Add(time);
        }
        return [.. times.Distinct().Order()];
    }

    public static string ShowTimes(IEnumerable<TimeOnly> times) => string.Join(", ", times.Select(t => t.ToString("HH:mm", CultureInfo.InvariantCulture)));
}
