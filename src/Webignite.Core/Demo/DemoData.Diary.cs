using Webignite.Core.Calendar;
using Webignite.Core.Family;
using Webignite.Core.Renewals;
using Webignite.Core.Travel;

namespace Webignite.Core.Demo;

// The diaries, trips, family dates, renewals and travel profiles: two weeks ahead with Sam's quarter-end reviews and
// Alex's launch week as the busy peaks.
public static partial class DemoData
{
    private const string ZoomLink = "https://zoom.us/j/5550100200";

    private static List<CalendarEvent> Events(DateOnly today)
    {
        var list = new List<CalendarEvent>();
        void Add(string calendar, string title, int day, int? h = null, int m = 0, int minutes = 60, string? where = null, string? link = null, string? notes = null,
            string? customer = null, string[]? who = null)
        {
            TimeOnly? start = h is null ? null : new TimeOnly(h.Value, m);
            list.Add(new CalendarEvent
            {
                Id = $"demo-e-{list.Count + 1:00}",
                Title = title,
                Date = today.AddDays(day),
                Start = start,
                End = start?.AddMinutes(minutes),
                Location = where,
                JoinLink = link,
                Customer = customer,
                Notes = notes,
                Calendar = calendar,
                Attendees = who ?? [],
            });
        }

        // Today: Sam's coaching session runs into a meeting at Pipeline Partners' Leeds office.
        Add("sam", "Call with Brightwater: coaching session", 0, 11, 0, 60, "Zoom", ZoomLink,
            "Agenda: objection handling role-play, the new starters, January dates.", "Brightwater Logistics Ltd", ["Daniel Okafor"]);
        Add("sam", "Pipeline Partners: associate catch-up", 0, 11, 30, 60, "Pipeline Partners, Park Row, Leeds", notes: "Agenda: Q1 associate rate, the partners' day.", who: ["Marcus Hale"]);
        Add("family", "Isla: ballet", 0, 16, 15, 45, "Rainbow Ballet, Harrogate");
        // Tomorrow: an online call with nowhere to join, a planning session nobody is invited to, and the Greenway review.
        Add("sam", "Discovery call: Fenwick Dental Group", 1, 11, 30, 30, "Online", notes: "Agenda: their eight practices, how they sell plans, next steps.", who: ["Owen Fenwick"]);
        Add("sam", "Q1 coaching calendar: planning", 1, 14, 0, 60, "Mercer Sales Systems, Harrogate", notes: "Agenda: January to March delivery days.");
        Add("sam", "Greenway Software: pipeline rebuild review", 1, 15, 30, 45, "Zoom", ZoomLink,
            "Agenda: phase 1 sign-off and the new pipeline stages.\nThe credit on MSS-0138.\nPhase 2 quote: reporting and forecasting.", "Greenway Software Ltd", ["Leah Patel", "Priya Shah"]);
        Add("family", "Noah: dentist", 1, 9, 0, 30, "Oakwood Dental, Harrogate");
        // Alex's radio interview in York runs straight into coffee in Harrogate, with no time to drive between them.
        Add("alex", "BBC Radio York: launch interview", 2, 9, 0, 45, "BBC Radio York, Bootham Row, York", notes: "Agenda: The Salt Road, the launch night. Be in studio by 08:45.", who: ["Kate Morris (producer)"]);
        Add("alex", "Coffee with Helen Ward", 2, 10, 0, 45, "Bettys, Parliament Street, Harrogate", notes: "Agenda: launch week, the paperback cover.", who: ["Helen Ward"]);
        // People abroad, whose contacts carry their time zone: New York's time shows beside Alex's call today, and
        // Sam's call with Sydney falls at 3am for her, which the diary check flags.
        Add("alex", "Call with Hudson Lane Books", 0, 15, 0, 30, "Zoom", ZoomLink, "Agenda: the US edition, publication date, a cover for the US.", who: ["Jordan Blake"]);
        Add("sam", "Harbour Light Retail: coaching call", 2, 16, 0, 30, "Zoom", ZoomLink, "Agenda: their Christmas targets, the team's call scripts.", who: ["Mia Chen"]);
        // Sam's quarterly visit to Manchester: two days, a night in a hotel.
        Add("sam", "Train to Manchester (07:55 from Leeds)", 3, 7, 55, 55, notes: "TransPennine, booking TPE-4471. Northern 07:12 from Harrogate first.");
        Add("sam", "Kestrel Print Group: quarterly review", 3, 10, 30, 120, "Kestrel Print Group, Trafford Park, Manchester", null,
            "Agenda: the audit findings, CRM adoption, the overdue invoice MSS-0136.", "Kestrel Print Group", ["Ruth Abbott"]);
        Add("sam", "Dinner with Ruth Abbott", 3, 19, 0, 120, "Hawksmoor, Deansgate, Manchester", null, "Table for two, booked in Sam's name.", who: ["Ruth Abbott"]);
        Add("sam", "Brightwater: team workshop", 4, 9, 30, 180, "Brightwater Logistics, Salford Quays", null,
            "Agenda: pipeline hygiene, discovery questions, the Q1 plan. Visitor passes at reception.", "Brightwater Logistics Ltd", ["Daniel Okafor", "Chloe Hart"]);
        Add("sam", "Brightwater: one-to-ones with the new starters", 4, 13, 30, 120, "Brightwater Logistics, Salford Quays", null,
            "Agenda: twenty minutes each, their first calls.", "Brightwater Logistics Ltd", ["Daniel Okafor"]);
        Add("sam", "Train home (17:10 from Manchester Piccadilly)", 4, 17, 10, 80);
        Add("family", "Inset day at St Anne's: Noah and Isla off", 4);
        // Alex at the Northdale Book Festival in Durham: the drive, then the talk.
        Add("alex", "Drive to Durham (electric, charge at Scotch Corner)", 5, 11, 15, 105);
        Add("alex", "Northdale Book Festival: talk and signing", 5, 14, 0, 120, "Town Hall, Durham", null, "Agenda: 45-minute talk, Q&A, signing. Green room from 13:00.",
            "Northdale Book Festival", ["Graham Hollis"]);
        Add("family", "Noah: football tournament", 5, 10, 0, 180, "Hookstone Park, Harrogate");
        Add("family", "Theo: nursery Christmas party", 6, 10, 0, 90, "Little Acorns Nursery");
        // Launch week for The Salt Road: Alex's busy peak.
        Add("alex", "Larkspur Press: launch planning call", 8, 11, 0, 45, "Zoom", ZoomLink, "Agenda: launch night, the signing tour, review copies.", who: ["Helen Ward", "Tom Reid"]);
        Add("alex", "Launch night: The Salt Road", 9, 18, 30, 120, "Ripon Road Books, Harrogate", null, "Agenda: reading, Q&A, signing. 80 tickets sold.", who: ["Helen Ward", "Tom Reid"]);
        Add("alex", "BBC Radio Leeds: breakfast show", 10, 8, 15, 30, "BBC Radio Leeds, St Peter's Square, Leeds", null, "Agenda: the book, the launch.", who: ["Sunita Rao (producer)"]);
        Add("alex", "Signing, Waterstones York", 11, 12, 0, 90, "Waterstones, Coney Street, York", null, "Agenda: signing and a short reading.", who: ["Store events team"]);
        Add("alex", "Podcast recording: The Writing Room", 12, 11, 30, 60, "Zoom", ZoomLink, "Agenda: writing The Salt Road, research trips.", who: ["Lucy Grant"]);
        // Sam to Edinburgh for the Thistle kick-off.
        Add("sam", "Train to Edinburgh (09:05 from York)", 9, 9, 5, 150, notes: "LNER, booking LNR-88123. Hotel still to book.");
        Add("sam", "Thistle Analytics: sales kick-off workshop", 10, 13, 30, 210, "Thistle Analytics, Haymarket, Edinburgh", null,
            "Agenda: the year's targets, the sales stages, role-play.", "Thistle Analytics Ltd", ["Fraser McLeod"]);
        // Sam's quarter-end: every client wants a pipeline review.
        Add("sam", "Greenway: quarter-end pipeline review", 11, 11, 0, 60, "Zoom", ZoomLink, "Agenda: the quarter's numbers, deals at risk.", "Greenway Software Ltd", ["Leah Patel"]);
        Add("sam", "Brightwater: Q4 forecast review", 12, 14, 30, 60, "Zoom", ZoomLink, "Agenda: forecast against target, January plan.", "Brightwater Logistics Ltd", ["Daniel Okafor"]);
        Add("sam", "Pipeline Partners: quarter-end delivery review", 13, 11, 30, 60, "Zoom", ZoomLink, "Agenda: delivery days, Q1 rate.", who: ["Marcus Hale"]);
        Add("sam", "Kestrel: Q1 plan sign-off", 14, 14, 0, 45, "Zoom", ZoomLink, "Agenda: the Q1 plan.", "Kestrel Print Group", ["Ruth Abbott"]);
        // The family.
        Add("family", "Grandma Jean's birthday", 9, notes: "Present bought (John Lewis). Card still to post.");
        Add("family", "School pick-up: Grandma Jean (Sam and Alex both away)", 9, 15, 15, 30, "St Anne's Primary");
        Add("family", "Parents' evening: Ella (Fairfax Academy)", 10, 18, 0, 60, "Fairfax Academy");
        Add("family", "Nativity play: Isla", 12, 14, 0, 60, "St Anne's hall");
        Add("family", "Christmas jumper day", 11);
        // The weekly Zoom with both of them, on the next two Mondays.
        var toMonday = ((int)DayOfWeek.Monday - (int)today.DayOfWeek + 7) % 7;
        foreach (var week in new[] { 0, 7 })
            Add("sam", "Weekly catch-up with Sam and Alex", toMonday + week, 13, 0, 30, "Zoom", ZoomLink, "Agenda: done, coming up, needs a decision.", who: [Sam, Alex]);
        return list;
    }

    /// <summary>
    /// The trips: Sam's quarterly visit to Manchester by train (complete), Alex's drive to Durham for the festival,
    /// Sam's train to Edinburgh with no hotel booked yet, and the family's Christmas week in Cornwall, driven in the
    /// electric car with two charges on the way down and none planned on the long drive home, which the planner flags.
    /// </summary>
    public static IReadOnlyList<Trip> TripsFor(DateOnly today)
    {
        Leg L(string id, LegKind kind, string title, DateOnly date, int? start, int? end, string? from = null, string? to = null,
            string? provider = null, string? reference = null, DateOnly? until = null, bool electric = false) => new()
        {
            Id = id, Kind = kind, Title = title, Date = date, Starts = start is { } s ? new TimeOnly(s / 100, s % 100) : null,
            Ends = end is { } e ? new TimeOnly(e / 100, e % 100) : null, From = from, To = to, Provider = provider, Reference = reference, EndDate = until, Electric = electric,
        };
        var mcr = today.AddDays(3);
        var durham = today.AddDays(5);
        var edi = today.AddDays(9);
        var cornwall = today.AddDays(20);
        return
        [
            new()
            {
                Id = "demo-trip-manchester", Name = "Sam to Manchester, quarterly client visits", For = "sam", CompanyId = SalesId, Starts = mcr, Ends = mcr.AddDays(1),
                Legs =
                [
                    L("demo-leg-m1", LegKind.Train, "Northern 07:12 to Leeds", mcr, 712, 744, "Harrogate", "Leeds", "Northern", "TPE-4471"),
                    L("demo-leg-m2", LegKind.Train, "TransPennine 07:55 to Manchester", mcr, 755, 850, "Leeds", "Manchester Piccadilly", "TransPennine Express", "TPE-4471"),
                    L("demo-leg-m3", LegKind.Taxi, "Taxi to Trafford Park", mcr, 1000, 1025, "Manchester Piccadilly", "Kestrel Print Group, Trafford Park", "Street Cars"),
                    L("demo-leg-m4", LegKind.Venue, "Kestrel quarterly review with Ruth Abbott", mcr, 1030, 1230, to: "Kestrel Print Group, Trafford Park"),
                    L("demo-leg-m5", LegKind.Hotel, "Hotel Indigo Manchester", mcr, null, null, to: "Manchester", provider: "Hotel Indigo", reference: "47821993", until: mcr.AddDays(1)),
                    L("demo-leg-m6", LegKind.Restaurant, "Dinner with Ruth at Hawksmoor", mcr, 1900, 2100, to: "Deansgate, Manchester", reference: "HM-2210"),
                    L("demo-leg-m7", LegKind.Venue, "Brightwater workshop (visitor passes at reception)", mcr.AddDays(1), 930, 1530, to: "Brightwater Logistics, Salford Quays"),
                    L("demo-leg-m8", LegKind.Taxi, "Taxi to Piccadilly", mcr.AddDays(1), 1540, 1610, "Brightwater Logistics, Salford Quays", "Manchester Piccadilly", "Street Cars"),
                    L("demo-leg-m9", LegKind.Train, "TransPennine 17:10 home", mcr.AddDays(1), 1710, 1830, "Manchester Piccadilly", "Harrogate", "TransPennine Express", "TPE-4471"),
                ],
            },
            new()
            {
                Id = "demo-trip-durham", Name = "Alex to the Northdale Book Festival", For = "alex", CompanyId = BooksId, Starts = durham, Ends = durham,
                Legs =
                [
                    L("demo-leg-d1", LegKind.Car, "Drive to Durham", durham, 1115, 1300, "Harrogate", "Durham", electric: true),
                    L("demo-leg-d2", LegKind.EvCharging, "Charge at Scotch Corner (Instavolt)", durham, 1145, 1210, to: "Scotch Corner", provider: "Instavolt"),
                    L("demo-leg-d3", LegKind.Venue, "Talk and signing (authors' entrance, parking pass in the glovebox)", durham, 1400, 1600, to: "Town Hall, Durham", reference: "NBF-PASS-12"),
                    L("demo-leg-d4", LegKind.Car, "Drive home", durham, 1700, 1845, "Durham", "Harrogate", electric: true),
                ],
            },
            new()
            {
                Id = "demo-trip-edinburgh", Name = "Sam to Edinburgh, Thistle kick-off", For = "sam", CompanyId = SalesId, Starts = edi, Ends = edi.AddDays(1),
                Legs =
                [
                    L("demo-leg-e1", LegKind.Train, "LNER 09:05 to Edinburgh", edi, 905, 1135, "York", "Edinburgh Waverley", "LNER", "LNR-88123"),
                    L("demo-leg-e2", LegKind.Venue, "Thistle workshop", edi.AddDays(1), 1330, 1700, to: "Thistle Analytics, Haymarket, Edinburgh"),
                    L("demo-leg-e3", LegKind.Train, "LNER 17:40 home", edi.AddDays(1), 1740, 2015, "Edinburgh Waverley", "York", "LNER", "LNR-88123"),
                ],
            },
            new()
            {
                Id = "demo-trip-cornwall", Name = "Christmas week in Cornwall", For = "family", Starts = cornwall, Ends = cornwall.AddDays(6),
                Legs =
                [
                    L("demo-leg-c1", LegKind.Car, "Drive to St Ives", cornwall, 800, 1530, "Harrogate", "St Ives", electric: true),
                    L("demo-leg-c2", LegKind.EvCharging, "Charge at Tamworth services (Gridserve)", cornwall, 1000, 1040, to: "Tamworth", provider: "Gridserve"),
                    L("demo-leg-c3", LegKind.EvCharging, "Charge at Exeter services", cornwall, 1300, 1340, to: "Exeter", provider: "Gridserve"),
                    L("demo-leg-c4", LegKind.Hotel, "Gull Cottage, St Ives (key safe 4417)", cornwall, null, null, to: "St Ives", provider: "Cornish Cottages", reference: "CC-90231", until: cornwall.AddDays(6)),
                    L("demo-leg-c5", LegKind.Venue, "Eden Project (tickets on the family card)", cornwall.AddDays(2), 1000, 1500, to: "Eden Project, Bodelva", reference: "EDEN-55102"),
                    L("demo-leg-c6", LegKind.Restaurant, "Christmas Eve dinner, Porthgwidden Beach Cafe", cornwall.AddDays(4), 1800, 2000, to: "St Ives", reference: "PBC-6 people"),
                    L("demo-leg-c7", LegKind.Car, "Drive home", cornwall.AddDays(6), 1000, 1730, "St Ives", "Harrogate", electric: true),
                ],
            },
        ];
    }

    /// <summary>
    /// The Mercers' family dates (four invented children: Ella 12 at Fairfax Academy, Noah 9 and Isla 6 at St Anne's
    /// Primary, Theo 3 at Little Acorns Nursery): terms, the Christmas holidays, clubs each week, the dentist
    /// tomorrow, and Isla's birthday in ten days with the present not bought yet.
    /// </summary>
    public static IReadOnlyList<FamilyDate> FamilyFor(DateOnly today)
    {
        FamilyDate F(string id, FamilyKind kind, string title, DateOnly date, string? who = null, DateOnly? until = null,
            int? hour = null, string? where = null, string? gift = null, int minute = 0) => new()
        {
            Id = id, Kind = kind, Title = title, Who = who, Date = date, Until = until, Time = hour is { } h ? new TimeOnly(h, minute) : null, Where = where, Gift = gift,
        };
        DateOnly Born(int birthdayIn, int turning)
        {
            var next = today.AddDays(birthdayIn);
            return new DateOnly(next.Year - turning, next.Month, Math.Min(next.Day, 28));
        }
        return
        [
            F("demo-fam-1", FamilyKind.Term, "Autumn term at St Anne's", today.AddDays(-80), "Noah and Isla", today.AddDays(18)),
            F("demo-fam-2", FamilyKind.Holiday, "Christmas holidays", today.AddDays(19), until: today.AddDays(34)),
            F("demo-fam-3", FamilyKind.Club, "Swimming", today.AddDays(2 - 21), "Ella", today.AddDays(16), 17, "Harrogate Swim School"),
            F("demo-fam-4", FamilyKind.Club, "Football", today.AddDays(5 - 21), "Noah", today.AddDays(16), 10, "Harrogate Juniors FC, Hookstone Park"),
            F("demo-fam-5", FamilyKind.Appointment, "Dentist", today.AddDays(1), "Noah", hour: 9, where: "Oakwood Dental"),
            F("demo-fam-6", FamilyKind.Birthday, "Isla's birthday", Born(10, 7), "Isla", gift: "The Lego Friends treehouse"),
            F("demo-fam-7", FamilyKind.Other, "Nativity play", today.AddDays(12), "Isla", hour: 14, where: "St Anne's hall"),
            F("demo-fam-8", FamilyKind.Term, "Autumn term at Fairfax Academy", today.AddDays(-82), "Ella", today.AddDays(17)),
            F("demo-fam-9", FamilyKind.Club, "Ballet", today.AddDays(-21), "Isla", today.AddDays(14), 16, "Rainbow Ballet, Harrogate", minute: 15),
            F("demo-fam-10", FamilyKind.Club, "Drama club", today.AddDays(1 - 21), "Ella", today.AddDays(15), 15, "Fairfax Academy", minute: 30),
            F("demo-fam-11", FamilyKind.Birthday, "Ella's birthday", Born(95, 13), "Ella", gift: "Concert tickets"),
            F("demo-fam-12", FamilyKind.Birthday, "Noah's birthday", Born(160, 10), "Noah"),
            F("demo-fam-13", FamilyKind.Birthday, "Theo's birthday", Born(220, 4), "Theo"),
            F("demo-fam-14", FamilyKind.Other, "Christmas party at nursery", today.AddDays(6), "Theo", hour: 10, where: "Little Acorns Nursery"),
            F("demo-fam-15", FamilyKind.Holiday, "February half term", today.AddDays(78), until: today.AddDays(82)),
        ];
    }

    /// <summary>
    /// What expires or renews: Sam's car insurance in six days (its 7-day reminder due), the HubSpot plan, Alex's
    /// Society of Authors membership, the TV licence, home insurance, the ICO fee and the dishwasher's warranty. Sam's
    /// passport comes from his travel profile.
    /// </summary>
    public static IReadOnlyList<Renewal> RenewalsFor(DateOnly today)
    {
        Renewal R(string id, RenewalKind kind, string name, int inDays, string? who, string? company, int months, decimal? cost, string? provider, string? notes = null) => new()
        {
            Id = id, Kind = kind, Name = name, RenewsOn = today.AddDays(inDays), For = who, CompanyId = company, PeriodMonths = months, Cost = cost,
            Provider = provider, Notes = notes,
        };
        return
        [
            R("demo-ren-1", RenewalKind.CarInsurance, "Car insurance (the Volvo)", 6, "sam", null, 12, 612.40m, "Direct Line", "Renewal quote came by post; compare before it rolls over."),
            R("demo-ren-2", RenewalKind.Subscription, "HubSpot Starter plan", 15, "sam", SalesId, 12, 984m, "HubSpot", "Annual or monthly: Sam to decide."),
            R("demo-ren-3", RenewalKind.Membership, "Society of Authors membership", 45, "alex", BooksId, 12, 125m, "Society of Authors"),
            R("demo-ren-4", RenewalKind.TvLicence, "TV licence", 120, "family", null, 12, 174.50m, "TV Licensing"),
            R("demo-ren-5", RenewalKind.HomeInsurance, "Home insurance", 200, "family", null, 12, 486.00m, "Aviva"),
            R("demo-ren-6", RenewalKind.Other, "ICO data protection fee", 140, "sam", SalesId, 12, 52m, "Information Commissioner's Office"),
            R("demo-ren-7", RenewalKind.Warranty, "Dishwasher warranty", 90, "family", null, 0, null, "Bosch"),
            R("demo-ren-8", RenewalKind.Domain, "alexmercerbooks.example domain", 60, "alex", BooksId, 12, 14.99m, "123 Domains"),
        ];
    }

    /// <summary>The passport and card numbers on the demo profiles, kept in the demo's own password store (in memory) by name.</summary>
    public static IReadOnlyList<(string Name, string Number)> ProfileNumbers { get; } =
    [
        ("Travel/demo-tp-sam/passport", "548812345"), ("Travel/demo-tp-sam/demo-card-ba", "88123456"), ("Travel/demo-tp-sam/demo-card-rail", "TT2026441"),
        ("Travel/demo-tp-alex/passport", "561177889"), ("Travel/demo-tp-ella/passport", "570022113"),
    ];

    /// <summary>Travel profiles for Sam, Alex and Ella. Sam's passport runs out about five months from now, inside six months of the Manchester trip.</summary>
    public static IReadOnlyList<TravelProfile> ProfilesFor(DateOnly today) =>
    [
        new()
        {
            Id = "demo-tp-sam", Name = "Sam", PrincipalId = "sam", For = "sam", PassportName = "Samuel James Mercer", PassportCountry = "United Kingdom",
            PassportExpires = today.AddDays(150), Seat = SeatChoice.Window, Airports = "Leeds Bradford, Manchester", Stations = "Harrogate, Leeds, York",
            Hotels = "Quiet room, away from the lift; a desk",
            Cards =
            [
                new() { Id = "demo-card-ba", Kind = CardKind.FrequentFlyer, Name = "BA Executive Club" },
                new() { Id = "demo-card-rail", Kind = CardKind.Railcard, Name = "Two Together Railcard", Expires = today.AddDays(210) },
            ],
        },
        new()
        {
            Id = "demo-tp-alex", Name = "Alex", PrincipalId = "alex", For = "alex", PassportName = "Alexandra Mercer", PassportCountry = "United Kingdom",
            PassportExpires = today.AddDays(2100), Seat = SeatChoice.Aisle, Dietary = "Vegetarian", Stations = "Harrogate, York",
            Hotels = "EV charging on site",
        },
        new()
        {
            Id = "demo-tp-ella", Name = "Ella", For = "family", PassportName = "Ella Rose Mercer", PassportCountry = "United Kingdom",
            PassportExpires = today.AddDays(1300), Seat = SeatChoice.Window, Dietary = "No nuts",
        },
    ];

    /// <summary>Ella's swimming kit, Isla's ballet kit, Noah's PE kit on today's weekday (so My day shows it), and packing for Manchester and Cornwall.</summary>
    public static IReadOnlyList<KitList> KitListsFor(DateOnly today) =>
    [
        new() { Id = "demo-kit-swim", Name = "Swimming kit", Who = "Ella", For = KitFor.Club, ClubId = "demo-fam-3", Items = ["Costume", "Towel", "Goggles", "Swim hat", "Snack"] },
        new() { Id = "demo-kit-ballet", Name = "Ballet kit", Who = "Isla", For = KitFor.Club, ClubId = "demo-fam-9", Items = ["Leotard", "Ballet shoes", "Hair bobbles", "Water bottle"] },
        new() { Id = "demo-kit-pe", Name = "PE kit", Who = "Noah", For = KitFor.Weekday, Day = today.DayOfWeek, Items = ["Shorts", "T-shirt", "Trainers", "Water bottle"] },
        new() { Id = "demo-kit-manchester", Name = "Packing for Manchester", Who = "Sam", For = KitFor.Trip, TripId = "demo-trip-manchester",
            Items = ["Laptop and charger", "Workshop slides on a memory stick", "Printed audit for Ruth", "Visitor ID"] },
        new() { Id = "demo-kit-cornwall", Name = "Packing for Cornwall", Who = "Family", For = KitFor.Trip, TripId = "demo-trip-cornwall",
            Items = ["Car charging cable", "Wellies for everyone", "Theo's travel cot", "Presents (wrapped)", "Eden tickets on the phone"] },
    ];
}
