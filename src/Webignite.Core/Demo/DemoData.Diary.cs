using Webignite.Core.Calendar;
using Webignite.Core.Renewals;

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
    /// What expires or renews: Sam's car insurance in six days (its 7-day reminder due), the HubSpot plan, Alex's
    /// Society of Authors membership, the TV licence, home insurance, the ICO fee and the dishwasher's warranty.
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
}
