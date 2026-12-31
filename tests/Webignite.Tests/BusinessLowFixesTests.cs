using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using Webignite.Core.Books;
using Webignite.Core.Clients;
using Webignite.Core.Documents;
using Webignite.Core.Finance;
using Webignite.Core.Renewals;
using Webignite.Core.Studio;
using Webignite.Core.Web;
using Webignite.Data;
using Webignite.Services;

namespace Webignite.Tests;

/// <summary>The rules behind the Low findings for Business in the bug review (docs/bug-review.md); each test names its finding.</summary>
public sealed class BusinessLowFixesTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 11, 20, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = new(2026, 11, 20);
    private readonly string folder = Directory.CreateTempSubdirectory("webignite-business-low").FullName;

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(folder, recursive: true);
    }

    private LocalStore Store() => new(Path.Combine(folder, "test.db"), new Vault(RandomNumberGenerator.GetBytes(32)));

    private static StoredDocument Issued(string number, decimal total = 450m, string? company = null) =>
        OwnInvoicing.Issue(Samples.Stored(Samples.Completed(Samples.NewInvoice(Samples.Priced("Work", 1, total))) with { Number = number, CompanyId = company }), [], Now)!;

    [Fact] // B28
    public void A_longer_number_in_the_bank_line_doesnt_name_the_shorter_one()
    {
        BankLine Line(string words) => new(Today, 100m, words, words);
        string? Paid(string words) => BankMatching.Suggest(Line(words), [Samples.InXero("12"), Samples.InXero("123")], [], [], []) is { Kind: BankMatchKind.Invoice } m ? m.Id : null;
        Assert.Equal("123", Paid("PAYMENT INV123 KAROO"));
        Assert.Equal("12", Paid("PAYMENT INV 12 3 NOV"));
        Assert.Equal("12", Paid("INV-12"));
        Assert.Null(Paid("PAYMENT INV1234"));
    }

    [Fact] // B29
    public void What_was_in_the_bank_at_the_start_is_in_the_balance_sheet_and_is_no_income()
    {
        var spend = new MoneyEntry { Id = "e", Kind = EntryKind.Expense, Date = Today, Amount = 100m, Category = "Office" };
        var chart = ChartOfAccounts.Default;
        foreach (var start in new[] { 5000m, -750m })
        {
            var entries = BookExport.For(null, [], [spend], [], chart, start);
            Assert.Empty(BookExport.Problems(entries, chart, Today));
            var sheet = BookReports.Balances(chart, entries, Today);
            Assert.True(sheet.Balances);
            Assert.Equal(start - 100m, sheet.Assets.Single(a => a.Account.Role == AccountRole.Bank).Amount);
            Assert.Equal(-100m, sheet.ProfitThisYear);
            Assert.Equal(Today.AddDays(-1), entries[0].Date);
        }
        Assert.Single(BookExport.For(null, [], [spend], [], chart));
    }

    [Fact] // B30
    public void A_refund_comes_off_the_cards_spending_and_a_payment_onto_the_card_stays_out()
    {
        var card = new Card("c", "Business card") { CompanyId = "co" };
        BankLine Line(int day, decimal amount, string words) => new(new DateOnly(2026, 11, day), amount, words, $"{day}{amount}{words}");
        BankLine[] lines =
        [
            Line(2, -300m, "TAKEALOT 881"), Line(9, 120m, "TAKEALOT 902"), Line(10, 80m, "REFUND MAKRO"), Line(12, 5000m, "PAYMENT RECEIVED THANK YOU"), Line(13, 900m, "FNB TRANSFER"),
        ];
        var rules = BankMatching.Learn([], lines[0], "Equipment", "Takealot");
        var made = Cards.FromStatement(lines, card, rules, [], Now);

        Assert.Equal([-300m, 120m, 80m], made.Select(e => -e.Amount));
        Assert.All(made, e => Assert.Equal((EntryKind.Expense, "c", "co"), (e.Kind, e.CardId, e.CompanyId)));
        Assert.Equal(("Takealot", "Equipment"), (made[1].Party, made[1].Category));
        var settings = new CardSettings { Cards = [card], Budgets = [new Budget("c", "Equipment", 500m)] };
        Assert.Equal(180m, Cards.Budgets(settings, made, Today, new()).Single().Spent);
        Assert.Equal("Takealot", Cards.ReceiptsDue(settings, made, Now).Single().Entry.Party);
        Assert.Equal(1, made.Count(Receipts.IsMissing));

        // The same refund already here isn't brought in twice, and the books take it the other way round.
        Assert.Empty(Cards.FromStatement(lines, card, rules, made, Now));
        var entry = Journals.FromMoneyEntry(made[1], ChartOfAccounts.Default);
        Assert.Null(Journals.Problem(entry, ChartOfAccounts.Default));
        Assert.Equal(("1000", 120m), (entry.Lines[0].Account, entry.Lines[0].Debit));
    }

    [Fact] // B11
    public void The_same_number_from_two_companies_is_no_clash()
    {
        Assert.Empty(OwnInvoicing.Clashes([Issued("INV-0001", company: "a"), Issued("INV-0001", company: "b")]));
        Assert.Equal(["INV-0001"], OwnInvoicing.Clashes([Issued("INV-0001", company: "a"), Issued("INV-0001", company: "a")]));
        Assert.Equal(["INV-0001"], OwnInvoicing.Clashes([Issued("INV-0001", company: "a"), Issued("INV-0001")]));
    }

    [Theory] // B13
    [InlineData("(1 250.50)", -1250.50)]
    [InlineData("1250.50-", -1250.50)]
    [InlineData("R 1250.50 DR", -1250.50)]
    [InlineData("1250.50 CR", 1250.50)]
    public void Money_out_is_read_however_the_bank_writes_it(string amount, double expected) =>
        Assert.Equal((decimal)expected, BankStatements.ReadCsv($"Date,Description,Amount\n2026-11-03,Rent,{amount}\n").Lines.Single().Amount);

    [Theory] // B13
    [InlineData("3.11.2026")]
    [InlineData("03-Nov-2026")]
    [InlineData("3 Nov 26")]
    [InlineData("2026-11-03T00:00:00")]
    [InlineData("03/11/2026 14:05")]
    public void Dates_are_read_however_the_bank_writes_them(string date) =>
        Assert.Equal(new DateOnly(2026, 11, 3), BankStatements.ReadCsv($"Date,Description,Amount\n{date},Rent,-10.00\n").Lines.Single().Date);

    [Fact] // B13
    public void Rows_that_cant_be_read_are_counted_and_totals_under_the_list_arent()
    {
        var read = BankStatements.ReadCsv("Date,Description,Amount\n2026-11-03,Rent,-10.00\n3rd of Nov 2026,Fuel,-20.00\n2026-11-04,Shop,12x4\n,Closing balance,500.00\n\n");
        Assert.Single(read.Lines);
        Assert.Equal(2, read.Unread);
        Assert.StartsWith("2 rows couldn't be read", read.UnreadLine);
        Assert.Contains("None of the rows", BankStatements.ReadCsv("Date,Description,Amount\n3rd of Nov 2026,Fuel,-20.00\n").Problem);
    }

    private static Renewal Domain(DateOnly on, int months = 12) => new()
    {
        Id = "r", Name = "karoocoffee.co.za", RenewsOn = on, PeriodMonths = months, ClientName = "Karoo Coffee Roasters", Cost = 99m, Price = 199m, Created = Now,
    };

    [Fact] // B16
    public void A_monthly_renewal_on_the_31st_comes_back_to_the_31st()
    {
        var renewal = Domain(new DateOnly(2027, 1, 31), months: 1);
        var dates = new List<string>();
        for (var i = 0; i < 4; i++)
            dates.Add((renewal = RenewalRules.Next(renewal)).RenewsOn.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(["2027-02-28", "2027-03-31", "2027-04-30", "2027-05-31"], dates);

        // A date changed by hand is taken as it is.
        var february = RenewalRules.Next(Domain(new DateOnly(2027, 1, 31), months: 1));
        Assert.Equal(new DateOnly(2027, 3, 15), RenewalRules.Next(february with { RenewsOn = new DateOnly(2027, 2, 15) }).RenewsOn);
        Assert.Equal(new DateOnly(2027, 3, 30), RenewalRules.CoversUntil(february));
    }

    [Fact] // B17
    public void Putting_a_renewals_date_right_doesnt_bill_the_client_twice_but_the_next_year_does()
    {
        var renewal = Domain(new DateOnly(2026, 12, 1));
        var drafted = new HashSet<string> { RenewalRules.InvoiceKey(renewal) };
        Assert.Empty(RenewalRules.InvoicesDue([renewal with { RenewsOn = new DateOnly(2026, 12, 9) }], drafted, Samples.Settings, Today));
        Assert.Single(RenewalRules.InvoicesDue([RenewalRules.Next(renewal)], drafted, Samples.Settings, new DateOnly(2027, 11, 25)));
        var monthly = Domain(new DateOnly(2026, 12, 1), months: 1);
        Assert.False(RenewalRules.IsInvoiced(RenewalRules.Next(monthly), drafted));
    }

    [Fact] // B18, B25
    public void Renewed_can_be_undone_and_its_cost_has_a_company()
    {
        using var store = Store();
        var before = store.SaveRenewal(Domain(new DateOnly(2026, 12, 1)));
        var (next, expense) = store.MarkRenewed(before, Today, "co");
        Assert.Equal("co", expense!.CompanyId);
        store.SaveRenewal(next with { Notes = "Moved to xneelo" });

        store.UndoRenewed(before, expense);
        var after = store.ListRenewals().Single();
        Assert.Equal((before.RenewsOn, "Moved to xneelo"), (after.RenewsOn, after.Notes));
        Assert.Empty(store.ListAllEntries());
    }

    [Fact] // B25
    public void New_money_from_a_statement_belongs_to_the_company_whose_statement_it_is()
    {
        using var store = Store();
        new BankImport(store, new DocumentService(store)).Apply(new BankLine(Today, -50m, "PARKING", "k"), new BankMatch(BankMatchKind.NewExpense, null, "Expense", false), "Travel", null, Now, "co");
        Assert.Equal("co", store.ListAllEntries().Single().CompanyId);
        Assert.Equal("b", CompanyBilling.ForCustomer([Issued("1", company: "a") with { Updated = Now }, Issued("2", company: "b") with { Updated = Now.AddDays(1) }, Issued("3") with { Updated = Now.AddDays(2) }], "karoo coffee roasters"));
    }

    [Fact] // B19
    public void A_deposit_is_counted_once_in_what_was_invoiced_and_a_draft_not_at_all()
    {
        var deposit = Issued("INV-0001", 300m) with { DepositFor = "q" };
        var final = Issued("INV-0002", 1000m) with { DepositsTaken = [new DepositTaken(deposit.Id, "INV-0001", 300m)] };
        var draft = Samples.InXero("9", 700m).WithXero(x => x with { Status = XeroStatuses.Draft });
        Assert.Equal(1000m, ClientMoney.For([deposit, final, draft], Today).InvoicedThisYear);

        var client = new Client { Id = "c1", Name = "Karoo Coffee Roasters" };
        var star = StudioMap.Build([client], [], [], [deposit, final, draft], new UptimeSettings(), [], Today).Single(s => s.Id == "c1");
        Assert.Equal($"{Money.Show(1000m)} invoiced in the last 12 months", star.Detail);
    }

    [Fact] // B20
    public void A_quote_that_ran_out_is_no_work_under_way()
    {
        var client = new Client { Id = "c1", Name = "Karoo Coffee Roasters" };
        StarState With(DateOnly date, DateOnly? expires)
        {
            var quote = Samples.InXero("1", kind: DocumentKind.Quote);
            quote = quote with { Document = quote.Document with { Date = date, DueOrExpiryDate = expires } };
            return StudioMap.Build([client], [], [], [quote], new UptimeSettings(), [], Today).Single(s => s.Id == "c1").State;
        }
        Assert.Equal(StarState.Busy, With(Today.AddDays(-20), Today));
        Assert.Equal(StarState.Quiet, With(Today.AddDays(-20), Today.AddDays(-1)));
        Assert.Equal(StarState.Busy, With(Today.AddDays(-90), null));
        Assert.Equal(StarState.Quiet, With(Today.AddDays(-91), null));
    }

    [Fact] // B22
    public void An_invoice_here_and_in_Xero_is_on_the_statement_once()
    {
        StatementLine Line(string number, decimal due) => new(number, Today, Today, due, due, null);
        var paidHere = Issued("INV-0003");
        var lines = Statements.Together([Line("INV-0001", 100m)], [Line("inv-0001", 450m), Line("INV-0002", 200m), Line("INV-0003", 450m)], [paidHere]);
        Assert.Equal([("INV-0001", 100m), ("INV-0002", 200m)], lines.Select(l => (l.Number, l.AmountDue)));
    }

    [Theory] // B23
    [InlineData("1150", 0, 150, 2)]
    [InlineData("900", -100, 0, 3)]
    [InlineData("1040", 40, 0, 3)]
    [InlineData("1000", 0, 0, 2)]
    public void An_imported_total_that_isnt_the_lines_says_why(string total, int extra, int vat, int lines)
    {
        var doc = DocumentImport.Plan($"Number,Client,Date,Description,Quantity,Price,Total\nINV-1,Karoo,2026-11-01,Site,1,600,{total}\nINV-1,Karoo,2026-11-01,Hosting,1,400,{total}\n",
            null, [], Now).Documents.Single().Document;
        Assert.Equal(lines, doc.Lines.Count);
        Assert.Equal(vat, doc.TaxTotal);
        Assert.Equal(1000m + extra, doc.LinesTotal());
        Assert.Equal(doc.Total, doc.LinesTotal() + doc.TaxTotal);
    }

    [Fact] // B32
    public void Taking_a_person_off_a_client_can_be_undone_with_what_they_got()
    {
        using var store = Store();
        var contacts = new ContactService(store);
        store.SaveClient(new Client { Id = "c1", Name = "Karoo Coffee" });
        store.SaveContact(new Person { Id = "p1", Name = "Thandi Mokoena", Emails = [new("Work", "thandi@karoo.example")], ClientId = "c1" });
        contacts.MakeMain("c1", "p1");
        contacts.Send("c1", "p1", MailFor.Invoices);

        var before = contacts.Unlink("p1")!;
        Assert.Null(store.GetClient("c1")!.MainContactId);
        contacts.PutBackWith("p1", before);
        var client = store.GetClient("c1")!;
        Assert.Equal("p1", client.MainContactId);
        Assert.Contains("p1", ClientMailTo.People(client, MailFor.Invoices));
        Assert.Equal("c1", store.GetContact("p1")!.ClientId);
    }
}
