using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using Webignite.Core.Books;
using Webignite.Core.Clients;
using Webignite.Core.Documents;
using Webignite.Core.Finance;
using Webignite.Core.Mail;
using Webignite.Core.People;
using Webignite.Core.Projects;
using Webignite.Core.Renewals;
using Webignite.Core.Retainers;
using Webignite.Core.Studio;
using Webignite.Core.Sync;
using Webignite.Core.Time;
using Webignite.Core.Web;
using Webignite.Core.Xero;
using Webignite.Data;
using Webignite.Services;
using Webignite.Tools;

namespace Webignite.Tests;

/// <summary>The rules behind the second pass over Business in the bug review (docs/bug-review.md); each test names its finding.</summary>
public sealed class BusinessSecondPassTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 11, 20, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = new(2026, 11, 20);
    private static readonly CompanySettings Two = new()
    {
        Companies = [new Company("za", "Karoo Studio", "blue") { Currency = "ZAR" }, new Company("us", "Karoo Inc", "green") { Currency = "USD" }],
    };

    private readonly string folder = Directory.CreateTempSubdirectory("webignite-business-second").FullName;

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(folder, recursive: true);
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    private LocalStore Store() => new(Path.Combine(folder, "test.db"), new Vault(RandomNumberGenerator.GetBytes(32)));

    private static StoredDocument Issued(string number, decimal total = 450m, string? company = null, string? currency = null, string customer = "Karoo Coffee Roasters") =>
        OwnInvoicing.Issue(Samples.Stored(Samples.Completed(Samples.NewInvoice(Samples.Priced("Work", 1, total))) with
        {
            Number = number, CompanyId = company, Currency = currency ?? "ZAR", Customer = new Customer { Name = customer },
        }), [], Now)!;

    private static MoneyEntry Entry(string id, decimal amount, EntryKind kind = EntryKind.Received, string? company = null, string? currency = null) =>
        new() { Id = id, Kind = kind, Date = Today, Amount = amount, CompanyId = company, Currency = currency, Category = kind == EntryKind.Expense ? "Office" : null };

    [Fact] // B36
    public void A_long_description_goes_on_over_the_pages_of_the_pdf()
    {
        var words = string.Join('\n', Enumerable.Range(1, 120).Select(n => $"Item{n:000} done"));
        var stored = Issued("INV-0042");
        stored = stored with { Document = stored.Document with { Lines = [Samples.Priced(words, 1, 450m)] } };
        var pdf = DocumentPdfMaker.Make(DocumentSheets.Build(stored, new MailBrand(), null));
        var text = PdfText.Read(pdf);
        Assert.All(Enumerable.Range(1, 120), n => Assert.Contains($"Item{n:000}", text, StringComparison.Ordinal));
        Assert.True(PdfText.Pages(pdf) >= 2);
    }

    [Fact] // B37
    public void A_deposit_still_comes_off_when_its_quote_is_gone_and_the_quote_is_held_until_it_has()
    {
        var quote = Samples.Stored(Samples.Completed(Samples.NewInvoice(Samples.Priced("Site", 1, 1000m))) with { Kind = DocumentKind.Quote });
        quote = OwnInvoicing.Issue(quote, [], Now)!;
        var deposit = OwnInvoicing.Issue(Deposits.Make(quote, 50, Samples.Settings, Today), [quote], Now)!;
        Assert.Contains("deposit", Deposits.HoldsQuote(quote, [quote, deposit]), StringComparison.Ordinal);

        var final = Issued("INV-0099", 1000m) with { FromQuote = quote.Id };
        var taken = Deposits.Take(final, [deposit, final]);
        Assert.Equal(500m, OwnInvoicing.Due(taken));
        Assert.Null(Deposits.HoldsQuote(quote, [quote, deposit, taken]));
    }

    [Fact] // B38
    public void The_days_overdue_are_worked_out_for_a_reminder()
    {
        Assert.Equal(9, DocumentEmail.DaysOverdue(DocumentKind.Invoice, Today.AddDays(-9), Today));
        Assert.Equal(0, DocumentEmail.DaysOverdue(DocumentKind.Invoice, Today.AddDays(3), Today));
        Assert.Null(DocumentEmail.DaysOverdue(DocumentKind.Quote, Today.AddDays(-9), Today));
    }

    [Fact] // B39
    public void A_mail_that_goes_by_itself_leaves_out_the_line_it_has_no_link_for()
    {
        var mail = new FilledEmail("Invoice INV-1 [X]", "Hi Thandi\n\nPay online: [Online Invoice Link]\n\nThanks", ["[Online Invoice Link]", "[X]"]).WithoutUnfilled();
        Assert.Equal(("Invoice INV-1", "Hi Thandi\n\nThanks"), (mail.Subject, mail.Body));
        Assert.Empty(mail.Unfilled);
    }

    [Fact] // B42
    public void An_invoice_is_found_by_the_digits_of_its_number()
    {
        var invoice = Issued("INV-0042", 2800m);
        foreach (var typed in new[] { "0042", "INV 0042", "INV-0042", "2800", "2 800" })
            Assert.True(new DocumentFilter(typed).Matches(invoice, Today), typed);
        Assert.False(new DocumentFilter("0043").Matches(invoice, Today));
    }

    [Fact] // B44
    public void The_last_pixel_of_the_chart_is_the_last_month()
    {
        foreach (var width in new[] { 100.0, 333.3, 640, 1201.7 })
            Assert.Equal((0, 11, -1, -1), (ChartScale.ColumnAt(0, width, 12), ChartScale.ColumnAt(width, width, 12), ChartScale.ColumnAt(width + 0.1, width, 12), ChartScale.ColumnAt(-0.1, width, 12)));
        Assert.Equal(-1, ChartScale.ColumnAt(5, 0, 12));
    }

    [Fact] // B45
    public void Drafts_made_by_themselves_belong_to_the_company()
    {
        using var store = Store();
        store.SetSetting("companies", new CompanySettings { Companies = [new Company("za", "Karoo Studio", "blue") { VatRegistered = true }] });
        store.SaveRetainer(new Retainer { Id = "r", ClientName = "Karoo Coffee", Title = "Hosting", Lines = [Samples.Priced("Hosting", 1, 450m)], DayOfMonth = 1, Starts = new DateOnly(2026, 11, 1) });
        store.DraftRetainerInvoices(Samples.Settings, Today);
        Assert.Equal("za", Assert.Single(store.List()).Document.CompanyId);
    }

    [Fact] // B47
    public void Money_with_no_company_is_in_one_companys_books_and_the_others_say_so()
    {
        MoneyEntry[] money = [Entry("a", 100m, EntryKind.Expense), Entry("b", 40m, EntryKind.Expense, "za")];
        decimal Spent(string id) => BookExport.For(id, [], money, [], ChartOfAccounts.Default, 0, CompanyBilling.HoldsTheRest(Two, id), Two, id == "za" ? "ZAR" : "USD")
            .SelectMany(e => e.Lines).Sum(l => l.Debit);
        Assert.Equal((140m, 0m), (Spent("za"), Spent("us")));
        Assert.Contains("Karoo Studio's books", BookExport.LeftOut("us", [], money, [], Two, "USD"), StringComparison.Ordinal);
        Assert.Equal("", BookExport.LeftOut("za", [], money, [], Two, "ZAR"));
    }

    [Fact] // B54
    public void Money_in_another_currency_is_never_added_in()
    {
        var rand = Issued("INV-1", 1000m);
        var dollars = Issued("INV-2", 200m, currency: "USD");
        Assert.Equal([rand], MoneyCurrency.In([rand, dollars], "ZAR"));
        Assert.Equal(Money.Show(1000m, "ZAR") + " + " + Money.Show(200m, "USD"), Money.ShowSum([rand, dollars], Receivables.Outstanding));

        MoneyEntry[] money = [Entry("a", 100m, company: "za"), Entry("b", 30m, company: "us"), Entry("c", 5m, company: "za", currency: "USD")];
        Assert.Equal(["a"], MoneyCurrency.In(money, Two, "ZAR").Select(m => m.Id));
        Assert.Contains(Money.Show(35m, "USD"), MoneyCurrency.OtherLine(money, Two, "ZAR"), StringComparison.Ordinal);
        Assert.Equal("USD", MoneyCurrency.Page(Two, "us"));
        Assert.Equal("USD", MoneyCurrency.Page(new CompanySettings { Companies = [Two.Companies[1]] }, null));
        Assert.Contains("1 invoice, payment or expense in another currency is", BookExport.LeftOut("za", [], [money[2]], [], Two, "ZAR"), StringComparison.Ordinal);
    }

    [Fact] // B52
    public void A_price_with_more_than_cents_is_shown_as_it_is()
    {
        Assert.Contains("83.3333", Money.ShowPrice(83.3333m, "ZAR"), StringComparison.Ordinal);
        Assert.Equal(Money.Show(83.3m, "ZAR"), Money.ShowPrice(83.3m, "ZAR"));
    }

    [Fact] // B55
    public void The_not_sent_tile_shows_what_it_counts()
    {
        var inXero = Samples.InXero("1", kind: DocumentKind.Quote).WithXero(x => x with { Status = XeroStatuses.Draft });
        var here = Samples.Stored(Samples.Completed(Samples.NewInvoice()) with { Kind = DocumentKind.Quote });
        var sent = Samples.InXero("2", kind: DocumentKind.Quote).WithXero(x => x with { Status = XeroStatuses.Sent });
        StoredDocument[] all = [inXero, here, sent];
        var tile = DocumentTiles.For(DocumentKind.Quote, all, Today).Single(t => t.Show == DocumentShow.NotSent);
        Assert.StartsWith("2 ", tile.Count, StringComparison.Ordinal);
        Assert.Equal(2, new DocumentFilter(Show: DocumentShow.NotSent).Apply(all, Today).Count);
    }

    [Fact] // B56, B58
    public void An_invoiced_quote_keeps_its_accepted_day_and_is_free_again_when_its_invoice_goes()
    {
        var quote = OwnInvoicing.Issue(Samples.Stored(Samples.Completed(Samples.NewInvoice()) with { Kind = DocumentKind.Quote }), [], Now)! with
        {
            Settled = new SettledState { On = Now.AddDays(-30), As = Settlement.Accepted },
        };
        var invoiced = OwnInvoicing.MarkInvoiced(quote, Now)!;
        Assert.Equal((Now.AddDays(-30), Settlement.Invoiced), (invoiced.Settled!.On, invoiced.Settled.As));

        var invoice = Issued("INV-9") with { FromQuote = quote.Id };
        Assert.Null(OwnInvoicing.FreeQuote(invoiced, [invoiced, invoice]));
        Assert.Equal(Settlement.Accepted, OwnInvoicing.FreeQuote(invoiced, [invoiced, OwnInvoicing.Void(invoice, Now)!])!.Settled!.As);
    }

    [Fact] // B59
    public void A_statement_is_due_for_each_company_on_its_own()
    {
        StoredDocument[] all = [Issued("A-1", 100m, "za"), Issued("B-1", 200m, "us", "USD")];
        var due = Statements.Due(all, new Dictionary<string, DateOnly>(), Today);
        Assert.Equal([("za", 100m), ("us", 200m)], due.OrderBy(d => d.Open).Select(d => (d.CompanyId!, d.Open)));
        Assert.All(due, d => Assert.True(d.OneOfSeveral));
        var sent = Statements.MarkSent(new Dictionary<string, DateOnly>(), "Karoo Coffee Roasters", Today, "za");
        Assert.Equal("us", Assert.Single(Statements.Due(all, sent, Today)).CompanyId);
    }

    [Fact] // B66
    public void Credit_held_is_no_income_and_paying_it_back_no_expense()
    {
        var kept = ClientCredit.Keep("Karoo Coffee", 300m, Today, null, null, Now);
        var back = ClientCredit.Refund("Karoo Coffee", 100m, Today, null, Now);
        MoneyEntry[] money = [Entry("a", 1000m), kept, back];
        Assert.Equal((1000m, 0m), (Ledger.Sum(money, EntryKind.Received), Ledger.Sum(money, EntryKind.Expense)));
        Assert.NotEqual("", Ledger.CreditLine(money));
    }

    [Fact] // B67
    public void Undo_takes_back_only_its_own_change()
    {
        var before = new Renewal { Id = "r", Name = "karoo.co.za", RenewsOn = Today, Cost = 100m };
        var after = before with { Cost = 150m, Provider = "xneelo" };
        var now = after with { Notes = "Auto renews", Provider = "Afrihost" };
        var back = RenewalRules.TakeBack(now, before, after);
        Assert.Equal((100m, "Afrihost", "Auto renews"), (back.Cost, back.Provider, back.Notes));

        var shops = new ShopSettings { Shops = [new Shop("Costa") { Spellings = ["COSTA COFFEE", "costa.co.uk"] }] };
        var removed = Shops.RemoveSpelling(shops, "Costa", "COSTA COFFEE");
        var since = Shops.Add(removed, "Makro", ["MAKRO SA"]);
        var put = Shops.TakeBack(since, shops, removed);
        Assert.Equal(["COSTA COFFEE", "costa.co.uk"], Shops.Named(put, "Costa")!.Spellings);
        Assert.NotNull(Shops.Named(put, "Makro"));
        Assert.Null(Shops.Named(Shops.TakeBack(since, removed, since), "Makro"));
        Assert.NotNull(Shops.Named(Shops.TakeBack(Shops.Remove(shops, "Costa"), shops, Shops.Remove(shops, "Costa")), "Costa"));
    }

    [Fact] // B68
    public void A_receipt_that_cant_be_written_leaves_the_old_one()
    {
        var files = new ReceiptFiles(Path.Combine(folder, "receipts"));
        var entry = Entry("e", 10m, EntryKind.Expense);
        entry = entry with { Receipt = files.Keep("e", "old.txt", "old"u8.ToArray()) };
        var path = files.PathOf(entry)!;
        // Something in the way of the new one, as a full disk would be.
        Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(path)!, "new.txt.new"));
        Assert.ThrowsAny<Exception>(() => files.Keep("e", "new.txt", "new"u8.ToArray()));
        Assert.Equal("old", File.ReadAllText(path));

        var again = files.Keep("e", "other.txt", "other"u8.ToArray());
        Assert.Equal("other", File.ReadAllText(files.PathOf(entry with { Receipt = again })!));
        Assert.False(File.Exists(path));
    }

    [Fact] // B70
    public void Two_equal_lines_dont_both_pay_one_invoice()
    {
        BankLine Line(decimal amount, string words, int day) => new(new DateOnly(2026, 11, day), amount, words, words + day);
        var one = Issued("INV-0042", 450m);
        var matched = BankMatching.SuggestAll([Line(450m, "KAROO PAYMENT", 3), Line(450m, "INV-0042 KAROO", 9)], [one], [], [], []);
        Assert.Equal((BankMatchKind.Invoice, true), (matched[1].Match.Kind, matched[1].Match.Sure));
        Assert.NotEqual(BankMatchKind.Invoice, matched[0].Match.Kind);

        var bill = new SupplierBill { Id = "b", Supplier = "xneelo", Date = Today, Total = 99m };
        var bills = BankMatching.SuggestAll([Line(-99m, "XNEELO", 3), Line(-99m, "XNEELO", 4)], [], [bill], [], []);
        Assert.Single(bills, b => b.Match.Kind == BankMatchKind.Bill);

        // Only digits: sure when the amount fits too, else no more than a maybe.
        var plain = Issued("214", 800m);
        Assert.True(BankMatching.Suggest(Line(800m, "PMT 214", 5), [plain], [], [], []).Sure);
        Assert.False(BankMatching.Suggest(Line(50m, "PMT 214", 5), [plain], [], [], []).Sure);
        Assert.Contains("Xero isn't told", BankMatching.Suggest(Line(450m, "INV-0107", 5), [Samples.InXero("0107")], [], [], []).Label, StringComparison.Ordinal);
    }

    [Fact] // B71
    public void What_is_expected_is_less_the_credit_and_a_part_payment_came_in()
    {
        var invoice = Issued("INV-1", 1000m);
        invoice = OwnInvoicing.Credit(invoice, 200m, "Less work", Today, [invoice], Now)!;
        invoice = OwnInvoicing.Record(invoice, 300m, Today, null, Now)!;
        var due = invoice.Document.DueOrExpiryDate!.Value;
        Assert.Equal(800m, Projection.ExpectedIn(due, [invoice], [], [], new HashSet<string>()).Sum(i => i.Amount));
        Assert.Equal(300m, Projection.CameIn(Today, CameInSource.Xero, [], [invoice]));
    }

    [Fact] // B72
    public void Invoice_notes_is_no_bill_number()
    {
        Assert.Null(BillReader.Read("Acme\nInvoice notes: pay soon\nTotal 10.00", []).Number);
        Assert.Equal("A-77", BillReader.Read("Acme\nInvoice no. A-77\nTotal 10.00", []).Number);
        Assert.Equal("77", BillReader.Read("Acme\nInvoice # 77\nTotal 10.00", []).Number);
    }

    [Fact] // B73
    public void Credit_is_held_with_each_company_on_its_own()
    {
        MoneyEntry[] money = [ClientCredit.Keep("Karoo Coffee", 300m, Today, "za", null, Now), ClientCredit.Keep("Karoo Coffee", 50m, Today, "us", null, Now, currency: "USD")];
        var held = ClientCredit.ByCompany(["Karoo Coffee"], money, []);
        Assert.Equal([("za", 300m), ("us", 50m)], held.OrderByDescending(h => h.Amount).Select(h => (h.CompanyId!, h.Amount)));
        Assert.Equal(300m, ClientCredit.Held("Karoo Coffee", "za", money, []));
    }

    [Fact] // B74
    public void A_retainer_that_ended_goes_on_from_this_month_without_the_ones_missed()
    {
        var ended = new Retainer { Id = "r", ClientName = "K", Title = "Hosting", Lines = [Samples.Priced("Hosting", 1, 450m)], DayOfMonth = 1, Starts = new DateOnly(2026, 1, 1), Ends = new DateOnly(2026, 6, 30) };
        var on = RetainerSchedule.WithEnd(ended, null, Today);
        Assert.Null(on.Ends);
        Assert.Single(RetainerSchedule.Due([on], new HashSet<string>(), Samples.Settings, Today));
        // One still running keeps the months it owes.
        var running = ended with { Ends = new DateOnly(2027, 1, 31) };
        Assert.Equal(running.Starts, RetainerSchedule.WithEnd(running, null, Today).Starts);
    }

    [Fact] // B75, B81
    public void Work_under_an_older_name_or_for_a_client_left_off_the_map_is_shown()
    {
        var client = new Client { Id = "c1", Name = "Karoo Roastery", FormerNames = ["Karoo Coffee Roasters"] };
        var quote = Samples.InXero("1", 900m, kind: DocumentKind.Quote, due: Today.AddDays(9)).WithXero(x => x with { Status = XeroStatuses.Draft });
        var hidden = new Client { Id = "c2", Name = "Fynbos Physio" };
        var project = new Project { Id = "p", Name = "New site", ClientId = "c2" };
        Assert.Equal(2, ClientDirectory.Summarise(client, [quote, Issued("INV-1")], [], [], Today, [client]).Documents.Count);

        var stars = StudioMap.Build([client, hidden], [project], [], [quote], new UptimeSettings(), [], Today, new HashSet<string> { "c2" });
        Assert.Contains(stars, s => s.Kind == StarKind.Quote && s.ParentId == "c1" && s.Detail.Contains("a draft in Xero", StringComparison.Ordinal));
        Assert.Contains(stars, s => s.Name == "New site");
        Assert.DoesNotContain(stars, s => s.Id == "c2");
    }

    [Fact] // B77
    public void A_contacts_sheet_comes_back_as_it_went_out()
    {
        var client = new Client { Id = "c1", Name = "Karoo Coffee" };
        var person = new Person { Id = "p", Name = "Thandi Nkosi", Phones = [new ContactWay("Work", "+27 82 555 0101")], Company = "Nkosi Books", ClientId = "c1" };
        var back = Assert.Single(ContactFiles.FromCsv(ContactFiles.ToCsv([person], _ => "Karoo Coffee"), Now, [client]));
        Assert.Equal(("+27 82 555 0101", "Nkosi Books", "c1"), (back.Phone, back.Company, back.ClientId));
        Assert.Equal("c1", Assert.Single(ContactFiles.Plan([], [back], [client]).ToAdd).ClientId);
    }

    [Fact] // B80
    public void Time_on_an_invoice_says_so_when_it_goes()
    {
        var invoice = Issued("INV-0042");
        var entry = new TimeEntry { Id = "t", Date = Today, Minutes = 60, InvoiceId = invoice.Id };
        Assert.Equal("It is on INV-0042, which stays as it is.", TimeInvoice.OnInvoice(entry, _ => invoice));
        Assert.Equal("", TimeInvoice.OnInvoice(entry with { InvoiceId = null }, _ => invoice));
        Assert.Equal("", TimeInvoice.OnInvoice(entry, _ => null));
    }

    [Fact] // B48
    public void An_assistants_copy_takes_the_vat_of_its_company()
    {
        var old = Issued("INV-1", 1000m, "za");
        var copy = DocumentCopies.Copy(old, DocumentKind.Invoice, Samples.Settings, Today, Two.Companies[0] with { VatRegistered = true, VatRate = 15 });
        Assert.Equal(1150m, DocumentDefaults.Complete(copy.Document, Samples.Settings, Today).Total);
    }

    [Fact] // B51
    public void Vat_numbers_are_on_the_sheet_without_a_company_too()
    {
        var settings = new DocumentSettings { Vat = new() { Number = "4123456789" } };
        Assert.Equal("4123456789", CompanyBilling.VatNumber(new CompanySettings(), null, settings));
        Assert.Contains("VAT number 4987654321", DocumentSheets.Addressed(new Customer { Name = "Karoo Coffee", VatNumber = "4987654321" }, null));
    }

    [Fact] // B57
    public void An_invoice_covered_by_its_deposits_is_stamped_paid()
    {
        var invoice = Issued("INV-2", 500m) with { DepositsTaken = [new DepositTaken("d", "INV-1", 500m)] };
        Assert.Equal("PAID", DocumentSheets.Build(invoice, new MailBrand(), null).Stamp);
    }

    [Fact] // B60
    public void A_draft_cut_off_on_its_way_to_xero_is_free_once_xero_is_off()
    {
        var stuck = Samples.Stored() with { Xero = new XeroLink { State = XeroWriteState.Uncertain, ContactId = "k" } };
        Assert.True(XeroSwitch.CanTakeOver(stuck));
        var free = XeroSwitch.TakeOver(stuck, Now)!;
        Assert.Equal((XeroWriteState.None, "k", DocumentStatus.Draft), (free.Xero.State, free.Xero.ContactId, free.Status));
    }

    [Fact] // B76
    public void A_renewal_an_assistant_adds_goes_by_its_kind()
    {
        using var store = Store();
        var business = new AssistantBusiness(store, new FixedClock(Now));
        business.AddRenewal("Office lease", "2027-03-01", kind: "contract", remindDaysBefore: 60);
        var lease = Assert.Single(store.ListRenewals());
        Assert.Equal((RenewalKind.Contract, RenewalRules.UsualMonths(RenewalKind.Contract)), (lease.Kind, lease.PeriodMonths));
        Assert.Equal([60], RenewalRules.ReminderDays(lease));
    }

    [Fact] // B85
    public void A_void_invoice_owes_nothing_after_the_other_pcs_copy_is_merged_in()
    {
        var invoice = Issued("INV-1", 1000m);
        var lapsed = invoice with { Own = invoice.Own! with { DiscountLapsed = Today } };
        var voided = OwnInvoicing.Void(invoice, Now)!;
        foreach (var merged in new[] { SharedMerge.Document(lapsed, voided), SharedMerge.Document(voided, lapsed) })
            Assert.Equal((true, true), (merged.Own!.Voided is not null, merged.Own.DiscountLapsed is null));
    }

    [Fact] // B82
    public void A_note_with_a_line_break_stays_on_its_row()
    {
        var spend = Entry("e", 10m, EntryKind.Expense) with { Category = Cards.Personal, CardId = "c", Party = "Costa", Note = "Coffee\nand cake" };
        Assert.Contains("\"Coffee\nand cake\"", Cards.PersonalSheet(new CardSettings { Cards = [new Card("c", "Card")] }, [spend], Today), StringComparison.Ordinal);
    }

    [Fact] // B84
    public void Our_own_invoice_numbers_are_spotted_among_thousands()
    {
        var ours = Enumerable.Range(1, 20000).Select(n => $"INV-{n:00000}").Append("2026/114").ToHashSet(StringComparer.OrdinalIgnoreCase);
        MailSummary Mail(string subject) => new() { AccountId = "a", Folder = "INBOX", Uid = 1, Subject = subject, Preview = "", HasAttachments = true, From = new MailPerson("Acme", "billing@acme.example") };
        MoneyKind? Spot(string subject) => MoneyMail.Spot(Mail(subject), new MoneySortSettings(), ours, []);
        Assert.Null(Spot("Invoice inv-00042 query"));
        Assert.Null(Spot("Invoice 2026/114 query"));
        Assert.Equal(MoneyKind.Invoice, Spot("Invoice INV-99999"));
        Assert.Equal(MoneyKind.Invoice, Spot("Invoice INV-00042-B"));
    }
}
