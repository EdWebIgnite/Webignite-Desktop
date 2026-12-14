using Webignite.Core.Calendar;
using Webignite.Core.Clients;
using Webignite.Core.Documents;
using Webignite.Core.Finance;
using Webignite.Core.Notes;
using Webignite.Core.Projects;
using Webignite.Core.Renewals;
using Webignite.Core.Retainers;
using Webignite.Core.Tasks;

namespace Webignite.Core.Demo;

/// <summary>A mail in a demo inbox: who sent it, what it says, and the triage group it belongs to.</summary>
public sealed record DemoMail(string Id, string FromName, string FromAddress, string Subject, string Body, DateTimeOffset Received, string Group, bool Seen = false, bool Flagged = false)
{
    /// <summary>A PDF the mail carries (a receipt or an invoice), with the words printed on it.</summary>
    public string? AttachmentName { get; init; }
    public string? AttachmentText { get; init; }

    /// <summary>The mailbox it is in: Sam's (looked after by the assistant) or Alex Mercer Books' office.</summary>
    public string Mailbox { get; init; } = DemoData.SamMailbox;

    /// <summary>Who it was written to: the mailbox's owner, or the assistant when Sam or Alex writes.</summary>
    public string? ToName { get; init; }
    public string? ToAddress { get; init; }
}

/// <summary>A mail the assistant sent, in a Sent folder: some answered, some gone quiet.</summary>
public sealed record DemoSentMail(string Id, string ToName, string ToAddress, string Subject, string Body, DateTimeOffset Sent)
{
    public string Mailbox { get; init; } = DemoData.SamMailbox;
}

/// <summary>A card spend, with whether a receipt is in and which card paid for it.</summary>
public sealed record DemoSpend(MoneyEntry Entry, string Card, bool HasReceipt);

/// <summary>A file in a client's folder: the folder (the client's company name), the file's name and its words.</summary>
public sealed record DemoFile(string Folder, string Name, string Text, int DaysAgo);

/// <summary>Everything the demo puts in an empty data folder.</summary>
public sealed record DemoSet
{
    public IReadOnlyList<Client> Clients { get; init; } = [];
    public IReadOnlyList<Person> Contacts { get; init; } = [];
    public IReadOnlyList<StoredDocument> Documents { get; init; } = [];
    public IReadOnlyList<MoneyEntry> Received { get; init; } = [];
    public IReadOnlyList<DemoSpend> Spends { get; init; } = [];

    /// <summary>Supplier's bills: one per company in the month-end's month, and an older one paid.</summary>
    public IReadOnlyList<SupplierBill> Bills { get; init; } = [];
    public IReadOnlyList<Webignite.Core.Travel.Trip> Trips { get; init; } = [];
    public IReadOnlyList<Webignite.Core.Family.FamilyDate> Family { get; init; } = [];
    public IReadOnlyList<CalendarEvent> Events { get; init; } = [];
    public IReadOnlyList<DemoMail> Mail { get; init; } = [];
    public IReadOnlyList<DemoSentMail> Sent { get; init; } = [];
    public IReadOnlyList<Project> Projects { get; init; } = [];
    public IReadOnlyList<Heading> Headings { get; init; } = [];
    public IReadOnlyList<ProjectTask> Tasks { get; init; } = [];
    public IReadOnlyList<TaskItem> Todos { get; init; } = [];
    public IReadOnlyList<Renewal> Renewals { get; init; } = [];
    public IReadOnlyList<Webignite.Core.Travel.TravelProfile> Profiles { get; init; } = [];
    public IReadOnlyList<Webignite.Core.Family.KitList> KitLists { get; init; } = [];
    public IReadOnlyList<Retainer> Retainers { get; init; } = [];
    public IReadOnlyList<RecurringExpense> Recurring { get; init; } = [];
    public IReadOnlyList<Notebook> Notebooks { get; init; } = [];
    public IReadOnlyList<Note> Notes { get; init; } = [];
    public IReadOnlyList<DemoFile> Files { get; init; } = [];
}

/// <summary>
/// The demo: a remote PA's three weeks with an invented UK couple, Sam and Alex Mercer, who each run a limited
/// company. Sam coaches sales teams and fixes their sales systems (Mercer Sales Systems Ltd, also delivering work
/// through a partner consultancy, Pipeline Partners); Alex is an author (Alex Mercer Books Ltd) with a book out
/// in launch week. Four children, three diaries (Sam's, Alex's and the family's), two Capital on Tap cards and a
/// family card. Every name, address and number is made up; addresses use the reserved .example ending, so nothing
/// here can reach anyone. It is built around the day it is loaded, so it always looks current.
/// </summary>
public static partial class DemoData
{
    public const string Currency = "GBP";
    public const string Sam = "Sam Mercer";
    public const string Alex = "Alex Mercer";
    public const string Sales = "Mercer Sales Systems Ltd";
    public const string Books = "Alex Mercer Books Ltd";
    public const string Family = "Family";
    public const string SalesId = "sales";
    public const string BooksId = "books";

    /// <summary>Sam's and Alex's own addresses, which they write to the assistant from.</summary>
    public const string SamEmail = "sam@mercersales.example";
    public const string AlexEmail = "alex@alexmercerbooks.example";

    /// <summary>The two mailboxes: Sam's inbox, which the assistant looks after, and Alex Mercer Books' office.</summary>
    public const string SamMailbox = "demo-mailbox";
    public const string BooksMailbox = "demo-mailbox-books";
    public const string SamMailboxAddress = "assistant@mercersales.example";
    public const string BooksMailboxAddress = "office@alexmercerbooks.example";

    /// <summary>The assistant's name, as the demo's mail is signed.</summary>
    public const string Me = "Eddie";

    public const string SalesCard = "Capital on Tap, Mercer Sales Systems";
    public const string BooksCard = "Capital on Tap, Alex Mercer Books";
    public const string FamilyCard = "Family card";
    public const string SalesCardId = "sales-cot";
    public const string BooksCardId = "books-cot";
    public const string FamilyCardId = "family-card";

    /// <summary>The people the assistant works for: Sam, Alex, and the family for family tasks.</summary>
    public static IReadOnlyList<Principal> People { get; } =
        [new("sam", "Sam", "#586BA4"), new("alex", "Alex", "#2A9D8F"), new("family", Family, "#E07AA6", Family: true)];

    /// <summary>
    /// The two companies, each in its own colour, both in pounds and neither VAT registered (no VAT or tax returns
    /// in the job), each numbering its own quotes and invoices and mailing them from its own mailbox.
    /// </summary>
    public static Webignite.Core.People.CompanySettings Companies { get; } = new()
    {
        Companies =
        [
            new(SalesId, Sales, "#324376")
            {
                Currency = Currency, XeroTenantName = Sales, VatRegistered = false, QuotePrefix = "MSQ-", InvoicePrefix = "MSS-", MailboxId = SamMailbox,
                AccountantName = "Hannah Lowe", AccountantEmail = "hannah@loweandpartners.example",
            },
            new(BooksId, Books, "#F68E5F")
            {
                Currency = Currency, XeroTenantName = Books, VatRegistered = false, QuotePrefix = "AMQ-", InvoicePrefix = "AMB-", MailboxId = BooksMailbox,
                AccountantName = "Ravi Desai", AccountantEmail = "ravi@desaiandco.example",
            },
        ],
    };

    /// <summary>The three diaries looked after: Sam's, Alex's and the family's.</summary>
    public static IReadOnlyList<DiaryCalendar> Calendars { get; } =
        [new("sam", "Sam", "#586BA4"), new("alex", "Alex", "#2A9D8F"), new("family", Family, "#E07AA6", Family: true)];

    /// <summary>The labels on the demo's tasks, each in a colour well apart from the others; diary chips coloured by diary.</summary>
    public static Webignite.Core.Layout.ColourCodingSettings ColourCoding { get; } = new()
    {
        Tags = new Dictionary<string, string>
        {
            ["decision"] = "#5B4B8A", ["events"] = "#F2B84B", ["buy"] = "#4FB3BF", ["travel"] = "#7FA7E0", ["school"] = "#F5DD90", ["pay"] = "#C8553D",
        },
    };

    /// <summary>The diaries with the UK clock and the assistant's 1pm to 5pm SAST (11:00 to 15:00 UK), as the demo runs on.</summary>
    public static DiarySettings DiarySetup { get; } = new()
    {
        Calendars = Calendars,
        TheirZone = "Europe/London",
        MyZone = "Africa/Johannesburg",
        WorkStart = new(11, 0),
        WorkEnd = new(15, 0),
    };

    /// <summary>The triage groups the demo mail falls into, as mail categories (keyword, name, colour).</summary>
    public static IReadOnlyList<(string Keyword, string Name, string Colour)> MailGroups { get; } =
    [
        ("wants-time", "Wants time", "blue"),
        ("wants-money", "Wants money", "orange"),
        ("decision", "Needs a decision", "purple"),
        ("family", "Family", "pink"),
        ("fyi", "FYI", "grey"),
    ];

    /// <summary>Who a card's spends belong to: each Capital on Tap card to its company, the family card to the family.</summary>
    public static string CardOwner(string card) => card switch
    {
        SalesCard => Sales,
        BooksCard => Books,
        _ => Family,
    };

    /// <summary>
    /// The three cards with this month's budgets: Sam's for client entertainment (Marketing), travel and software;
    /// Alex's for office, travel, events (Marketing) and software; the family's for gifts, kids' clubs, meals out and
    /// bookings.
    /// </summary>
    public static CardSettings CardSetup { get; } = new()
    {
        Cards =
        [
            new(SalesCardId, SalesCard) { CompanyId = SalesId, Holder = Sam, HolderEmail = SamEmail },
            new(BooksCardId, BooksCard) { CompanyId = BooksId, Holder = Alex, HolderEmail = AlexEmail },
            new(FamilyCardId, FamilyCard) { Holder = Alex, HolderEmail = AlexEmail },
        ],
        Budgets =
        [
            new(SalesCardId, "Travel", 600m),
            new(SalesCardId, "Marketing", 250m),
            new(SalesCardId, "Software and subscriptions", 150m),
            new(BooksCardId, "Office", 100m),
            new(BooksCardId, "Travel", 400m),
            new(BooksCardId, "Marketing", 300m),
            new(FamilyCardId, "Gifts", 150m),
            new(FamilyCardId, "Kids' clubs", 200m),
            new(FamilyCardId, "Meals out", 150m),
            new(FamilyCardId, "Bookings", 250m),
        ],
    };

    /// <summary>
    /// Two shops named with the spellings their card statements use, so this week's PRET*A*MANGER LDN takes Pret's
    /// usual category and the Waterstones spends written WATERSTONES.COM count as Waterstones.
    /// </summary>
    public static ShopSettings ShopSetup { get; } = new()
    {
        Shops =
        [
            new("Pret A Manger") { Spellings = ["PRET A MANGER", "PRET*A*MANGER"] },
            new("Waterstones") { Spellings = ["WATERSTONES", "WATERSTONES.COM", "waterstones.com"] },
        ],
    };

    /// <summary>
    /// What the bank statement import learnt before: three statement texts renamed at import, so their spends show
    /// ClickUp, Zoom and Uber with the bank's own text (kept as <see cref="MoneyEntry.Original"/>) beside them.
    /// </summary>
    public static BankSettings BankSetup { get; } = new()
    {
        Rules =
        [
            new(BankMatching.Key(ClickUpText), "Software and subscriptions", "ClickUp"),
            new(BankMatching.Key(ZoomText), "Software and subscriptions", "Zoom"),
            new(BankMatching.Key(UberText), "Travel", "Uber"),
        ],
    };

    /// <summary>The card statements' own text for the spends the bank rules rename.</summary>
    public const string ClickUpText = "CLICKUP* UNLIMITED SAN DIEGO", ZoomText = "ZOOM.US 888-799-9666 SAN JOSE", UberText = "UBER *TRIP HELP.UBER.COM";

    public static DemoSet Build(DateOnly today)
    {
        var now = new DateTimeOffset(today.ToDateTime(new TimeOnly(8, 30)), TimeSpan.Zero);
        return new DemoSet
        {
            Clients = Clients(),
            Contacts = Contacts(today),
            Documents = Documents(today, now),
            Received = Received(today),
            Spends = Spends(today),
            Bills = Bills(today),
            Trips = TripsFor(today),
            Family = FamilyFor(today),
            Events = Events(today),
            Mail = Mail(now),
            Sent = SentMail(now),
            Projects = Projects(today),
            Headings = Headings(),
            Tasks = Tasks(today),
            Todos = Todos(today, now),
            Renewals = RenewalsFor(today),
            Profiles = ProfilesFor(today),
            KitLists = KitListsFor(today),
            Retainers = RetainersFor(today, now),
            Recurring = RecurringFor(today, now),
            Notebooks = NotebooksFor(now),
            Notes = NotesFor(now),
            Files = FilesFor(),
        };
    }

    // The companies' own customers, who quotes and invoices go to: Sam's sales clients and the partner firm he
    // delivers work through, and the festivals, schools and publisher Alex invoices for talks and visits.
    private static List<Client> Clients() =>
    [
        new() { Id = "demo-brightwater", Name = "Brightwater Logistics Ltd", ContactPerson = "Daniel Okafor", Email = "daniel@brightwaterlogistics.example", Phone = "0161 496 0101",
            Address = "Unit 4, Quayside Park, Salford M50 3XZ", Notes = "Customer of " + Sales + ". Sales coaching programme for a team of 14, on a monthly retainer. Quarterly visit to the Salford office." },
        new() { Id = "demo-greenway", Name = "Greenway Software Ltd", ContactPerson = "Leah Patel", Email = "leah@greenwaysoftware.example", Phone = "0113 496 0102",
            Notes = "Customer of " + Sales + ". Rebuilding their CRM pipeline and sales stages; phase 1 done, phase 2 quoted." },
        new() { Id = "demo-harbour", Name = "Harbour Lane Coffee Roasters", ContactPerson = "Megan Doyle", Email = "megan@harbourlanecoffee.example", Phone = "01423 496 0103",
            Notes = "Customer of " + Sales + ". Wholesale team of 3. Quote for a sales playbook and two coaching days is with them." },
        new() { Id = "demo-kestrel", Name = "Kestrel Print Group", ContactPerson = "Ruth Abbott", Email = "ruth@kestrelprint.example", Phone = "0161 496 0104",
            Address = "Westinghouse Road, Trafford Park, Manchester M17 1PG", Notes = "Customer of " + Sales + ". Sales process audit and CRM set-up. Slow payers: chase on day 31." },
        new() { Id = "demo-thistle", Name = "Thistle Analytics Ltd", ContactPerson = "Fraser McLeod", Email = "fraser@thistleanalytics.example", Phone = "0131 496 0105",
            Notes = "Customer of " + Sales + ". Edinburgh. Sales kick-off workshop for the new year." },
        new() { Id = "demo-pipeline", Name = "Pipeline Partners LLP", ContactPerson = "Marcus Hale", Email = "marcus@pipelinepartners.example", Phone = "020 7946 0106",
            Notes = "The partner consultancy Sam delivers work through as an associate. Invoiced monthly for associate days." },
        new() { Id = "demo-northdale", Name = "Northdale Book Festival", ContactPerson = "Graham Hollis", Email = "graham@northdalebookfest.example", Phone = "0191 496 0107",
            Notes = "Customer of " + Books + ". Durham. Alex's talk and signing; next year's headline event quoted." },
        new() { Id = "demo-kingsmead", Name = "Kingsmead Academy", ContactPerson = "Joanna Price", Email = "jprice@kingsmeadacademy.example", Phone = "01423 496 0108",
            Notes = "Customer of " + Books + ". School visits: two workshops and an assembly." },
        new() { Id = "demo-riverside", Name = "Riverside Library Service", ContactPerson = "Amira Khan", Email = "events@riversidelibraries.example", Phone = "01904 496 0109",
            Notes = "Customer of " + Books + ". Author talk in October; invoice overdue." },
    ];

    // The people around Sam and Alex, with what their assistant keeps in the little black book: how they take their
    // coffee, allergies, their own assistants, birthdays (Priya's in nine days, Grandma Jean's in nine), people
    // abroad with their time zones, and who to keep in touch with (Grace, every three months, not mailed or met yet,
    // so she shows under Haven't been in touch).
    private static List<Person> Contacts(DateOnly today)
    {
        Birthday In(int days, int? year = null)
        {
            var on = today.AddDays(days);
            return new Birthday(on.Day, on.Month, year);
        }
        return
        [
            Contact("demo-p-sam", Sam, Sales, "Director", SamEmail, "07700 900101") with
            {
                Preferences = ["Takes coffee black, no sugar", "No calls before 9:30 or after 17:30", "No meetings on Friday afternoons: school run",
                    "Trains over driving; standard class unless it's over two hours"],
                Notes = "Busiest in the last two weeks of each quarter, when every client wants a pipeline review.",
                Birthday = In(40, 1981),
            },
            Contact("demo-p-alex", Alex, Books, "Director and author", AlexEmail, "07700 900102") with
            {
                Preferences = ["Tea, milk, no sugar", "Writes in the mornings: nothing before 11 unless it's a school or radio slot",
                    "Drives an electric car: book hotels with charging"],
                Notes = "Launch week for The Salt Road is the busiest week of her year. Keep Fridays clear for writing.",
                Birthday = In(75, 1982),
            },
            Contact("demo-p-priya", "Priya Shah", Sales, "Associate consultant", "priya@mercersales.example", "07700 900103") with
            {
                Preferences = ["Vegetarian", "Works Monday to Thursday"],
                Birthday = In(9, 1990),
                KeepInTouchMonths = 1,
            },
            Contact("demo-p-daniel", "Daniel Okafor", "Brightwater Logistics Ltd", "Sales Director", "daniel@brightwaterlogistics.example", "0161 496 0101") with
            {
                ClientId = "demo-brightwater",
                Preferences = ["Allergic to nuts", "Likes the session notes as a one-page PDF, not slides"],
                Assistant = new PersonAssistant("Chloe Hart", "chloe@brightwaterlogistics.example", "0161 496 0111"),
                KeepInTouchMonths = 1,
            },
            Contact("demo-p-leah", "Leah Patel", "Greenway Software Ltd", "Chief Operating Officer", "leah@greenwaysoftware.example", "0113 496 0102") with
            {
                ClientId = "demo-greenway",
                Preferences = ["Wants agendas the day before"],
            },
            Contact("demo-p-megan", "Megan Doyle", "Harbour Lane Coffee Roasters", "Managing Director", "megan@harbourlanecoffee.example", "01423 496 0103") with { ClientId = "demo-harbour" },
            Contact("demo-p-ruth", "Ruth Abbott", "Kestrel Print Group", "Commercial Director", "ruth@kestrelprint.example", "0161 496 0104") with
            {
                ClientId = "demo-kestrel",
                Preferences = ["Steak at Hawksmoor when Sam visits", "Prefers a call to a long mail"],
            },
            Contact("demo-p-fraser", "Fraser McLeod", "Thistle Analytics Ltd", "Head of Sales", "fraser@thistleanalytics.example", "0131 496 0105") with { ClientId = "demo-thistle" },
            Contact("demo-p-marcus", "Marcus Hale", "Pipeline Partners LLP", "Managing Partner", "marcus@pipelinepartners.example", "020 7946 0106") with
            {
                ClientId = "demo-pipeline",
                Notes = "Sam is an associate here: day rate agreed each quarter. Timesheets by the 25th.",
            },
            Contact("demo-p-owen", "Owen Fenwick", "Fenwick Dental Group", "Operations Director", "owen@fenwickdental.example", "0113 496 0112") with { Notes = "New lead from the Northern Sales Summit. Eight practices." },
            Contact("demo-p-grace", "Grace Whitfield", "Whitfield Consulting", "Sam's business mentor", "grace@whitfieldconsulting.example", "07700 900107") with
            {
                Preferences = ["Lunch at Fallow, never before 1pm"],
                KeepInTouchMonths = 3,
            },
            Contact("demo-p-hannah", "Hannah Lowe", "Lowe and Partners", "Accountant, " + Sales, "hannah@loweandpartners.example", "0113 496 0113") with
            {
                Assistant = new PersonAssistant("Ben Carter", "ben@loweandpartners.example", "0113 496 0115"),
                Preferences = ["Closes the month on the 5th working day", "Receipts as PDFs, one per spend"],
                KeepInTouchMonths = 3,
            },
            Contact("demo-p-ravi", "Ravi Desai", "Desai and Co", "Accountant, " + Books, "ravi@desaiandco.example", "01423 496 0114"),
            Contact("demo-p-tom", "Tom Reid", "Reid and Barker Associates", "Alex's literary agent", "tom@reidbarker.example", "020 7946 0116") with
            {
                Notes = "Best reached before 10am: a call gets a quicker answer than a long mail. Handles the audio and translation rights.",
            },
            Contact("demo-p-helen", "Helen Ward", "Larkspur Press", "Alex's editor", "helen@larkspurpress.example", "020 7946 0117") with
            {
                Preferences = ["Proofs back on paper, not tracked changes"],
            },
            Contact("demo-p-jordan", "Jordan Blake", "Hudson Lane Books", "Editor, US edition, New York", "jordan@hudsonlanebooks.example", "+1 212 555 0147") with { TimeZone = "America/New_York" },
            Contact("demo-p-mia", "Mia Chen", "Harbour Light Retail", "Head of Sales, Sydney", "mia@harbourlightretail.example", "+61 2 5550 1234") with { TimeZone = "Australia/Sydney" },
            Contact("demo-p-graham", "Graham Hollis", "Northdale Book Festival", "Programme Director", "graham@northdalebookfest.example", "0191 496 0107") with { ClientId = "demo-northdale" },
            Contact("demo-p-joanna", "Joanna Price", "Kingsmead Academy", "Librarian", "jprice@kingsmeadacademy.example", "01423 496 0108") with { ClientId = "demo-kingsmead" },
            Contact("demo-p-lucy", "Lucy Grant", "Selling Without the Sleaze", "Podcast host", "lucy@sellingpodcast.example", "07700 900118"),
            Contact("demo-p-school", "St Anne's Primary, office", "St Anne's Primary", "School office (Noah and Isla)", "office@stannes.example", "01423 496 0120") with { Groups = ["Family"] },
            Contact("demo-p-fairfax", "Fairfax Academy, office", "Fairfax Academy", "School office (Ella)", "office@fairfaxacademy.example", "01423 496 0121") with { Groups = ["Family"] },
            Contact("demo-p-nursery", "Little Acorns Nursery", "Little Acorns Nursery", "Nursery (Theo)", "hello@littleacorns.example", "01423 496 0122") with { Groups = ["Family"] },
            Contact("demo-p-swim", "Harrogate Swim School", "Harrogate Swim School", "Ella's swimming", "bookings@harrogateswim.example", "01423 496 0123") with { Groups = ["Family"] },
            Contact("demo-p-jean", "Jean Mercer", "", "Sam's mum (Grandma Jean)", "jean.mercer@familymail.example", "07700 900124") with
            {
                Groups = ["Family"],
                Birthday = In(9, 1953),
                Preferences = ["Collects Noah and Isla on Wednesdays", "Loves garden centre vouchers"],
            },
        ];
    }

    private static Person Contact(string id, string name, string company, string role, string email, string phone) =>
        new() { Id = id, Name = name, Company = company, Role = role, Emails = [new ContactWay("Work", email)], Phones = [new ContactWay("Mobile", phone)] };
}
