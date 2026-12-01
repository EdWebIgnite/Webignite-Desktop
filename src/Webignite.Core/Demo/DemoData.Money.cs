using Webignite.Core.Documents;
using Webignite.Core.Finance;
using Webignite.Core.Retainers;
using Webignite.Core.Xero;

namespace Webignite.Core.Demo;

// The money side: both companies' quotes and invoices in each Xero state, money in this month and the months
// before, card spends with receipts kept, missing and on the wrong company's card, bills, retainers and what goes
// out every month.
public static partial class DemoData
{
    private static List<StoredDocument> Documents(DateOnly today, DateTimeOffset now)
    {
        StoredDocument Paper(string id, DocumentKind kind, string customer, DateOnly date, int dueIn, string company, params (string What, decimal Qty, decimal Price)[] lines)
        {
            var billedBy = Companies.Companies.First(c => c.Name == company);
            var document = DocumentDefaults.Complete(new Document
            {
                Kind = kind,
                Origin = DocumentOrigin.New,
                Customer = new Customer { Name = customer },
                Date = date,
                DueOrExpiryDate = date.AddDays(dueIn),
                Currency = Currency,
                Lines = [.. lines.Select(l => new Line { Description = l.What, Quantity = l.Qty, UnitPrice = l.Price })],
            }, new DocumentSettings(), today, billedBy);
            return new StoredDocument { Id = id, Document = document };
        }

        StoredDocument InXero(StoredDocument paper, string number, string status, decimal due, decimal paid, int sentDaysAgo, string to, int? paidDaysAgo = null) => paper with
        {
            Status = DocumentStatus.InXero,
            Settled = paidDaysAgo is { } p ? new SettledState { On = now.AddDays(-p), As = Settlement.Paid } : null,
            Delivery = new Delivery { Approved = paper.Document.Kind == DocumentKind.Invoice ? now.AddDays(-sentDaysAgo) : null, Emailed = now.AddDays(-sentDaysAgo), EmailedTo = to },
            Xero = paper.Xero with
            {
                Number = number, Id = "demo-x-" + number.ToLowerInvariant(), Status = status, AmountDue = due, AmountPaid = paid,
                PaidOn = paidDaysAgo is { } d ? today.AddDays(-d) : null, Checked = now, State = XeroWriteState.Verified,
            },
        };

        // Mercer Sales Systems: the Brightwater retainer paid and the next one sent, Kestrel's audit overdue, a quote
        // with Harbour Lane, Greenway's phase 1 with a credit note, a draft quote for Edinburgh and the month's
        // associate days for Pipeline Partners, drafted by Claude and waiting to be approved.
        var brightwaterPaid = Paper("demo-d-bw-oct", DocumentKind.Invoice, "Brightwater Logistics Ltd", today.AddDays(-32), 14, Sales, ("Sales coaching programme, monthly retainer", 1, 2400m));
        var brightwaterOpen = Paper("demo-d-bw-nov", DocumentKind.Invoice, "Brightwater Logistics Ltd", today.AddDays(-2), 14, Sales, ("Sales coaching programme, monthly retainer", 1, 2400m));
        var kestrel = Paper("demo-d-kestrel", DocumentKind.Invoice, "Kestrel Print Group", today.AddDays(-42), 30, Sales,
            ("Sales process audit (3 days)", 3, 950m), ("CRM set-up and pipeline stages", 1, 1000m));
        var harbour = Paper("demo-d-harbour", DocumentKind.Quote, "Harbour Lane Coffee Roasters", today.AddDays(-6), 30, Sales,
            ("Sales playbook for the wholesale team", 1, 2900m), ("Coaching days, on site", 2, 1000m), ("Follow-up calls (monthly, three months)", 3, 433.33m));
        var greenway = Paper("demo-d-greenway", DocumentKind.Invoice, "Greenway Software Ltd", today.AddDays(-25), 30, Sales,
            ("CRM pipeline rebuild, phase 1", 1, 3200m), ("Half-day team workshop", 1, 450m));
        var greenwayQuote = Paper("demo-d-greenway-q", DocumentKind.Quote, "Greenway Software Ltd", today.AddDays(-12), 30, Sales,
            ("CRM pipeline rebuild, phase 2: reporting and forecasting", 1, 4600m));
        var thistle = Paper("demo-d-thistle", DocumentKind.Quote, "Thistle Analytics Ltd", today, 30, Sales,
            ("Sales kick-off workshop, Edinburgh (full day)", 1, 1800m), ("Preparation and team interviews", 1, 600m), ("Travel and accommodation", 1, 340m));
        var pipeline = Paper("demo-d-pipeline", DocumentKind.Invoice, "Pipeline Partners LLP", today.AddDays(-1), 30, Sales, ("Associate days, " + today.ToString("MMMM", System.Globalization.CultureInfo.InvariantCulture), 4, 650m));

        // Alex Mercer Books: October's festival talk paid, a school visit sent, Riverside's talk overdue, next year's
        // headline event quoted and a launch-night appearance drafted by ChatGPT for approval.
        var northdalePaid = Paper("demo-d-northdale", DocumentKind.Invoice, "Northdale Book Festival", today.AddDays(-30), 14, Books, ("Festival talk and signing, autumn weekend", 1, 450m));
        var kingsmead = Paper("demo-d-kingsmead", DocumentKind.Invoice, "Kingsmead Academy", today.AddDays(-5), 30, Books,
            ("School visit: two writing workshops", 2, 225m), ("Assembly talk", 1, 150m));
        var riverside = Paper("demo-d-riverside", DocumentKind.Invoice, "Riverside Library Service", today.AddDays(-48), 30, Books, ("Author talk and Q&A, Riverside Library", 1, 250m));
        var northdaleQuote = Paper("demo-d-northdale-q", DocumentKind.Quote, "Northdale Book Festival", today.AddDays(-3), 45, Books,
            ("Headline event, spring festival", 1, 650m), ("Writing workshop (two hours)", 1, 200m));
        var showcase = Paper("demo-d-showcase", DocumentKind.Invoice, "Northdale Book Festival", today, 30, Books, ("Christmas showcase reading", 1, 180m));

        return
        [
            InXero(brightwaterPaid, "MSS-0141", "PAID", 0, 2400m, 32, "Daniel Okafor", paidDaysAgo: 5),
            InXero(brightwaterOpen, "MSS-0144", "AUTHORISED", 2400m, 0, 2, "Chloe Hart"),
            InXero(kestrel, "MSS-0136", "AUTHORISED", 3850m, 0, 42, "Ruth Abbott"),
            InXero(harbour, "MSQ-0058", "SENT", 0, 0, 6, "Megan Doyle"),
            InXero(greenway, "MSS-0138", "AUTHORISED", 3200m, 0, 25, "Leah Patel") with
            {
                CreditNotes = [new CreditNoteLink { Id = "demo-cn-1", Number = "CN-0007", Amount = 450m, Reason = "Half-day workshop cancelled by Greenway", Drafted = now.AddDays(-10) }],
            },
            InXero(greenwayQuote, "MSQ-0057", "SENT", 0, 0, 12, "Leah Patel"),
            thistle,
            pipeline with { Status = DocumentStatus.AwaitingApproval, Source = DocumentSource.Claude },
            InXero(northdalePaid, "AMB-0031", "PAID", 0, 450m, 30, "Graham Hollis", paidDaysAgo: 9),
            InXero(kingsmead, "AMB-0034", "AUTHORISED", 600m, 0, 5, "Joanna Price"),
            InXero(riverside, "AMB-0029", "AUTHORISED", 250m, 0, 48, "Amira Khan"),
            InXero(northdaleQuote, "AMQ-0012", "SENT", 0, 0, 3, "Graham Hollis"),
            showcase with { Status = DocumentStatus.AwaitingApproval, Source = DocumentSource.ChatGpt },
        ];
    }

    // Money in: the two paid invoices, Alex's royalties and Public Lending Right, Pipeline Partners' October days, and
    // the months before, so Reports has a few months to show.
    private static List<MoneyEntry> Received(DateOnly today)
    {
        var list = new List<MoneyEntry>
        {
            new() { Id = "demo-m-in-1", Kind = EntryKind.Received, Date = today.AddDays(-5), Amount = 2400m, Party = "Brightwater Logistics Ltd", Note = "MSS-0141", DocumentId = "demo-d-bw-oct", CompanyId = SalesId },
            new() { Id = "demo-m-in-2", Kind = EntryKind.Received, Date = today.AddDays(-9), Amount = 450m, Party = "Northdale Book Festival", Note = "AMB-0031", DocumentId = "demo-d-northdale", CompanyId = BooksId },
            new() { Id = "demo-m-in-3", Kind = EntryKind.Received, Date = today.AddDays(-12), Amount = 1862.40m, Party = "Larkspur Press", Note = "Royalties to 30 September", CompanyId = BooksId },
            new() { Id = "demo-m-in-4", Kind = EntryKind.Received, Date = today.AddDays(-15), Amount = 1950m, Party = "Pipeline Partners LLP", Note = "Associate days, October (3 days)", CompanyId = SalesId },
            new() { Id = "demo-m-in-5", Kind = EntryKind.Received, Date = today.AddDays(-20), Amount = 312.18m, Party = "Public Lending Right", Note = "PLR payment", CompanyId = BooksId },
        };
        // Five months before this one: the Brightwater retainer, associate days and talks.
        for (var back = 1; back <= 5; back++)
        {
            var month = Dates.MonthStart(today).AddMonths(-back);
            list.Add(new() { Id = $"demo-m-in-bw-{back}", Kind = EntryKind.Received, Date = month.AddDays(9), Amount = 2400m, Party = "Brightwater Logistics Ltd", Note = "Coaching retainer", CompanyId = SalesId });
            list.Add(new() { Id = $"demo-m-in-pp-{back}", Kind = EntryKind.Received, Date = month.AddDays(14), Amount = 650m * (2 + back % 3), Party = "Pipeline Partners LLP", Note = "Associate days", CompanyId = SalesId });
            list.Add(new() { Id = $"demo-m-in-ev-{back}", Kind = EntryKind.Received, Date = month.AddDays(20), Amount = 150m + 50m * back, Party = back % 2 == 0 ? "Kingsmead Academy" : "Harrogate Library", Note = "Author visit", CompanyId = BooksId });
        }
        return list;
    }

    /// <summary>
    /// The month the demo's month-end covers: in the first week of a month the month just ended, as a real run would,
    /// else this month so far, so the card has the demo's spends to show (on 30 November 2026, November).
    /// </summary>
    public static DateOnly MonthEndMonth(DateOnly today) => today.Day <= 7 ? Dates.MonthStart(today).AddMonths(-1) : Dates.MonthStart(today);

    // A bill from each company's supplier in the month-end's month, each with its PDF kept (a short text file in the
    // demo), and an older one each, paid.
    private static List<SupplierBill> Bills(DateOnly today)
    {
        var month = MonthEndMonth(today);
        DateOnly Day(int day) => month.AddDays(day - 1) is var d && d <= today ? d : today;
        var before = month.AddMonths(-1);
        return
        [
            new() { Id = "demo-bill-fieldhouse", Supplier = "Fieldhouse Conference Centre", Number = "FCC-1182", Date = Day(10), Due = Day(10).AddDays(30), Total = 320m, Category = "Marketing",
                Description = "Workshop room hire for Brightwater's team day", CompanyId = SalesId },
            new() { Id = "demo-bill-inkwell", Supplier = "Inkwell Editorial Services", Number = "INK-0418", Date = Day(12), Due = Day(12).AddDays(14), Total = 680m, Category = "Contractors",
                Description = "Copy-edit of The Salt Road paperback extras", CompanyId = BooksId },
            new() { Id = "demo-bill-lowe", Supplier = "Lowe and Partners", Number = "LP-2291", Date = before.AddDays(4), Due = before.AddDays(18), Total = 180m, Category = "Other",
                Description = "Bookkeeping review, quarter", CompanyId = SalesId, Paid = before.AddDays(16) },
            new() { Id = "demo-bill-desai", Supplier = "Desai and Co", Number = "DC-0733", Date = before.AddDays(6), Due = before.AddDays(20), Total = 150m, Category = "Other",
                Description = "Royalty statements check", CompanyId = BooksId, Paid = before.AddDays(19) },
        ];
    }

    /// <summary>How many days ago the demo's Friday reconcile ran: today on a Friday, else the last Friday.</summary>
    public static int ReconcileDaysAgo(DateOnly today) => ((int)today.DayOfWeek - (int)DayOfWeek.Friday + 7) % 7;

    // Six weeks of card spends on the three cards. Most have their receipt; a few don't yet; Waterstones copies of
    // Alex's book went on Sam's card yesterday, though Waterstones has always been Alex Mercer Books'.
    private static List<DemoSpend> Spends(DateOnly today)
    {
        var list = new List<DemoSpend>();
        void Spend(int daysAgo, decimal amount, string party, string category, string card, bool receipt, string? note = null, string? original = null) =>
            list.Add(new DemoSpend(new MoneyEntry
            {
                Id = $"demo-m-{list.Count + 1:00}",
                Kind = EntryKind.Expense,
                Date = today.AddDays(-daysAgo),
                Amount = amount,
                Party = party,
                Original = MoneyEntry.OriginalFor(original, party),
                Category = category,
                Note = note is null ? card : card + ". " + note,
                CompanyId = card switch { SalesCard => SalesId, BooksCard => BooksId, _ => null },
                CardId = card switch { SalesCard => SalesCardId, BooksCard => BooksCardId, _ => FamilyCardId },
            }, card, receipt));

        // Sam's card.
        Spend(1, 112.60m, "LNER", "Travel", SalesCard, false, "Sam's return to Edinburgh for the Thistle workshop");
        Spend(1, 86.40m, "Waterstones", "Marketing", SalesCard, false, "20 copies of The Salt Road for the launch");
        // ClickUp, Uber and Zoom came in from the card statements and were renamed by bank rules; their bank text is kept.
        Spend(2, 19.00m, "ClickUp", "Software and subscriptions", SalesCard, true, original: ClickUpText);
        Spend(3, 64.50m, "Dishoom", "Marketing", SalesCard, false, "Client lunch with Daniel Okafor");
        Spend(6, 15.99m, "Zoom", "Software and subscriptions", SalesCard, true, original: ZoomText);
        Spend(6, 12.49m, "Boots", Cards.Personal, SalesCard, false, "Sam's own: on the personal spending sheet");
        Spend(11, 82.00m, "HubSpot", "Software and subscriptions", SalesCard, true, "CRM Starter");
        Spend(12, 47.99m, "LinkedIn", "Software and subscriptions", SalesCard, true, "Sales Navigator");
        Spend(16, 9.60m, "Costa", "Office", SalesCard, true);
        Spend(20, 38.00m, "Hawksmoor", "Marketing", SalesCard, true, "Dinner deposit for the Kestrel visit");
        Spend(24, 199.00m, "Apple", "Equipment", SalesCard, true, "Keyboard and mouse");
        Spend(29, 154.20m, "TransPennine Express", "Travel", SalesCard, true, "Leeds to Manchester, open return");

        // Alex's card.
        Spend(4, 23.40m, "Uber", "Travel", BooksCard, true, original: UberText);
        Spend(8, 236.00m, "Premier Inn", "Travel", BooksCard, false, "Two nights in London for Larkspur's sales conference");
        Spend(9, 48.00m, "Instavolt", "Travel", BooksCard, true, "Charge at Wetherby services");
        Spend(19, 18.40m, "Royal Mail", "Marketing", BooksCard, true, "Signed copies to the festival");
        Spend(21, 55.20m, "Shell Recharge", "Travel", BooksCard, false, "Charge on the way back from Durham");
        Spend(27, 11.99m, "Google Workspace", "Software and subscriptions", BooksCard, true);
        // Earlier books bought for events, which is why yesterday's Waterstones on Sam's card looks wrong.
        Spend(33, 112.40m, "Waterstones", "Marketing", BooksCard, true, "Books for the Kingsmead visit");
        Spend(41, 64.75m, "WATERSTONES.COM", "Marketing", BooksCard, true, "Copies for the library talk");

        // The family card: gifts, kids' clubs, meals out and bookings.
        Spend(2, 42.00m, "John Lewis", "Gifts", FamilyCard, true, "Present for Grandma Jean");
        Spend(5, 64.00m, "Harrogate Swim School", "Kids' clubs", FamilyCard, true, "Ella's swimming, December block");
        Spend(7, 48.60m, "Pizza Express", "Meals out", FamilyCard, false, "Family tea after the nativity rehearsal");
        Spend(10, 38.40m, "Everyman Cinema", "Bookings", FamilyCard, true, "Tickets for Saturday");
        Spend(13, 45.00m, "Rainbow Ballet", "Kids' clubs", FamilyCard, true, "Isla's ballet, show costume");
        Spend(18, 34.99m, "Smyths Toys", "Gifts", FamilyCard, true, "Party present for Noah's friend");
        Spend(22, 120.00m, "Eden Project", "Bookings", FamilyCard, true, "Tickets for the Cornwall week");

        // The week the demo's Friday reconcile covers (to the last Friday, or today on a Friday): receipts missing,
        // Ryman on Sam's card though it is always Alex's, Pret brought in as Other (its past spends say Office, so the
        // reconcile sets it, its bank text matched by one of Pret's spellings), Hobbycraft with nothing to go on, and
        // Alex's office budget nearly used.
        var friday = today.AddDays(-ReconcileDaysAgo(today));
        int Before(int days) => today.DayNumber - friday.AddDays(-days).DayNumber;
        Spend(Before(0), 92.40m, "Viking", "Office", BooksCard, false, "Printer paper and toner for the proofs");
        Spend(Before(1), 38.75m, "Ryman", "Marketing", SalesCard, true, "Binding the launch proofs");
        Spend(Before(2), 12.60m, "PRET*A*MANGER LDN", "Other", SalesCard, true);
        Spend(Before(3), 27.30m, "Hobbycraft", "Other", BooksCard, false, "Bunting for the launch table");
        Spend(Before(3), 64.20m, "Trainline", "Travel", SalesCard, false, "Sam to Manchester for the Kestrel review");
        Spend(Before(9), 8.45m, "Pret A Manger", "Office", SalesCard, true);
        Spend(Before(16), 9.10m, "PRET A MANGER 0231 LEEDS", "Office", SalesCard, true);
        Spend(Before(35), 46.00m, "Ryman", "Marketing", BooksCard, true, "Flyers for the festival");
        Spend(Before(38), 71.25m, "Ryman", "Marketing", BooksCard, true, "Posters for the school visit");
        return list;
    }

    // The Brightwater coaching retainer and Pipeline Partners' monthly associate days, both drafting from next month.
    private static List<Retainer> RetainersFor(DateOnly today, DateTimeOffset now)
    {
        var next = Dates.MonthStart(today).AddMonths(1);
        return
        [
            new() { Id = "demo-ret-brightwater", ClientName = "Brightwater Logistics Ltd", Title = "Sales coaching programme, " + RetainerSchedule.MonthPlaceholder,
                Lines = [new Line { Description = "Sales coaching programme, monthly retainer", Quantity = 1, UnitPrice = 2400m }], DayOfMonth = 28, Starts = next, Created = now },
            new() { Id = "demo-ret-harbour", ClientName = "Harbour Lane Coffee Roasters", Title = "Follow-up coaching calls, " + RetainerSchedule.MonthPlaceholder,
                Lines = [new Line { Description = "Monthly follow-up coaching call", Quantity = 1, UnitPrice = 433.33m }], DayOfMonth = 1, Starts = next, Ends = next.AddMonths(2), Paused = true, Created = now },
        ];
    }

    // What goes out every month, added from next month on.
    private static List<RecurringExpense> RecurringFor(DateOnly today, DateTimeOffset now)
    {
        var next = Dates.MonthStart(today).AddMonths(1);
        return
        [
            new() { Id = "demo-rec-hubspot", Name = "HubSpot", Category = "Software and subscriptions", Amount = 82m, DayOfMonth = 11, Starts = next, Created = now },
            new() { Id = "demo-rec-linkedin", Name = "LinkedIn Sales Navigator", Category = "Software and subscriptions", Amount = 47.99m, DayOfMonth = 12, Starts = next, Created = now },
            new() { Id = "demo-rec-workspace", Name = "Google Workspace", Category = "Software and subscriptions", Amount = 11.99m, DayOfMonth = 27, Starts = next, Created = now },
            new() { Id = "demo-rec-clickup", Name = "ClickUp", Category = "Software and subscriptions", Amount = 19m, DayOfMonth = 28, Starts = next, Created = now },
        ];
    }
}
