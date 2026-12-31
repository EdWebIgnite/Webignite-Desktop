using System.Globalization;
using Webignite.Core.Clients;
using Webignite.Core.Documents;
using Webignite.Core.Finance;
using Webignite.Core.Tasks;

namespace Webignite.Core.Renewals;

public enum RenewalKind
{
    Domain,
    Hosting,
    Ssl,
    Other,

    // The household and the companies' own: what expires or renews for the people worked for.
    Mot,
    CarInsurance,
    HomeInsurance,
    TravelInsurance,
    Passport,
    DrivingLicence,
    TvLicence,
    Contract,
    Membership,
    Subscription,
    Warranty,
}

/// <summary>A domain, hosting plan, certificate or anything else that has to be renewed on a date.</summary>
public sealed record Renewal
{
    public required string Id { get; init; }

    /// <summary>The domain or a short name, e.g. karoocoffee.co.za or "Bosveld hosting".</summary>
    public required string Name { get; init; }

    public RenewalKind Kind { get; init; } = RenewalKind.Domain;

    /// <summary>The client it belongs to, or null for Webignite's own.</summary>
    public string? ClientName { get; init; }

    /// <summary>Who it is renewed with, e.g. xneelo or domains.co.za.</summary>
    public string? Provider { get; init; }

    public required DateOnly RenewsOn { get; init; }

    /// <summary>
    /// The day of the month it really falls on, kept when a short month brought <see cref="RenewsOn"/> forward: one on
    /// the 31st is on 28 February and then on 31 March again. Null when the date says it all.
    /// </summary>
    public int? OnDay { get; init; }

    /// <summary>How long one renewal lasts. 12 for yearly, 1 for monthly.</summary>
    public int PeriodMonths { get; init; } = 12;

    /// <summary>What Webignite pays the provider, if known.</summary>
    public decimal? Cost { get; init; }

    /// <summary>What the client is charged. When set, an invoice is drafted before the renewal date.</summary>
    public decimal? Price { get; init; }

    public int RemindDaysBefore { get; init; } = 30;
    public string? Notes { get; init; }
    public DateTimeOffset Created { get; init; }

    /// <summary>Who it is for: a person worked for or the family (<see cref="Projects.Principal"/> id); null with <see cref="CompanyId"/> for a company's.</summary>
    public string? For { get; init; }

    /// <summary>The company it belongs to, for a company's contract, insurance or subscription.</summary>
    public string? CompanyId { get; init; }

    /// <summary>
    /// How many days before to be reminded, each a reminder of its own (30 and 7 unless changed; a passport six
    /// months). Null for the usual ones for its kind (<see cref="RenewalRules.ReminderDays"/>), empty for no reminder.
    /// </summary>
    public IReadOnlyList<int>? RemindDays { get; init; }

    /// <summary>Files kept with it: the policy PDF, the certificate.</summary>
    public IReadOnlyList<string> Files { get; init; } = [];

    /// <summary>What made it, when it follows something kept elsewhere: "passport:{profile id}" for a travel profile's passport.</summary>
    public string? Source { get; init; }

    public static string NewId() => Guid.CreateVersion7().ToString("N");
}

public enum RenewalState
{
    Fine,
    DueSoon,
    Overdue,
}

public static class RenewalRules
{
    public static string KindLabel(RenewalKind kind) => kind switch
    {
        RenewalKind.Domain => "Domain",
        RenewalKind.Hosting => "Hosting",
        RenewalKind.Ssl => "SSL certificate",
        RenewalKind.Mot => "Vehicle licence",
        RenewalKind.CarInsurance => "Car insurance",
        RenewalKind.HomeInsurance => "Home insurance",
        RenewalKind.TravelInsurance => "Travel insurance",
        RenewalKind.Passport => "Passport",
        RenewalKind.DrivingLicence => "Driving licence",
        RenewalKind.TvLicence => "TV licence",
        RenewalKind.Contract => "Contract",
        RenewalKind.Membership => "Membership",
        RenewalKind.Subscription => "Subscription",
        RenewalKind.Warranty => "Warranty",
        _ => "Renewal",
    };

    /// <summary>The kinds the Planner's Renewals page offers, in the order it lists them: the household's and the companies', not the website ones.</summary>
    public static IReadOnlyList<RenewalKind> PlannerKinds { get; } =
    [
        RenewalKind.Contract, RenewalKind.Subscription, RenewalKind.Membership, RenewalKind.Warranty, RenewalKind.Mot,
        RenewalKind.CarInsurance, RenewalKind.HomeInsurance, RenewalKind.TravelInsurance, RenewalKind.DrivingLicence,
        RenewalKind.Passport, RenewalKind.TvLicence, RenewalKind.Other,
    ];

    /// <summary>The website kinds Webignite kept (domains, hosting, certificates), which the Planner's page leaves out.</summary>
    public static bool IsWebsite(RenewalKind kind) => kind is RenewalKind.Domain or RenewalKind.Hosting or RenewalKind.Ssl;

    /// <summary>
    /// How many months a kind usually runs before it renews: a year for most, ten years for a passport and a driving
    /// licence's photocard, a month for a subscription, and 0 (once only) for a warranty or a contract.
    /// </summary>
    public static int UsualMonths(RenewalKind kind) => kind switch
    {
        RenewalKind.Passport or RenewalKind.DrivingLicence => 120,
        RenewalKind.Subscription => 1,
        RenewalKind.Warranty or RenewalKind.Contract => 0,
        _ => 12,
    };

    /// <summary>Many countries want six months left on a passport, so a passport is first reminded this many days before.</summary>
    public const int PassportDays = 183;

    /// <summary>
    /// The days before when it is reminded, furthest first: as chosen, else six months for a passport, else 30 and 7
    /// days for the household's kinds; the website kinds keep their one <see cref="Renewal.RemindDaysBefore"/>.
    /// </summary>
    public static IReadOnlyList<int> ReminderDays(Renewal renewal) =>
        [.. (renewal.RemindDays is { } chosen ? chosen
            : renewal.Kind == RenewalKind.Passport ? [PassportDays, 30]
            : IsWebsite(renewal.Kind) ? [renewal.RemindDaysBefore]
            : [30, 7]).Where(d => d >= 0).Distinct().OrderDescending()];

    /// <summary>
    /// The renewal reminded this many days before, kept where its kind keeps it: one number for the website kinds, the
    /// first of its reminders for the rest. As it is with nothing given.
    /// </summary>
    public static Renewal RemindAt(Renewal renewal, int? days) =>
        days is not { } before ? renewal
        : IsWebsite(renewal.Kind) ? renewal with { RemindDaysBefore = before }
        : renewal with { RemindDays = [before] };

    /// <summary>"Every year", "Every 10 years", "Every month", "Once".</summary>
    public static string Repeats(int months) => months switch
    {
        <= 0 => "Once",
        1 => "Every month",
        12 => "Every year",
        _ when months % 12 == 0 => $"Every {months / 12} years",
        _ => $"Every {months} months",
    };

    /// <summary>The choices for how often it repeats.</summary>
    public static IReadOnlyList<int> RepeatChoices { get; } = [12, 1, 3, 6, 24, 36, 60, 120, 0];

    /// <summary>A reminder that is due now: the renewal, how many days are left (less than 0 once passed) and the reminder it is.</summary>
    public sealed record Due(Renewal Renewal, int DaysLeft, int Step)
    {
        /// <summary>Stays the same until the next reminder, so each reminder is told once: "renewal:{id}:{date}:{days before}".</summary>
        public string Key => string.Create(CultureInfo.InvariantCulture, $"renewal:{Renewal.Id}:{Renewal.RenewsOn:yyyy-MM-dd}:{(DaysLeft < 0 ? "late" : Step.ToString(CultureInfo.InvariantCulture))}");

        public bool Late => DaysLeft < 0;
    }

    /// <summary>
    /// The household and company renewals with a reminder due today, soonest first: inside the furthest reminder
    /// window, the reminder being the nearest one already reached (so 30 days, then 7 days, each told once), and those
    /// gone past their date. Website kinds are left to Webignite's own rules.
    /// </summary>
    public static IReadOnlyList<Due> RemindersDue(IEnumerable<Renewal> renewals, DateOnly today)
    {
        var due = new List<Due>();
        foreach (var renewal in renewals.Where(r => !IsWebsite(r.Kind)))
        {
            var left = renewal.RenewsOn.DayNumber - today.DayNumber;
            var reached = ReminderDays(renewal).Where(d => left <= d).ToList();
            if (reached.Count > 0)
                due.Add(new Due(renewal, left, reached.Min()));
            else if (left < 0)
                due.Add(new Due(renewal, left, 0));
        }
        return [.. due.OrderBy(d => d.DaysLeft)];
    }

    /// <summary>Who or what it is for, as the page and the sweep say it: "Sam's car insurance", "Northfield Homes Ltd: Contract".</summary>
    public static string Title(Renewal renewal, string? whoName)
    {
        var name = renewal.Name.Trim();
        if (string.IsNullOrEmpty(whoName) || name.StartsWith(whoName, StringComparison.CurrentCultureIgnoreCase))
            return name;
        return whoName + "'s " + (name.Length > 0 && !(name.Length > 1 && char.IsUpper(name[1])) ? char.ToLowerInvariant(name[0]) + name[1..] : name);
    }

    /// <summary>"Renews in 7 days", "Expires today", "Expired 3 days ago", worded for the kind (a passport or warranty expires).</summary>
    public static string DueWords(Renewal renewal, DateOnly today)
    {
        var left = renewal.RenewsOn.DayNumber - today.DayNumber;
        var verb = Expires(renewal.Kind) ? "Expires" : "Renews";
        var past = Expires(renewal.Kind) ? "Expired" : "Was due";
        return left switch
        {
            < 0 => $"{past} {Wording.Ago(-left)}",
            0 => verb + " today",
            1 => verb + " tomorrow",
            _ => $"{verb} in {Wording.Days(left)}",
        };
    }

    /// <summary>Whether the kind runs out (a passport, a warranty, a licence) rather than renewing by itself.</summary>
    public static bool Expires(RenewalKind kind) => kind is RenewalKind.Passport or RenewalKind.DrivingLicence or RenewalKind.Warranty or RenewalKind.Contract;

    /// <summary>
    /// A change taken back, for Undo: each thing it changed goes back where it still is what the change made it, on the
    /// renewal as it is <paramref name="now"/>. A file kept with it or a renewal marked since stays.
    /// </summary>
    public static Renewal TakeBack(Renewal now, Renewal before, Renewal after)
    {
        T Back<T>(Func<Renewal, T> of) => EqualityComparer<T>.Default.Equals(of(now), of(after)) ? of(before) : of(now);
        return now with
        {
            Kind = Back(r => r.Kind), Name = Back(r => r.Name), ClientName = Back(r => r.ClientName), For = Back(r => r.For), CompanyId = Back(r => r.CompanyId),
            RenewsOn = Back(r => r.RenewsOn), OnDay = Back(r => r.OnDay), PeriodMonths = Back(r => r.PeriodMonths), Cost = Back(r => r.Cost), Price = Back(r => r.Price),
            Provider = Back(r => r.Provider), Notes = Back(r => r.Notes), RemindDaysBefore = Back(r => r.RemindDaysBefore),
            RemindDays = (now.RemindDays ?? []).SequenceEqual(after.RemindDays ?? []) ? before.RemindDays : now.RemindDays,
        };
    }

    /// <summary>
    /// What was changed in a form, on the renewal as it is stored <paramref name="now"/>: each thing the person left as
    /// it was when the form opened (<paramref name="opened"/>) stays as stored, so a renewal marked meanwhile isn't undone.
    /// </summary>
    public static Renewal ChangeOnto(Renewal now, Renewal opened, Renewal form)
    {
        T Of<T>(Func<Renewal, T> of) => EqualityComparer<T>.Default.Equals(of(form), of(opened)) ? of(now) : of(form);
        return now with
        {
            Kind = Of(r => r.Kind), Name = Of(r => r.Name), ClientName = Of(r => r.ClientName), For = Of(r => r.For), CompanyId = Of(r => r.CompanyId),
            RenewsOn = Of(r => r.RenewsOn), PeriodMonths = Of(r => r.PeriodMonths), Cost = Of(r => r.Cost), Price = Of(r => r.Price),
            Provider = Of(r => r.Provider), Notes = Of(r => r.Notes), RemindDaysBefore = Of(r => r.RemindDaysBefore),
            RemindDays = (form.RemindDays ?? []).SequenceEqual(opened.RemindDays ?? []) ? now.RemindDays : form.RemindDays,
        };
    }

    /// <summary>
    /// Renewed: on to the next date, a period on from the date it was due (not from today, so a late renewal keeps its
    /// day). One that happens once stays where it is.
    /// </summary>
    public static Renewal Next(Renewal renewal) =>
        renewal.PeriodMonths > 0 && NextDate(renewal) is var on ? renewal with { RenewsOn = on, OnDay = Day(renewal) is var day && day != on.Day ? day : null } : renewal;

    /// <summary>The date a period on, on the day of the month it really falls on.</summary>
    public static DateOnly NextDate(Renewal renewal)
    {
        var month = renewal.RenewsOn.AddMonths(renewal.PeriodMonths);
        return new DateOnly(month.Year, month.Month, Math.Min(Day(renewal), DateTime.DaysInMonth(month.Year, month.Month)));
    }

    // Kept from before a short month, unless the date was changed by hand since: then the date's own day.
    private static int Day(Renewal renewal) =>
        renewal.OnDay is { } day && renewal.RenewsOn.Day == Math.Min(day, DateTime.DaysInMonth(renewal.RenewsOn.Year, renewal.RenewsOn.Month)) ? day : renewal.RenewsOn.Day;

    /// <summary>
    /// A to-do to sort it: due a week before (today when that has passed), for whoever it is for, and kept by a key
    /// so the same renewal isn't made a task twice for one date.
    /// </summary>
    public static TaskItem MakeTask(Renewal renewal, string? whoName, DateOnly today, DateTimeOffset now)
    {
        var due = renewal.RenewsOn.AddDays(-7);
        var title = Title(renewal, whoName);
        return new TaskItem
        {
            Id = TaskItem.NewId(),
            Title = (Expires(renewal.Kind) ? "Renew " : "Sort the renewal of ") + (title != renewal.Name.Trim() || title.Length < 2 || char.IsUpper(title[1]) ? title : char.ToLowerInvariant(title[0]) + title[1..]),
            Notes = string.Join(" ", new[]
            {
                $"{DueWords(renewal, today)}, on {renewal.RenewsOn.ToString("dddd d MMMM yyyy", CultureInfo.InvariantCulture)}.",
                renewal.Provider is { Length: > 0 } p ? $"With {p.Trim()}." : null,
                renewal.Notes,
            }.Where(t => !string.IsNullOrWhiteSpace(t))),
            Due = due < today ? today : due,
            For = renewal.For,
            AutoKey = TaskKey(renewal),
            Created = now,
        };
    }

    /// <summary>An all-day diary entry on the date it renews or expires, in the diary given.</summary>
    public static Calendar.CalendarEvent ToEvent(Renewal renewal, string? whoName, string? diary) => new()
    {
        Id = string.Create(CultureInfo.InvariantCulture, $"ren-{renewal.Id}-{renewal.RenewsOn:yyyyMMdd}"),
        Title = (Expires(renewal.Kind) ? "Expires: " : "Renews: ") + Title(renewal, whoName),
        Date = renewal.RenewsOn,
        Notes = string.Join(", ", new[] { renewal.Provider, renewal.Notes }.Where(t => !string.IsNullOrWhiteSpace(t))) is { Length: > 0 } notes ? notes : null,
        Calendar = diary,
        Free = true,
    };

    /// <summary>Whether a diary entry was put there from a renewal (<see cref="ToEvent"/>), which takes no time that day.</summary>
    public static bool IsFromRenewal(Calendar.CalendarEvent entry) => entry.Id.StartsWith("ren-", StringComparison.Ordinal);

    /// <summary>What's wrong before a household or company renewal can be kept; empty when it's fine.</summary>
    public static IReadOnlyList<string> CheckPlanner(Renewal renewal)
    {
        var problems = new List<string>();
        if (string.IsNullOrWhiteSpace(renewal.Name))
            problems.Add("Say what it is, like Car insurance.");
        if (renewal.PeriodMonths is < 0 or > 120)
            problems.Add("Choose how often it repeats.");
        if (renewal.Cost < 0)
            problems.Add("The cost can't be less than nothing.");
        if (renewal.RemindDays is { } days && days.Any(d => d is < 0 or > 400))
            problems.Add("Remind between 0 and 400 days before.");
        return problems;
    }

    /// <summary>Days before as typed, "30, 7" or "183"; null when one can't be read.</summary>
    public static IReadOnlyList<int>? ReadDays(string typed)
    {
        var days = new List<int>();
        foreach (var part in typed.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries))
        {
            if (!int.TryParse(part.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var day))
                return null;
            days.Add(day);
        }
        return [.. days.Distinct().OrderDescending()];
    }

    public static string ShowDays(IEnumerable<int> days) => string.Join(", ", days.Select(d => d.ToString(CultureInfo.InvariantCulture)));

    public static RenewalState State(Renewal renewal, DateOnly today) =>
        renewal.RenewsOn < today ? RenewalState.Overdue
        : renewal.RenewsOn <= today.AddDays(ReminderDays(renewal).FirstOrDefault()) ? RenewalState.DueSoon
        : RenewalState.Fine;

    /// <summary>
    /// When it renews, with how far off that is for anything within two months: "14 Nov 2026, in 10 days",
    /// "3 Nov 2026, yesterday". Further off, just the date.
    /// </summary>
    public static string When(Renewal renewal, DateOnly today)
    {
        var days = renewal.RenewsOn.DayNumber - today.DayNumber;
        var date = renewal.RenewsOn.ToString("d MMM yyyy", CultureInfo.InvariantCulture);
        return days switch
        {
            >= 60 => date,
            > 1 => $"{date}, in {Wording.Days(days)}",
            _ => $"{date}, {Wording.Day(renewal.RenewsOn, today)}",
        };
    }

    /// <summary>The last day the renewal covers, e.g. 14 Nov 2026 to 13 Nov 2027.</summary>
    public static DateOnly CoversUntil(Renewal renewal) => NextDate(renewal).AddDays(-1);

    public static string TaskKey(Renewal renewal) => string.Create(CultureInfo.InvariantCulture, $"renewal:{renewal.Id}:{renewal.RenewsOn:yyyy-MM-dd}");
    public static string InvoiceKey(Renewal renewal) => string.Create(CultureInfo.InvariantCulture, $"renewal-invoice:{renewal.Id}:{renewal.RenewsOn:yyyy-MM-dd}");

    /// <summary>
    /// Whether this renewal's invoice was already drafted. Its date may have been put right since: a draft for a date less
    /// than half a period away is for the same renewal, so correcting the date doesn't bill the client twice.
    /// </summary>
    public static bool IsInvoiced(Renewal renewal, IReadOnlySet<string> drafted)
    {
        if (drafted.Contains(InvoiceKey(renewal)))
            return true;
        var start = $"renewal-invoice:{renewal.Id}:";
        return drafted.Any(k => k.StartsWith(start, StringComparison.Ordinal)
            && DateOnly.TryParseExact(k[start.Length..], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var on)
            && Math.Abs(on.DayNumber - renewal.RenewsOn.DayNumber) * 2 < Math.Max(1, renewal.PeriodMonths) * 28);
    }

    /// <summary>
    /// A reminder to renew, due on the renewal date, once the first of its reminders is reached; none for one whose
    /// reminders were cleared.
    /// </summary>
    public static IReadOnlyList<TaskItem> Reminders(IEnumerable<Renewal> renewals, IReadOnlySet<string> knownKeys, DateOnly today, DateTimeOffset now) =>
        renewals
            .Where(r => ReminderDays(r).Count > 0 && State(r, today) != RenewalState.Fine && !knownKeys.Contains(TaskKey(r)))
            .Select(r => new TaskItem
            {
                Id = TaskItem.NewId(),
                Title = $"Renew {r.Name}{(string.IsNullOrWhiteSpace(r.ClientName) ? "" : $" for {r.ClientName.Trim()}")}",
                Due = r.RenewsOn,
                Source = TaskSource.Auto,
                Customer = string.IsNullOrWhiteSpace(r.ClientName) ? null : r.ClientName.Trim(),
                AutoKey = TaskKey(r),
                Created = now,
            })
            .ToList();

    /// <summary>The invoice for one renewal period, dated today so it reaches the client before the renewal, from its company when known.</summary>
    public static Document InvoiceFor(Renewal renewal, DocumentSettings settings, DateOnly today, People.Company? company = null) =>
        DocumentDefaults.Complete(new Document
        {
            Kind = DocumentKind.Invoice,
            Origin = DocumentOrigin.New,
            Customer = new Customer { Name = renewal.ClientName!.Trim() },
            Reference = $"{KindLabel(renewal.Kind)} renewal {renewal.Name.Trim()}",
            Lines =
            [
                new Line
                {
                    Description = string.Create(CultureInfo.InvariantCulture, $"{KindLabel(renewal.Kind)} renewal: {renewal.Name.Trim()}, {renewal.RenewsOn:d MMM yyyy} to {CoversUntil(renewal):d MMM yyyy}"),
                    Quantity = 1,
                    UnitPrice = renewal.Price,
                },
            ],
        }, settings, today, company);

    /// <summary>
    /// Renewals the client pays for, inside the reminder window and not invoiced yet for this date,
    /// as (key, draft invoice) pairs. <paramref name="companyFor"/> gives the company that bills it.
    /// </summary>
    public static IReadOnlyList<(string Key, Document Invoice)> InvoicesDue(IEnumerable<Renewal> renewals, IReadOnlySet<string> drafted,
        DocumentSettings settings, DateOnly today, Func<Renewal, People.Company?>? companyFor = null) =>
        renewals
            .Where(r => r.Price > 0 && !string.IsNullOrWhiteSpace(r.ClientName))
            .Where(r => State(r, today) != RenewalState.Fine && !IsInvoiced(r, drafted))
            .Select(r => (InvoiceKey(r), InvoiceFor(r, settings, today, companyFor?.Invoke(r))))
            .ToList();

    /// <summary>
    /// Marks a renewal done: it moves on by one period, and if it cost something an expense is
    /// returned to add under Money, for its own company or else <paramref name="companyId"/>.
    /// </summary>
    public static (Renewal Next, MoneyEntry? Expense) Renewed(Renewal renewal, DateOnly paidOn, DateTimeOffset now, string? companyId = null) =>
        (Next(renewal),
         renewal.Cost is > 0 and var cost
            ? new MoneyEntry
            {
                Id = MoneyEntry.NewId(),
                Kind = EntryKind.Expense,
                Date = paidOn,
                Amount = cost,
                Party = string.IsNullOrWhiteSpace(renewal.Provider) ? renewal.Name.Trim() : renewal.Provider.Trim(),
                Category = renewal.Kind == RenewalKind.Domain ? "Domains" : "Hosting and servers",
                Note = $"{KindLabel(renewal.Kind)} renewal: {renewal.Name.Trim()}",
                CompanyId = renewal.CompanyId ?? companyId,
                Created = now,
            }
            : null);

    public static IReadOnlyList<string> Check(Renewal renewal)
    {
        var problems = new List<string>();
        if (string.IsNullOrWhiteSpace(renewal.Name))
            problems.Add("Give it a name, like the domain.");
        if (renewal.PeriodMonths is < 1 or > 120)
            problems.Add("Choose how often it renews.");
        if (renewal.Cost < 0)
            problems.Add($"Amounts can't be less than {Money.Show(0)}.");
        problems.AddRange(CheckCharge(renewal));
        if (renewal.RemindDaysBefore is < 0 or > 365)
            problems.Add("Remind between 0 and 365 days before.");
        return problems;
    }

    /// <summary>What's wrong with what a client is charged for it; empty when nothing is charged or it's fine.</summary>
    public static IReadOnlyList<string> CheckCharge(Renewal renewal) =>
        renewal.Price < 0 ? [$"Amounts can't be less than {Money.Show(0)}."]
        : renewal.Price > 0 && ClientDirectory.Key(renewal.ClientName).Length == 0 ? ["Choose the client to charge, or leave the charge empty."]
        : [];
}
