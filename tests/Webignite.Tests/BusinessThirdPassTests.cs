using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using Webignite.Core.Books;
using Webignite.Core.Clients;
using Webignite.Core.Documents;
using Webignite.Core.Finance;
using Webignite.Core.People;
using Webignite.Core.Renewals;
using Webignite.Core.Time;
using Webignite.Core.Xero;
using Webignite.Data;
using Webignite.Services;
using Webignite.Tools;
using Webignite.Xero;
using Webignite.Xero.Auth;

namespace Webignite.Tests;

/// <summary>The rules behind the third pass over Business in the bug review (docs/bug-review.md); each test names its finding.</summary>
public sealed class BusinessThirdPassTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 30, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = new(2026, 12, 30);
    private readonly string folder = Directory.CreateTempSubdirectory("webignite-business-third").FullName;

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(folder, recursive: true);
    }

    private LocalStore Store() => new(Path.Combine(folder, "test.db"), new Vault(RandomNumberGenerator.GetBytes(32)));

    private static StoredDocument InXero(DocumentOrigin origin = DocumentOrigin.New) => new()
    {
        Id = "d", Status = DocumentStatus.InXero,
        Document = Samples.Completed(Samples.NewInvoice(Samples.Priced("Hosting", 1, 450m))) with { Origin = origin },
        Xero = new() { Id = "inv1", Number = "INV-0111", State = XeroWriteState.Verified, ContactId = "k1", Status = "AUTHORISED" },
    };

    [Fact] // B87
    public void A_pdf_drawn_here_says_what_Xero_has_when_it_was_changed_there()
    {
        var stored = InXero();
        var there = new XeroSalesDocument
        {
            Id = "inv1", Kind = DocumentKind.Invoice, Number = "INV-0111", ContactId = "k1", ContactName = "Karoo Coffee", Date = Today, DueOrExpiry = Today.AddDays(14),
            Lines = [new Line { Description = "Hosting and care", Quantity = 1, UnitPrice = 600m }], Subtotal = 600m, Total = 600m, AmountDue = 500m, AmountPaid = 100m, Status = "AUTHORISED",
        };
        var drawn = XeroDocuments.AsInXero(stored, there);
        Assert.Equal(("Hosting and care", 600m, 500m, Today.AddDays(14)), (drawn.Document.Lines.Single().Description, drawn.Document.Total, drawn.Xero.AmountDue, drawn.Document.DueOrExpiryDate));
        Assert.Equal((stored.Id, stored.Status), (drawn.Id, drawn.Status));
        Assert.Equal(450m, stored.Document.Total);
        Assert.Equal((450m, 500m), (XeroDocuments.WithAmounts(stored, there).Document.Total, XeroDocuments.WithAmounts(stored, there).Xero.AmountDue));
    }

    [Fact] // B88
    public void A_final_invoice_settled_only_by_its_deposits_can_be_voided()
    {
        var quote = OwnInvoicing.Issue(Samples.Stored(Samples.Completed(Samples.NewInvoice(Samples.Priced("Website", 1, 10000m)) with { Kind = DocumentKind.Quote })), [], Now)!;
        var deposit = OwnInvoicing.Issue(Deposits.Make(quote, 100m, Samples.Settings, Today), [quote], Now)!;
        var final = OwnInvoicing.Settle(OwnInvoicing.Issue(Deposits.Take(DocumentCopies.Copy(quote, DocumentKind.Invoice, Samples.Settings, Today), quote, [quote, deposit]), [quote, deposit], Now)!);
        Assert.Equal(Settlement.Paid, final.Settled?.As);
        Assert.True(OwnInvoicing.CanVoid(final));
        Assert.NotNull(OwnInvoicing.Void(final, Now));
        Assert.False(OwnInvoicing.CanVoid(OwnInvoicing.Settle(deposit with { Own = deposit.Own! with { Payments = [new OwnPayment(Today, 10000m, null, Now)] } })));
    }

    [Fact] // B89
    public void Credit_notes_and_bills_in_a_file_dont_come_in_as_invoices()
    {
        const string csv = """
            Type,InvoiceNumber,ContactName,InvoiceDate,Total,Currency
            Sales invoice,INV-0050,G3,2025-03-01,1700.00,USD
            Sales credit note,CN-0001,G3,2025-03-02,500.00,USD
            Bill,B-77,xneelo,2025-03-02,99.00,ZAR
            """;
        var plan = DocumentImport.Plan(csv, null, [], Now);
        var only = Assert.Single(plan.Documents);
        Assert.Equal(("INV-0050", "USD"), (OwnInvoicing.NumberOf(only), only.Document.Currency)); // the currency is B90
        Assert.Equal(2, plan.Problems.Count);
        Assert.Contains("CN-0001", plan.Problems[0], StringComparison.Ordinal);
        Assert.Contains("sales credit note", plan.Problems[0], StringComparison.Ordinal);
    }

    [Theory] // B90
    [InlineData("AUD", "AUD")]
    [InlineData("", "ZAR")]
    [InlineData("Rand", "ZAR")]
    public void The_currency_in_a_file_is_the_documents(string typed, string currency) =>
        Assert.Equal(currency, Money.CurrencyOf(DocumentImport.Plan($"InvoiceNumber,ContactName,InvoiceDate,Total,CurrencyCode\nINV-1,G3,2025-03-01,100.00,{typed}\n", DocumentKind.Invoice, [], Now).Documents.Single().Document.Currency));

    [Fact] // B90
    public void A_currency_that_cant_be_read_is_said()
    {
        var plan = DocumentImport.Plan("InvoiceNumber,ContactName,InvoiceDate,Total,Currency\nINV-1,G3,2025-03-01,100.00,Monopoly money\n", DocumentKind.Invoice, [], Now);
        Assert.Empty(plan.Documents);
        Assert.Contains("Monopoly money", Assert.Single(plan.Problems), StringComparison.Ordinal);
    }

    [Fact] // B94
    public void An_assistant_only_suggests_a_new_number_for_a_clients_contact_person()
    {
        using var store = Store();
        var business = new AssistantBusiness(store) { Who = "ChatGPT" };
        var clients = new ClientService(store);
        business.AddClient("Karoo Coffee");
        var person = business.AddContact("Thandi Mokoena", phone: "082 111 2222", client: "Karoo Coffee");
        var id = clients.Find("Karoo Coffee")!.Id;
        new ContactService(store).MakeMain(id, person.Id);

        var line = business.UpdateContact(person.Id, phone: "083 999 9999", role: "Owner");
        Assert.Equal(("082 111 2222", "Owner"), (Assert.Single(line.Phones), line.Role));
        Assert.Contains("083 999 9999", line.Waiting, StringComparison.Ordinal);
        Assert.Equal(("082 111 2222", "083 999 9999"), (clients.Get(id)!.Phone, clients.Get(id)!.Suggested?.Phone));

        clients.Accept(id);
        Assert.Equal(("083 999 9999", "083 999 9999"), (clients.Get(id)!.Phone, new ContactService(store).Get(person.Id)!.Phone));

        // Someone who isn't the contact person is changed as before.
        var other = business.AddContact("Sipho Dlamini", phone: "082 333 4444", client: "Karoo Coffee");
        Assert.Equal("084 555 6666", business.UpdateContact(other.Id, phone: "084 555 6666").Phones[0]);
    }

    [Theory] // B95
    [InlineData(";")]
    [InlineData("\t")]
    [InlineData(",")]
    public void A_bank_csv_is_read_whatever_is_between_its_cells(string between)
    {
        var read = BankStatements.ReadCsv($"Account 123\n\nDate;Description;Amount\n2026-11-03;\"Rent\nOffice park\";\"-1 250,50\"\n2026-11-04;TV 42\" LG;-10.00\n2026-11-05;Fuel;-20.00\n".Replace(";", between, StringComparison.Ordinal));
        Assert.Null(read.Problem);
        Assert.Equal([(-1250.50m, "Rent Office park"), (-10m, "TV 42\" LG"), (-20m, "Fuel")], read.Lines.Select(l => (l.Amount, l.Description)));
    }

    [Fact] // B95
    public void A_quote_that_never_closes_doesnt_swallow_the_rows_after_it()
    {
        var read = BankStatements.ReadCsv("Date,Description,Amount\n2026-11-03,\"Rent,-10.00\n2026-11-04,Fuel,-20.00\n2026-11-05,Shop,-30.00\n");
        Assert.Equal([-20m, -30m], read.Lines.Select(l => l.Amount));
    }

    [Theory] // B96
    [InlineData("5 Marlboro 2063", null)]
    [InlineData("00 Mayfair 2092", null)]
    [InlineData("00 May 2026", null)]
    [InlineData("5 Marlboro 2063, 3 Sept 2026", "2026-09-03")]
    [InlineData("3rd March 2026", "2026-03-03")]
    public void A_street_and_postcode_isnt_a_date(string line, string? date) =>
        Assert.Equal(date, BillReader.FirstDate(line)?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));

    [Fact] // B96
    public void The_tax_in_a_total_isnt_the_total_and_a_bare_invoice_number_is_seen()
    {
        var bill = BillReader.Read("xneelo\nTax Invoice: 1123\nDate: 3 March 2026\nTotal 1 150.00\nTotal VAT included 150.00\n", []);
        Assert.Equal(("1123", 1150m, new DateOnly(2026, 3, 3)), (bill.Number, bill.Total, bill.Date));
        Assert.Null(BillReader.Read("xneelo\nInvoice: 12 March 2026\nTotal 99.00\n", []).Number);
        Assert.Null(BillReader.Read("xneelo\nInvoice: 12/03/2026\nTotal 99.00\n", []).Number);
        Assert.Equal("INV-9", BillReader.Read("xneelo\nInvoice number: INV-9\nTotal 99.00\n", []).Number);
    }

    [Fact] // B97, B113
    public void The_todo_for_a_renewal_comes_with_its_first_reminder_and_not_at_all_when_they_were_cleared()
    {
        Renewal Contract(IReadOnlyList<int>? days, int left) =>
            new() { Id = "r", Name = "Office lease", Kind = RenewalKind.Contract, RenewsOn = Today.AddDays(left), RemindDays = days };
        int Todos(Renewal renewal) => RenewalRules.Reminders([renewal], new HashSet<string>(), Today, Now).Count;
        Assert.Equal((0, 1), (Todos(Contract([7], 25)), Todos(Contract([7], 7))));
        Assert.Equal((0, 1), (Todos(Contract(null, 31)), Todos(Contract(null, 30))));
        Assert.Equal((0, 0), (Todos(Contract([], 3)), Todos(Contract([], -1))));
        Assert.Empty(RenewalRules.RemindersDue([Contract([], 3)], Today));
        Assert.Equal(1, Todos(new Renewal { Id = "w", Name = "karoocoffee.co.za", RenewsOn = Today.AddDays(12), RemindDaysBefore = 14 }));
    }

    [Fact] // B100
    public void A_currency_the_app_doesnt_offer_is_shown_with_its_code()
    {
        Assert.Equal("AUD\u00a01\u00a0200.00", Money.Show(1200m, "AUD"));
        Assert.Equal("R\u00a05\u00a0000.00 + AUD\u00a0200.00", Money.ShowSum([(5000m, "ZAR"), (200m, "AUD")]));
    }

    [Fact] // B101
    public void A_cards_budget_is_in_its_companys_currency()
    {
        var companies = new CompanySettings { Companies = [new Company("us", "Karoo Inc", "blue") { Currency = "USD" }, new Company("za", "Karoo", "red") { Currency = "ZAR" }] };
        var card = new Card("c", "Business card") { CompanyId = "us", Holder = "Sam Nkosi" };
        MoneyEntry Spend(string id, decimal amount, string company) =>
            new() { Id = id, Kind = EntryKind.Expense, Date = Today, Amount = amount, Party = "Adobe", Category = "Software", CardId = "c", CompanyId = company };
        var settings = new CardSettings { Cards = [card], Budgets = [new Budget("c", "Software", 100m)] };
        var budget = Cards.Budgets(settings, [Spend("a", 40m, "us"), Spend("b", 900m, "za")], Today, companies).Single();
        Assert.Equal((40m, "USD"), (budget.Spent, budget.Currency));
        Assert.Contains("$40.00", Cards.Chase(new ReceiptDue(Spend("a", 40m, "us"), card, TimeSpan.Zero), "Eddie", companies).Body, StringComparison.Ordinal);
    }

    [Fact] // B102
    public void Made_like_the_invoice_the_quote_isnt_called_a_tax_invoice()
    {
        var invoice = DesignEditing.Change(DesignPresets.Classic(DocumentKind.Invoice), "title", b => b with { Text = "TAX INVOICE" });
        Assert.Null(DesignEditing.TurnedInto(invoice, DocumentKind.Quote).Block("title")!.Text);
        var own = DesignEditing.Change(invoice, "title", b => b with { Text = "For you" });
        Assert.Equal("For you", DesignEditing.TurnedInto(own, DocumentKind.Quote).Block("title")!.Text);
    }

    [Fact] // B103
    public void A_column_moves_along_a_full_row()
    {
        string Row(DocumentDesign design) => string.Join(" | ", design.Rows[1].Cells.Select(c => string.Join("+", c.Blocks.Select(b => b.Id))));
        var four = DesignEditing.Move(DesignPresets.Classic(DocumentKind.Invoice), "notes", DesignSpot.OwnColumn(1, 0));
        Assert.Equal("notes | from | to | facts", Row(four));
        Assert.Equal("from | to | facts | notes", Row(DesignEditing.Move(four, "notes", DesignSpot.OwnColumn(1, 4))));
        Assert.Equal("facts | notes | from | to", Row(DesignEditing.Move(four, "facts", DesignSpot.OwnColumn(1, 0))));

        var places = DocumentPdfMaker.Draw(DesignSample.Sheet(DocumentKind.Invoice, new MailBrand(), four, Today, false), 0.5).Places;
        var row = places.Rows.First(r => r.Row == 1);
        var (left, width) = row.Cells[3];
        var middle = row.Box.Y + row.Box.Height / 2;
        Assert.Equal(DesignSpot.OwnColumn(1, 4), places.SpotAt(four, DesignBlockKind.Notes, 0, left + width - 2, middle, "notes"));
        Assert.False(places.SpotAt(four, DesignBlockKind.Logo, 0, left + width - 2, middle, "logo").NewCell);
    }

    [Fact] // B104
    public void What_was_taken_off_a_line_shows_without_columns_for_it()
    {
        var row = new SheetRow("Hosting: a year\nLess 10%", "1", "500", "450") { Item = "Hosting", WithoutItem = "a year", Discount = "10%" };
        Assert.Equal(("Hosting\nLess 10%", "Hosting"), (row.ItemOnly(hasDiscount: false), row.ItemOnly(hasDiscount: true)));
        Assert.Equal("Hosting", (row with { Description = "Hosting: a year", Discount = null }).ItemOnly(hasDiscount: false));
    }

    [Fact] // B108
    public void The_time_page_and_the_invoice_made_from_it_come_to_the_same_cent()
    {
        var client = new Client { Id = "c", Name = "Karoo Coffee", HourlyRate = 650m };
        TimeEntry[] entries = [.. Enumerable.Range(0, 7).Select(i => new TimeEntry { Id = $"t{i}", Date = Today, Minutes = 5, ClientId = "c" })];
        var billed = TimeInvoice.Lines(entries, client, new DateOnly(2026, 12, 1)).Lines.Sum(l => l.Amount());
        Assert.Equal(379.17m, billed);
        Assert.Equal(billed, TimeRules.Worth(entries, [client]).Value);
    }

    [Fact] // B109
    public void People_of_a_deleted_client_can_go_to_another_one()
    {
        using var store = Store();
        var (clients, contacts) = (new ClientService(store), new ContactService(store));
        var client = clients.Add("Karoo Coffee");
        var kept = clients.Add("Fynbos Physio");
        contacts.Save(new Person { Id = "p", Name = "Thandi", ClientId = client.Id });
        contacts.Save(new Person { Id = "q", Name = "Sipho", ClientId = kept.Id });
        Assert.Empty(contacts.WithNoClient());
        clients.Delete(client.Id);
        Assert.Equal("Thandi", Assert.Single(contacts.WithNoClient()).Name);
        clients.Restore(client);
        Assert.Empty(contacts.WithNoClient());
        Assert.Single(contacts.ForClient(client.Id));
    }

    [Fact] // B111
    public async Task A_wifi_sign_in_page_isnt_a_reply_from_Xero()
    {
        var cancel = TestContext.Current.CancellationToken;
        var tokens = new MemoryTokenStore();
        tokens.WriteRefreshToken("refresh");
        XeroApi Api(bool tokenToo)
        {
            var http = new HttpClient(new Hotel(tokenToo));
            return new XeroApi(new XeroSession(new XeroOptions { ClientId = "abc" }, http, tokens), http, "t1");
        }
        var read = await Assert.ThrowsAsync<XeroException>(() => Api(tokenToo: false).GetAsync("Invoices", cancel));
        Assert.StartsWith("Couldn't reach Xero", read.Message, StringComparison.Ordinal);
        var signIn = await Assert.ThrowsAsync<XeroSignInException>(() => Api(tokenToo: true).GetAsync("Invoices", cancel));
        Assert.StartsWith("Couldn't reach Xero", signIn.Message, StringComparison.Ordinal);
        Assert.NotNull(tokens.ReadRefreshToken()); // still signed in once the Wi-Fi is
    }

    [Fact] // B114
    public void The_books_say_income_tax() => Assert.Equal("Income tax owed", ChartOfAccounts.Default.Single(a => a.Code == "2300").Name);

    // Wi-Fi that answers everything with its own page, for the sign-in too or only after it.
    private sealed class Hotel(bool tokenToo) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = !tokenToo && request.RequestUri!.Host == "identity.xero.com"
                    ? new StringContent("""{"access_token":"a","refresh_token":"r","expires_in":1800}""", Encoding.UTF8, "application/json")
                    : new StringContent("<html>Welcome to the hotel</html>", Encoding.UTF8, "text/html"),
            });
    }
}
