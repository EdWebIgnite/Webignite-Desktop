using Webignite.Core;
using Webignite.Core.Calendar;
using Webignite.Core.Clients;
using Webignite.Core.Documents;
using Webignite.Core.Finance;
using Webignite.Core.Notes;
using Webignite.Core.Projects;
using Webignite.Core.Tasks;
using Webignite.Core.Xero;

namespace Webignite.Core.Demo;

/// <summary>
/// A made-up South African web studio's month: clients, quotes and invoices in rand, mail, projects, a diary,
/// money, notes and client files. Every name, address and number is invented; addresses end in .example. The demo
/// walkthrough plays on it (Settings, Help and what's new), and tools/Showcase draws the website's pictures from it.
/// </summary>
public static class StudioDemo
{
    public static DemoSet Build(DateOnly today, DateTimeOffset now) => new()
    {
        Currency = "ZAR",
        Clients = Clients(),
        Contacts = Contacts(),
        Documents = Documents(today, now),
        Received = Money(today),
        Events = Events(today),
        Mail = Mail(now),
        Projects = Projects(today),
        Headings = Headings(),
        Tasks = Tasks(today),
        Todos = Todos(today, now),
        Notebooks = [new() { Id = "s-nb", Name = "Studio notebook", Folders = ["Clients", "Ideas", "How we work"], Created = now.AddDays(-40) }],
        Notes = Notes(now),
        Files = Files(),
    };

    private static List<Client> Clients() =>
    [
        new() { Id = "s-bramley", Name = "Bramley Builders", ContactPerson = "Pieter van Wyk", MainContactId = "s-p-pieter", Email = "pieter@bramleybuilders.example", Phone = "011 555 0142",
            Website = "bramleybuilders.example", Address = "14 Industria Road, Bramley, Johannesburg, 2090",
            Notes = "Building and renovation company. New website with a project gallery and a quote request form. Paid the 50% deposit." },
        new() { Id = "s-kendal", Name = "Kendal Coffee Roasters", ContactPerson = "Thandi Nkosi", MainContactId = "s-p-thandi", Email = "thandi@kendalcoffee.example", Phone = "021 555 0187",
            Website = "kendalcoffee.example", Address = "3 Bree Street, Cape Town, 8001", Notes = "Online shop for beans and subscriptions. Hosting and monthly content updates." },
        new() { Id = "s-fairfield", Name = "Fairfield Physio", ContactPerson = "Lucy Dawson", MainContactId = "s-p-lucy", Email = "lucy@fairfieldphysio.example", Phone = "031 555 0123",
            Website = "fairfieldphysio.example", Notes = "Three practices in Durban. Monthly SEO and the online booking page." },
        new() { Id = "s-karoo", Name = "Karoo Rest Guest Farm", ContactPerson = "Annelie Botha", MainContactId = "s-p-annelie", Email = "annelie@karoorest.example", Phone = "023 555 0164",
            Website = "karoorest.example", Address = "Swartberg Road, Prince Albert, 6930", Notes = "Guest farm. Wants a new site with direct bookings." },
        new() { Id = "s-umhlanga", Name = "Umhlanga Dental Studio", ContactPerson = "Dr Priya Naidoo", MainContactId = "s-p-priya", Email = "reception@umhlangadental.example", Phone = "031 555 0199",
            Notes = "Dental practice. Site care plan, billed monthly." },
        new() { Id = "s-swartland", Name = "Swartland Cellars", ContactPerson = "Johan Louw", MainContactId = "s-p-johan", Email = "johan@swartlandcellars.example", Phone = "022 555 0110",
            Website = "swartlandcellars.example", Notes = "Wine farm. Online shop and wine club, phase 1 under way." },
        new() { Id = "s-hillcrest", Name = "Hillcrest Accounting", ContactPerson = "Sipho Mthembu", MainContactId = "s-p-sipho", Email = "sipho@hillcrestaccounting.example", Phone = "031 555 0175",
            Notes = "Accounting firm. Logo refresh and a new brochure site." },
        new() { Id = "s-bluegum", Name = "Bluegum Montessori", ContactPerson = "Megan Fourie", MainContactId = "s-p-megan", Email = "office@bluegummontessori.example", Phone = "012 555 0136",
            Notes = "Pre-school in Pretoria. Enrolment form and a parents' page." },
    ];

    private static Person P(string id, string name, string company, string role, string email, string phone, string? client = null) =>
        new() { Id = id, Name = name, Company = company, Role = role, ClientId = client, Emails = [new ContactWay("Work", email)], Phones = [new ContactWay("Mobile", phone)] };

    private static List<Person> Contacts() =>
    [
        P("s-p-pieter", "Pieter van Wyk", "Bramley Builders", "Owner", "pieter@bramleybuilders.example", "082 555 0142", "s-bramley") with
            { Preferences = ["Prefers WhatsApp to long mails", "On site most mornings: call after 14:00"] },
        P("s-p-marlene", "Marlene Botha", "Bramley Builders", "Accounts", "accounts@bramleybuilders.example", "011 555 0143", "s-bramley"),
        P("s-p-thandi", "Thandi Nkosi", "Kendal Coffee Roasters", "Founder", "thandi@kendalcoffee.example", "083 555 0187", "s-kendal") with { KeepInTouchMonths = 3 },
        P("s-p-lucy", "Lucy Dawson", "Fairfield Physio", "Practice manager", "lucy@fairfieldphysio.example", "084 555 0123", "s-fairfield"),
        P("s-p-annelie", "Annelie Botha", "Karoo Rest Guest Farm", "Owner", "annelie@karoorest.example", "072 555 0164", "s-karoo"),
        P("s-p-priya", "Dr Priya Naidoo", "Umhlanga Dental Studio", "Principal dentist", "priya@umhlangadental.example", "082 555 0199", "s-umhlanga"),
        P("s-p-johan", "Johan Louw", "Swartland Cellars", "Marketing manager", "johan@swartlandcellars.example", "079 555 0110", "s-swartland"),
        P("s-p-sipho", "Sipho Mthembu", "Hillcrest Accounting", "Partner", "sipho@hillcrestaccounting.example", "083 555 0175", "s-hillcrest"),
        P("s-p-megan", "Megan Fourie", "Bluegum Montessori", "Principal", "megan@bluegummontessori.example", "082 555 0136", "s-bluegum"),
        P("s-p-kyle", "Kyle Pillay", "Pixel Lens Photography", "Photographer", "kyle@pixellens.example", "076 555 0158") with { Groups = ["Suppliers"] },
        P("s-p-zanele", "Zanele Dube", "Wordsmith Copy", "Copywriter", "zanele@wordsmithcopy.example", "081 555 0191") with { Groups = ["Suppliers"] },
    ];

    private static List<StoredDocument> Documents(DateOnly today, DateTimeOffset now)
    {
        StoredDocument Paper(string id, DocumentKind kind, string customer, DateOnly date, int dueIn, params (string What, decimal Qty, decimal Price)[] lines) =>
            new()
            {
                Id = id,
                Document = DocumentDefaults.Complete(new Document
                {
                    Kind = kind, Origin = DocumentOrigin.New, Customer = new Customer { Name = customer }, Date = date, DueOrExpiryDate = date.AddDays(dueIn), Currency = "ZAR",
                    Lines = [.. lines.Select(l => new Line { Description = l.What, Quantity = l.Qty, UnitPrice = l.Price })],
                }, new DocumentSettings(), today),
            };

        StoredDocument Sent(StoredDocument paper, string number, string status, decimal due, decimal paid, int sentDaysAgo, string to, int? paidDaysAgo = null) => paper with
        {
            Status = DocumentStatus.InXero,
            Settled = paidDaysAgo is { } p ? new SettledState { On = now.AddDays(-p), As = Settlement.Paid }
                : status == "ACCEPTED" ? new SettledState { On = now.AddDays(-sentDaysAgo / 3), As = Settlement.Accepted } : null,
            Delivery = new Delivery { Approved = paper.Document.Kind == DocumentKind.Invoice ? now.AddDays(-sentDaysAgo) : null, Emailed = now.AddDays(-sentDaysAgo), EmailedTo = to },
            Xero = paper.Xero with
            {
                Number = number, Id = "s-x-" + number.ToLowerInvariant(), Status = status, AmountDue = due, AmountPaid = paid,
                PaidOn = paidDaysAgo is { } d ? today.AddDays(-d) : null, Checked = now, State = XeroWriteState.Verified,
            },
        };

        var kendal = Paper("s-d-kendal", DocumentKind.Invoice, "Kendal Coffee Roasters", today.AddDays(-20), 14, ("Website hosting, monthly", 1, 450m), ("Content updates (hours)", 3.5m, 650m));
        var fairfield = Paper("s-d-fairfield", DocumentKind.Invoice, "Fairfield Physio", today.AddDays(-38), 30, ("Monthly SEO", 1, 2800m));
        var bramleyDeposit = Paper("s-d-bramley-dep", DocumentKind.Invoice, "Bramley Builders", today.AddDays(-16), 7, ("New website, 50% deposit", 1, 8850m));
        var umhlanga = Paper("s-d-umhlanga", DocumentKind.Invoice, "Umhlanga Dental Studio", today.AddDays(-3), 14,
            ("Site care plan: updates, backups and security", 1, 1450m), ("Team page: four new profiles", 1, 950m), ("Google Business Profile set-up", 1, 1200m));
        var swartlandDeposit = Paper("s-d-swartland-dep", DocumentKind.Invoice, "Swartland Cellars", today.AddDays(-6), 14, ("Online shop and wine club, phase 1 deposit", 1, 16500m));
        var hillcrest = Paper("s-d-hillcrest", DocumentKind.Invoice, "Hillcrest Accounting", today, 14, ("Logo refresh: three concepts, two rounds of changes", 1, 4200m), ("Business cards and letterhead", 1, 1800m), ("Brand guide, 8 pages", 1, 2500m));
        hillcrest = hillcrest with { Document = hillcrest.Document with { Reference = "Logo refresh", Notes = "Thank you for the work, Sipho. The final files are in the shared folder." } };
        var bramleyQuote = Paper("s-d-bramley-q", DocumentKind.Quote, "Bramley Builders", today.AddDays(-24), 30, ("New website, 6 pages", 1, 14500m), ("Project gallery", 1, 3200m));
        var karooQuote = Paper("s-d-karoo-q", DocumentKind.Quote, "Karoo Rest Guest Farm", today.AddDays(-4), 30,
            ("New website, 8 pages", 1, 16800m), ("Direct bookings with online payment", 1, 7500m), ("Photography, one day on the farm", 1, 6500m));
        var swartlandQuote = Paper("s-d-swartland-q", DocumentKind.Quote, "Swartland Cellars", today.AddDays(-30), 30, ("Online shop and wine club", 1, 33000m));
        var bluegumQuote = Paper("s-d-bluegum-q", DocumentKind.Quote, "Bluegum Montessori", today.AddDays(-1), 30, ("Online enrolment form", 1, 4800m), ("Parents' page with a login", 1, 6200m));
        var fairfieldQuote = Paper("s-d-fairfield-q", DocumentKind.Quote, "Fairfield Physio", today.AddDays(-9), 30, ("Booking page for the Ballito practice", 1, 3900m));
        var olderKendal = Paper("s-d-kendal-old", DocumentKind.Invoice, "Kendal Coffee Roasters", today.AddDays(-50), 14, ("Website hosting, monthly", 1, 450m), ("Content updates (hours)", 2, 650m));

        return
        [
            Sent(kendal, "INV-0214", "PAID", 0, 2725m, 20, "Thandi Nkosi", paidDaysAgo: 8),
            Sent(olderKendal, "INV-0201", "PAID", 0, 1750m, 50, "Thandi Nkosi", paidDaysAgo: 41),
            Sent(fairfield, "INV-0207", "AUTHORISED", 1300m, 1500m, 38, "Lucy Dawson"),
            Sent(bramleyDeposit, "INV-0216", "PAID", 0, 8850m, 16, "Marlene Botha", paidDaysAgo: 12),
            Sent(umhlanga, "INV-0219", "AUTHORISED", 3600m, 0, 3, "Dr Priya Naidoo"),
            Sent(swartlandDeposit, "INV-0218", "AUTHORISED", 16500m, 0, 6, "Johan Louw"),
            hillcrest,
            Sent(bramleyQuote, "QU-0088", "ACCEPTED", 0, 0, 24, "Pieter van Wyk"),
            Sent(karooQuote, "QU-0093", "SENT", 0, 0, 4, "Annelie Botha"),
            Sent(swartlandQuote, "QU-0086", "ACCEPTED", 0, 0, 30, "Johan Louw"),
            Sent(fairfieldQuote, "QU-0091", "SENT", 0, 0, 9, "Lucy Dawson"),
            bluegumQuote with { Status = DocumentStatus.AwaitingApproval, Source = DocumentSource.Claude },
        ];
    }

    private static List<MoneyEntry> Money(DateOnly today)
    {
        var list = new List<MoneyEntry>
        {
            new() { Id = "s-m-1", Kind = EntryKind.Received, Date = today.AddDays(-8), Amount = 2725m, Party = "Kendal Coffee Roasters", Note = "INV-0214", DocumentId = "s-d-kendal" },
            new() { Id = "s-m-2", Kind = EntryKind.Received, Date = today.AddDays(-12), Amount = 8850m, Party = "Bramley Builders", Note = "INV-0216", DocumentId = "s-d-bramley-dep" },
            new() { Id = "s-m-3", Kind = EntryKind.Received, Date = today.AddDays(-15), Amount = 1500m, Party = "Fairfield Physio", Note = "INV-0207, part", DocumentId = "s-d-fairfield" },
            new() { Id = "s-m-e1", Kind = EntryKind.Expense, Date = today.AddDays(-3), Amount = 1899m, Party = "Hosting provider", Category = "Hosting", Note = "Servers, monthly" },
            new() { Id = "s-m-e2", Kind = EntryKind.Expense, Date = today.AddDays(-6), Amount = 1150m, Party = "Adobe", Category = "Software and subscriptions" },
            new() { Id = "s-m-e3", Kind = EntryKind.Expense, Date = today.AddDays(-9), Amount = 2400m, Party = "Pixel Lens Photography", Category = "Subcontractors", Note = "Bramley site photos" },
            new() { Id = "s-m-e4", Kind = EntryKind.Expense, Date = today.AddDays(-11), Amount = 899m, Party = "Fibre internet", Category = "Internet and phone" },
        };
        for (var back = 1; back <= 22; back++)
        {
            var month = Dates.MonthStart(today).AddMonths(-back);
            list.Add(new() { Id = $"s-m-k{back}", Kind = EntryKind.Received, Date = month.AddDays(6), Amount = 1750m + 150m * (back % 3), Party = "Kendal Coffee Roasters", Note = "Hosting and updates" });
            list.Add(new() { Id = $"s-m-f{back}", Kind = EntryKind.Received, Date = month.AddDays(12), Amount = 2800m, Party = "Fairfield Physio", Note = "Monthly SEO" });
            list.Add(new() { Id = $"s-m-u{back}", Kind = EntryKind.Received, Date = month.AddDays(15), Amount = 1450m, Party = "Umhlanga Dental Studio", Note = "Site care plan" });
            list.Add(new() { Id = $"s-m-p{back}", Kind = EntryKind.Received, Date = month.AddDays(20), Amount = (6000m + 3500m * (back % 4)) * (back > 9 ? 0.8m : 1m), Party = back % 2 == 0 ? "Hillcrest Accounting" : "Bluegum Montessori", Note = "Project work" });
            list.Add(new() { Id = $"s-m-h{back}", Kind = EntryKind.Expense, Date = month.AddDays(3), Amount = 1899m, Party = "Hosting provider", Category = "Hosting" });
            list.Add(new() { Id = $"s-m-a{back}", Kind = EntryKind.Expense, Date = month.AddDays(5), Amount = 1150m, Party = "Adobe", Category = "Software and subscriptions" });
            list.Add(new() { Id = $"s-m-i{back}", Kind = EntryKind.Expense, Date = month.AddDays(11), Amount = 899m, Party = "Fibre internet", Category = "Internet and phone" });
        }
        return list;
    }

    private static List<CalendarEvent> Events(DateOnly today)
    {
        var list = new List<CalendarEvent>();
        void Add(string title, int day, int? h = null, int m = 0, int minutes = 60, string? where = null, string? link = null, string? customer = null, string[]? who = null, string calendar = "work")
        {
            TimeOnly? start = h is null ? null : new TimeOnly(h.Value, m);
            list.Add(new CalendarEvent
            {
                Id = $"s-e-{list.Count + 1:00}", Title = title, Date = today.AddDays(day), Start = start, End = start?.AddMinutes(minutes), Location = where, JoinLink = link,
                Customer = customer, Calendar = calendar, Attendees = who ?? [], Notes = "Agenda: where things stand, next steps.",
            });
        }
        Add("Bramley Builders: design review", 0, 10, 0, 60, "Teams", "https://teams.example/meet/1", "Bramley Builders", ["Pieter van Wyk"]);
        Add("Team stand-up", 0, 8, 30, 15, "Studio", who: ["Nadia", "Ruan"], calendar: "team");
        Add("Call with Karoo Rest about the quote", 0, 14, 30, 30, "Phone", customer: "Karoo Rest Guest Farm", who: ["Annelie Botha"]);
        Add("Swartland Cellars: shop workshop", 1, 9, 30, 120, "Swartland Cellars, Malmesbury", customer: "Swartland Cellars", who: ["Johan Louw"]);
        Add("Team stand-up", 1, 8, 30, 15, "Studio", who: ["Nadia", "Ruan"], calendar: "team");
        Add("Photo shoot at Bramley's show house", 2, 9, 0, 180, "Bramley, Johannesburg", customer: "Bramley Builders", who: ["Kyle Pillay"]);
        Add("Fairfield Physio: monthly SEO report", 2, 15, 0, 30, "Zoom", "https://zoom.example/j/2", "Fairfield Physio", ["Lucy Dawson"]);
        Add("Team stand-up", 2, 8, 30, 15, "Studio", who: ["Nadia", "Ruan"], calendar: "team");
        Add("Hillcrest Accounting: logo options", 3, 11, 0, 60, "Hillcrest, Durban", customer: "Hillcrest Accounting", who: ["Sipho Mthembu"]);
        Add("Team stand-up", 3, 8, 30, 15, "Studio", who: ["Nadia", "Ruan"], calendar: "team");
        Add("Bluegum Montessori: kick-off", 4, 10, 0, 60, "Teams", "https://teams.example/meet/3", "Bluegum Montessori", ["Megan Fourie"]);
        Add("Month-end: invoices and statements", 6, 9, 0, 90, "Studio", who: ["Nadia"]);
        Add("Kendal Coffee: Christmas specials page", 7, 11, 0, 45, "Zoom", "https://zoom.example/j/4", "Kendal Coffee Roasters", ["Thandi Nkosi"]);
        Add("Umhlanga Dental: site care check-in", 9, 14, 0, 30, "Phone", customer: "Umhlanga Dental Studio", who: ["Dr Priya Naidoo"]);
        Add("Swartland Cellars: wine club launch", 12, h: null);
        Add("Bramley Builders: go-live", 15, h: null);
        Add("Studio year-end lunch", 10, 12, 30, 150, "The Grill House", who: ["Nadia", "Ruan"], calendar: "team");
        Add("Karoo Rest: site visit", -3, 10, 0, 120, "Prince Albert", customer: "Karoo Rest Guest Farm", who: ["Annelie Botha"]);
        Add("Fairfield Physio: booking page review", -2, 11, 0, 45, "Zoom", "https://zoom.example/j/5", "Fairfield Physio", ["Lucy Dawson"]);
        Add("Swartland Cellars: product photos", -6, 9, 0, 240, "Malmesbury", customer: "Swartland Cellars", who: ["Johan Louw", "Kyle Pillay"]);
        Add("Bramley Builders: kick-off", -14, 10, 0, 90, "Bramley, Johannesburg", customer: "Bramley Builders", who: ["Pieter van Wyk"]);
        Add("Team planning", -7, 9, 0, 60, "Studio", who: ["Nadia", "Ruan"], calendar: "team");
        return list;
    }

    private static List<DemoMail> Mail(DateTimeOffset now)
    {
        var list = new List<DemoMail>();
        void M(string name, string address, string subject, string body, double hoursAgo, string group, bool seen = false, bool flagged = false) =>
            list.Add(new DemoMail($"s-mail-{list.Count + 1:000}", name, address, subject, body, now.AddHours(-hoursAgo), group, seen, flagged)
                { ToName = "Webignite", ToAddress = "hello@webignite.example" });

        M("Annelie Botha", "annelie@karoorest.example", "Quote for a new website: a few questions",
            "Hi Nadia,\n\nThanks for the quote, it looks good. A few questions before we go ahead:\n\n1. Can guests pay a deposit online when they book?\n2. Can we change the room prices ourselves in season?\n3. Could the photo day be in early February, when the veld is green?\n\nWe'd like the new site live before Easter if possible. Can we talk on Thursday?\n\nKind regards,\nAnnelie\nKaroo Rest Guest Farm\nSwartberg Road, Prince Albert", 2, "quotes", flagged: true);
        M("Pieter van Wyk", "pieter@bramleybuilders.example", "Gallery photos for the new site",
            "Morning,\n\nKyle can come to the show house on Wednesday at 9. I'll make sure the painters are out by then.\n\nCan you send me the list of shots you need?\n\nPieter", 4, "wants-time");
        M("Lucy Dawson", "lucy@fairfieldphysio.example", "Booking page for Ballito",
            "Hi,\n\nWe're opening the Ballito practice on 1 February. Could the booking page take bookings for all three practices, each with its own therapists?\n\nThanks!\nLucy", 7, "decision");
        M("Johan Louw", "johan@swartlandcellars.example", "Wine club: monthly or quarterly?",
            "Hi Nadia,\n\nThe team can't agree: monthly boxes or quarterly? Can the shop do both, and members pick?\n\nJohan", 9, "decision");
        M("Thandi Nkosi", "thandi@kendalcoffee.example", "Christmas specials",
            "Hi there,\n\nWe'd like a Christmas page with gift boxes from 1 December. I'll send photos this week.\n\nThandi", 20, "support", seen: true);
        M("Marlene Botha", "accounts@bramleybuilders.example", "Proof of payment: INV-0216",
            "Good day,\n\nPlease find attached proof of payment for invoice INV-0216.\n\nRegards,\nMarlene Botha\nAccounts, Bramley Builders", 30, "wants-money", seen: true);
        M("Megan Fourie", "office@bluegummontessori.example", "Enrolment form for 2027",
            "Hello,\n\nWe'd like parents to enrol online for 2027, with the documents uploaded on the form. What would that cost?\n\nWarm regards,\nMegan", 26, "quotes");
        M("Dr Priya Naidoo", "reception@umhlangadental.example", "New team photos",
            "Hi,\n\nThe new team photos are in the shared folder. Could they go on the team page this week?\n\nThank you,\nReception, Umhlanga Dental Studio", 32, "support", seen: true);
        M("Sipho Mthembu", "sipho@hillcrestaccounting.example", "Logo options: we like option B",
            "Hi Nadia,\n\nWe all like option B, maybe a touch darker on the green. Could we see it on the business cards?\n\nSipho", 44, "decision", seen: true);
        M("Kyle Pillay", "kyle@pixellens.example", "Invoice: Bramley site photos",
            "Hi,\n\nMy invoice for the Bramley shoot is attached. Thanks for the work!\n\nKyle", 50, "wants-money", seen: true);
        M("Zanele Dube", "zanele@wordsmithcopy.example", "Home page copy for Swartland",
            "Hi Nadia,\n\nHere's the first draft of the home page and the wine club page. Shout if the tone is off.\n\nZanele", 56, "fyi", seen: true);
        M("Hosting provider", "billing@hosting.example", "Your servers renew next month",
            "Hello,\n\nYour managed hosting renews on 15 January. Nothing is needed if your details are up to date.", 70, "fyi", seen: true);
        M("Johan Louw", "johan@swartlandcellars.example", "Product photos are ready",
            "Morning!\n\nThe product photos from Friday are done. 48 bottles, white background. Link to follow.\n\nJohan", 80, "fyi", seen: true);
        M("Lucy Dawson", "lucy@fairfieldphysio.example", "Meeting on Wednesday",
            "Hi,\n\nCan we move Wednesday's SEO report to 15:00? I have a patient at 14:00.\n\nLucy", 3, "wants-time");
        return list;
    }

    private static List<Project> Projects(DateOnly today) =>
    [
        new() { Id = "s-proj-bramley", Name = "Bramley Builders: new website", ClientId = "s-bramley", Colour = "#586BA4", Due = today.AddDays(15), Health = ProjectHealth.OnTrack,
            Notes = "Six pages, a project gallery and a quote request form. Go-live in two weeks.",
            Updates = [new StatusUpdate("s-upd-bramley", ProjectHealth.OnTrack, "Home and About pages signed off. Gallery photos come in this week.", "me", new DateTimeOffset(today.AddDays(-2).ToDateTime(new TimeOnly(10, 0))))],
            People =
            [
                new ProjectPerson { Id = "s-pp-pieter", ContactId = "s-p-pieter", Role = "Decision maker", GetsUpdates = true },
                new ProjectPerson { Id = "s-pp-finance", Role = "Finance" },
            ],
            Sessions =
            [
                new ProjectSession { Id = "s-ses-kickoff", Title = "Kick-off", Date = today.AddDays(-9), Start = new(10, 0), End = new(11, 0), Place = "Bramley's yard", Who = "Pieter van Wyk",
                    Notes = "Six pages and a gallery. Pieter wants the quote form on every page.\n[ ] Ask for the crew photos\n[ ] Check the domain's renewal date",
                    NotesHtml = "" },
                new ProjectSession { Id = "s-ses-review", Title = "Design review", Date = today.AddDays(2), Start = new(14, 0), End = new(15, 0), Place = "Teams", Who = "Pieter van Wyk" },
            ],
            Feedback =
            [
                new FeedbackAsk { Id = "s-fb-brief", About = "Brief and quote", AboutId = "s-fb-1", AskedOf = "Pieter van Wyk", Rating = 4,
                    Asked = new DateTimeOffset(today.AddDays(-16).ToDateTime(new TimeOnly(9, 0))), Answered = new DateTimeOffset(today.AddDays(-15).ToDateTime(new TimeOnly(11, 0))) },
                new FeedbackAsk { Id = "s-fb-design", About = "Home page design", AboutId = "s-fb-2", AskedOf = "Pieter van Wyk", Asked = new DateTimeOffset(today.AddDays(-2).ToDateTime(new TimeOnly(9, 0))) },
            ] },
        new() { Id = "s-proj-swartland", Name = "Swartland Cellars: shop and wine club", ClientId = "s-swartland", Colour = "#8E6CC4", Due = today.AddDays(12), Health = ProjectHealth.AtRisk,
            Notes = "Online shop, wine club sign-up and monthly boxes.",
            Updates = [new StatusUpdate("s-upd-swartland", ProjectHealth.AtRisk, "Waiting on product photos and prices for the wine club boxes.", "me", new DateTimeOffset(today.AddDays(-6).ToDateTime(new TimeOnly(15, 0))))],
            People = [new ProjectPerson { Id = "s-pp-johan", ContactId = "s-p-johan", Role = "Decision maker", GetsUpdates = true }] },
        new() { Id = "s-proj-hillcrest", Name = "Hillcrest Accounting: logo refresh", ClientId = "s-hillcrest", Colour = "#2A9D8F", Due = today.AddDays(9), Health = ProjectHealth.OnTrack },
        new() { Id = "s-proj-studio", Name = "Studio admin", Colour = "#F2B84B", Notes = "Invoices, renewals, the portfolio and everything that isn't a client project." },
    ];

    private static List<Heading> Headings()
    {
        var list = new List<Heading>();
        void H(string project, params string[] names)
        {
            foreach (var name in names)
                list.Add(new Heading { Id = $"s-h-{list.Count + 1:00}", ProjectId = project, Name = name, Order = list.Count });
        }
        H("s-proj-bramley", "To do", "Design", "Build", "Launch");
        H("s-proj-swartland", "To do", "In progress", "With the client", "Done");
        H("s-proj-bramley", ClientNeeds.HeadingName, ProjectForms.HeadingName);
        return list;
    }

    private static List<ProjectTask> Tasks(DateOnly today)
    {
        var list = new List<ProjectTask>();
        void T(string project, string? heading, string title, int? due, string? who = "me", TaskPriority priority = TaskPriority.Normal, bool done = false, int? start = null,
            string[]? tags = null, bool milestone = false)
        {
            list.Add(new ProjectTask
            {
                Id = $"s-t-{list.Count + 1:00}", ProjectId = project, HeadingId = heading, Title = title, Due = due is null ? null : today.AddDays(due.Value),
                Start = start is null ? null : today.AddDays(start.Value), AssignedTo = who, Priority = priority, Done = done, Tags = tags ?? [], Milestone = milestone, Order = list.Count,
            });
        }
        T("s-proj-bramley", "s-h-01", "Write the quote request form questions", 3, "partner", tags: ["content"], start: 1);
        T("s-proj-bramley", "s-h-01", "Point the domain at the new site", 14, "partner", start: 13);
        T("s-proj-bramley", "s-h-02", "Home page design", 1, priority: TaskPriority.High, tags: ["design"], start: -4);
        T("s-proj-bramley", "s-h-02", "Gallery layout", 4, tags: ["design"], start: 1);
        T("s-proj-bramley", "s-h-02", "Pick the shots for the gallery", 2, "partner", start: 2);
        T("s-proj-bramley", "s-h-03", "Build the page templates", 8, priority: TaskPriority.High, start: 3);
        T("s-proj-bramley", "s-h-03", "Set up the quote request form", 9, "partner", start: 6);
        T("s-proj-bramley", "s-h-03", "Speed and SEO check", 12, tags: ["seo"], start: 10);
        T("s-proj-bramley", "s-h-04", "Client sign-off", 13, start: 12);
        T("s-proj-bramley", "s-h-04", "Go live", 15, tags: ["launch"], milestone: true);
        T("s-proj-bramley", "s-h-02", "Sitemap and page list", -5, done: true, start: -9);
        T("s-proj-bramley", "s-h-02", "Mood board", -3, "partner", done: true, start: -7);
        T("s-proj-swartland", "s-h-05", "Wine club sign-up page", 6, priority: TaskPriority.High);
        T("s-proj-swartland", "s-h-06", "Product pages for 48 wines", 4, "partner");
        T("s-proj-swartland", "s-h-06", "Card payments and delivery fees", 5);
        T("s-proj-swartland", "s-h-07", "Home page copy: waiting on Johan", 2, "partner");
        T("s-proj-swartland", "s-h-08", "Shop design signed off", -4, done: true);
        T("s-proj-hillcrest", null, "Option B in a darker green", 1, priority: TaskPriority.High, tags: ["design"]);
        T("s-proj-hillcrest", null, "Business card mock-up", 3, tags: ["design"]);
        T("s-proj-studio", null, "Send month-end statements", 6);
        T("s-proj-studio", null, "Add Fairfield Physio to the portfolio", 5, "partner");
        T("s-proj-studio", null, "Follow up the Karoo Rest quote", 0, priority: TaskPriority.High);
        // What Bramley still has to send.
        void Need(string title, int askedAgo, int? due, bool done = false)
        {
            T("s-proj-bramley", "s-h-09", title, due, done: done);
            list[^1] = list[^1] with { ClientNeed = true, WaitingFor = "Pieter van Wyk", WaitingSince = today.AddDays(-askedAgo) };
        }
        Need("Logo files, the original artwork", 8, -1);
        Need("Names and photos of the site managers", 5, 3);
        Need("Words for the About page", 12, -4, done: true);
        // And the survey running on the site.
        T("s-proj-bramley", "s-h-10", "What visitors want from the new site", 9);
        list[^1] = list[^1] with { IsForm = true, FormLink = "https://forms.example/bramley-visitors", FormFor = "visitors to the site", FormOpen = true, Start = today.AddDays(-6), FormResponses = 17 };
        return list;
    }

    private static List<TaskItem> Todos(DateOnly today, DateTimeOffset now) =>
    [
        new() { Id = "s-todo-1", Title = "Reply to Annelie about the booking deposit", Due = today, Created = now },
        new() { Id = "s-todo-2", Title = "Shot list for Wednesday's photo shoot", Due = today.AddDays(1), Created = now },
        new() { Id = "s-todo-3", Title = "Renew the studio's domain", Due = today.AddDays(4), Created = now },
    ];

    private static List<Note> Notes(DateTimeOffset now)
    {
        Note N(string id, string folder, string title, string text, int daysAgo, string? client = null, string? project = null, bool pinned = false) => new()
        {
            Id = id, NotebookId = "s-nb", Folder = folder, Title = title, Text = text, ClientId = client, ProjectId = project, Pinned = pinned,
            Created = now.AddDays(-daysAgo - 2), Changed = now.AddDays(-daysAgo),
        };
        return
        [
            N("s-note-1", "Clients", "Bramley Builders: kick-off notes",
                "Six pages: home, about, services, gallery, testimonials, contact.\nThey want the gallery sorted by kind of job.\n- Logo files from Pieter by Friday\n- Show house photos on Wednesday\n- Quote form goes to Pieter and Marlene", 1, "s-bramley", "s-proj-bramley", pinned: true),
            N("s-note-2", "Clients", "Swartland Cellars: wine club ideas",
                "Members pick monthly or quarterly boxes.\n- Six or twelve bottles\n- Members' price on the shop\n- Free delivery in the Western Cape", 3, "s-swartland", "s-proj-swartland"),
            N("s-note-3", "How we work", "Launch checklist",
                "- Speed check on a phone\n- Contact form goes to the right people\n- Google Business Profile updated\n- Backups switched on\n- Client shown how to log in", 6, pinned: true),
            N("s-note-4", "Ideas", "Portfolio page ideas", "Show before and after for each site, with the speed score next to it.", 9),
        ];
    }

    private static List<DemoFile> Files() =>
    [
        new("Bramley Builders", "Website brief.pdf", "Bramley Builders website brief", 20),
        new("Bramley Builders", "Sitemap.docx", "Sitemap", 14),
        new("Bramley Builders", "Home page copy.docx", "Building in Johannesburg since 1998.", 6),
        new("Bramley Builders", "Quote QU-0088.pdf", "Quote", 24),
        new("Bramley Builders", "Invoice INV-0216.pdf", "Invoice", 16),
        new("Bramley Builders", "Logo.svg", "<svg/>", 18),
        new("Bramley Builders", "Gallery shot list.xlsx", "Shots", 1),
        new("Kendal Coffee Roasters", "Christmas specials.docx", "Gift boxes", 2),
        new("Swartland Cellars", "Wine list 2027.xlsx", "Wines", 5),
        new("Karoo Rest Guest Farm", "Room rates.pdf", "Rates", 4),
        new("Fairfield Physio", "SEO report November.pdf", "Report", 10),
        new("Hillcrest Accounting", "Logo options.pdf", "Options", 2),
        new("Umhlanga Dental Studio", "Team photos.zip", "Photos", 7),
        new("Bluegum Montessori", "Enrolment form 2027.docx", "Form", 1),
    ];
}
