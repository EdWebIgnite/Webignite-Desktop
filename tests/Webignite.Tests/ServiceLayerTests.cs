using System.Security.Cryptography;
using Webignite.Core.Clients;
using Webignite.Core.Xero;
using Webignite.Data;
using Webignite.Services;

namespace Webignite.Tests;

/// <summary>Pages read and change quotes, invoices and clients through these, so one change can't undo another.</summary>
public sealed class ServiceLayerTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("webignite-services-").FullName;
    private readonly LocalStore store;

    public ServiceLayerTests() => store = new LocalStore(Path.Combine(folder, "webignite.db"), new Vault(RandomNumberGenerator.GetBytes(32)));

    public void Dispose()
    {
        store.Dispose();
        Directory.Delete(folder, recursive: true);
    }

    [Fact]
    public void A_bank_statement_records_what_was_confirmed_and_shows_only_new_lines_next_time()
    {
        var documents = new DocumentService(store);
        var import = new BankImport(store, documents);
        var now = new DateTimeOffset(2026, 11, 27, 10, 0, 0, TimeSpan.FromHours(2));
        store.Save(Samples.InXero("0104", 2800m).WithXero(x => x with { Status = "AUTHORISED" }));
        var bill = store.SaveSupplierBill(new Webignite.Core.Finance.SupplierBill { Id = "b1", Supplier = "xneelo (Pty) Ltd", Date = new DateOnly(2026, 11, 1), Total = 1899m });
        var csv = "Date,Description,Amount\n2026/11/03,FNB APP PAYMENT INV-0104,2800.00\n2026/11/04,DEBIT ORDER XNEELO,-1899.00\n2026/11/05,ADOBE SYSTEMS 1234,-1150.00\n";
        var statement = Webignite.Core.Finance.BankStatements.Read("s.csv", csv);
        var settings = new Webignite.Core.Finance.BankSettings();

        var lines = import.Prepare(statement, settings);
        Assert.Equal([Webignite.Core.Finance.BankMatchKind.NewExpense, Webignite.Core.Finance.BankMatchKind.Bill, Webignite.Core.Finance.BankMatchKind.Invoice],
            lines.Select(l => l.Match.Kind));
        foreach (var (line, match) in lines)
            import.Apply(line, match, "Software and subscriptions", "Adobe", now);

        var entries = store.ListEntries(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30));
        Assert.Contains(entries, e => e.Kind == Webignite.Core.Finance.EntryKind.Received && e.Amount == 2800m && e.Note == "INV-0104");
        Assert.Contains(entries, e => e.BillId == bill.Id && e.Date == new DateOnly(2026, 11, 4));
        Assert.Contains(entries, e => e.Category == "Software and subscriptions" && e.Party == "Adobe" && e.Amount == 1150m);
        Assert.NotNull(store.GetSupplierBill("b1")!.Paid);

        settings = settings.WithSeen(lines.Select(l => l.Line.Key));
        Assert.Empty(import.Prepare(statement, settings));
    }

    [Fact]
    public void A_bank_payment_made_in_time_keeps_the_discount_though_the_statement_came_in_after_it_lapsed()
    {
        var documents = new DocumentService(store);
        var import = new BankImport(store, documents);
        var due = new DateOnly(2026, 11, 10);
        var doc = Samples.Completed(Samples.NewInvoice(Samples.Priced("Website", 1, 10000m)) with { Currency = "ZAR", DocumentDiscountPercent = 10m, DueOrExpiryDate = due });
        var issued = OwnInvoicing.Issue(Samples.Stored(doc), [], new DateTimeOffset(2026, 11, 1, 10, 0, 0, TimeSpan.FromHours(2)))!;
        var invoice = store.Save(ConditionalDiscount.Check(issued, new DateOnly(2026, 11, 27)));
        Assert.Equal(10000m, OwnInvoicing.Due(invoice));
        var now = new DateTimeOffset(2026, 11, 27, 10, 0, 0, TimeSpan.FromHours(2));

        // The client paid the full price on the due date, not taking the discount: R9 000 pays it, R1 000 is theirs.
        var line = new Webignite.Core.Finance.BankLine(due, 10000m, "FNB APP PAYMENT", "k");
        import.Apply(line, new Webignite.Core.Finance.BankMatch(Webignite.Core.Finance.BankMatchKind.Invoice, invoice.Id, "", true), null, null, now);

        var paid = store.Get(invoice.Id)!;
        Assert.Equal(Settlement.Paid, paid.Settled?.As);
        Assert.Null(paid.Own!.DiscountLapsed);
        var entries = store.ListEntries(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30));
        Assert.Contains(entries, e => e.DocumentId == invoice.Id && e.Amount == 9000m);
        Assert.Contains(entries, e => e.DocumentId is null && e.Amount == 1000m && e.ClientCredit);
    }

    [Fact]
    public void A_bank_line_for_an_invoice_voided_meanwhile_is_money_received_not_a_payment_on_it()
    {
        var documents = new DocumentService(store);
        var import = new BankImport(store, documents);
        var now = new DateTimeOffset(2026, 11, 27, 10, 0, 0, TimeSpan.FromHours(2));
        var invoice = store.Save(OwnInvoicing.Issue(Samples.Stored(Samples.Completed(Samples.NewInvoice(Samples.Priced("Hosting", 1, 1000m)))), [], now)!);
        var line = new Webignite.Core.Finance.BankLine(new DateOnly(2026, 11, 27), 1000m, "FNB APP PAYMENT", "k");
        var match = new Webignite.Core.Finance.BankMatch(Webignite.Core.Finance.BankMatchKind.Invoice, invoice.Id, "", true);
        // Matched when the statement was read; voided before the line was brought in.
        documents.Change(invoice.Id, s => OwnInvoicing.Void(s, now));

        var said = import.Apply(line, match, null, null, now);

        Assert.Equal(0m, OwnInvoicing.Paid(store.Get(invoice.Id)!));
        var entry = Assert.Single(store.ListEntries(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30)));
        Assert.Null(entry.DocumentId);
        Assert.Equal(1000m, entry.Amount);
        Assert.StartsWith("Money received, not put on", said, StringComparison.Ordinal);
    }

    [Fact]
    public void A_bank_payment_of_more_than_an_own_invoice_owes_holds_the_extra_as_credit_for_the_next_invoice()
    {
        var documents = new DocumentService(store);
        var import = new BankImport(store, documents);
        var now = new DateTimeOffset(2026, 11, 27, 10, 0, 0, TimeSpan.FromHours(2));
        var invoice = store.Save(OwnInvoicing.Issue(Samples.Stored(Samples.Completed(Samples.NewInvoice(Samples.Priced("Hosting", 1, 1000m)))), [], now)!);
        var line = new Webignite.Core.Finance.BankLine(new DateOnly(2026, 11, 27), 1200m, "FNB APP PAYMENT", "k");

        import.Apply(line, new Webignite.Core.Finance.BankMatch(Webignite.Core.Finance.BankMatchKind.Invoice, invoice.Id, "", true), null, null, now);

        Assert.Equal(Settlement.Paid, store.Get(invoice.Id)!.Settled?.As);
        var entries = store.ListEntries(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30));
        Assert.Contains(entries, e => e.DocumentId == invoice.Id && e.Amount == 1000m);
        Assert.Contains(entries, e => e.DocumentId is null && e.Amount == 200m && e.ClientCredit);
        var chart = Webignite.Core.Books.ChartOfAccounts.Default;
        var books = Webignite.Core.Books.Postings.Books(store.List(), entries, chart);
        Assert.Equal(1200m, Webignite.Core.Books.BookReports.Balance(chart.First(a => a.Role == Webignite.Core.Books.AccountRole.Bank), books, DateOnly.MinValue, new DateOnly(2026, 11, 30)));
        Assert.Equal(200m, Webignite.Core.Books.BookReports.Balance(chart.First(a => a.Role == Webignite.Core.Books.AccountRole.ClientCredit), books, DateOnly.MinValue, new DateOnly(2026, 11, 30)));

        // The client's next invoice takes the credit off, with no money entry, as no money came in.
        var customer = invoice.Document.Customer.Name;
        Assert.Equal(200m, documents.CreditHeld(customer, null));
        var next = store.Save(OwnInvoicing.Issue(Samples.Stored(Samples.Completed(Samples.NewInvoice(Samples.Priced("Hosting", 1, 500m)))), [invoice], now)!);
        var used = documents.UseCredit(next.Id, new DateOnly(2026, 11, 27), now)!;
        Assert.Equal(300m, OwnInvoicing.Due(used));
        Assert.Equal(0m, documents.CreditHeld(customer, null));
        Assert.Equal(entries.Count, store.ListEntries(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30)).Count);
        Assert.Null(documents.UseCredit(next.Id, new DateOnly(2026, 11, 27), now));

        // Paying back credit is checked against what is held.
        Assert.NotNull(documents.RefundCredit(customer, 50m, new DateOnly(2026, 11, 27), null, now).Problem);
    }

    [Fact]
    public void A_clients_old_projects_move_into_the_Planner_once_and_time_keeps_seeing_them()
    {
        var clients = new ClientService(store);
        var projects = new ProjectService(store, () => "me", attachmentsFolder: Path.Combine(folder, "attachments"));
        var studio = clients.Add("Studio Nine");
        clients.Change(studio.Id, c => c with { Projects = [new ClientProject { Id = "p1", Name = "New website", HourlyRate = 700m }] });

        Assert.Equal(1, projects.MergeClientProjects(clients.List()));
        Assert.Equal(0, projects.MergeClientProjects(clients.List()));
        var moved = projects.Get("p1")!;
        Assert.Equal(studio.Id, moved.ClientId);
        Assert.Equal(700m, moved.HourlyRate);

        projects.Change("p1", p => p with { For = "Karoo Coffee" });
        var forTime = clients.ForTime().Single(c => c.Id == studio.Id);
        Assert.Equal("New website for Karoo Coffee", Assert.Single(forTime.Projects).Name);
    }

    [Fact]
    public void Saving_the_client_details_keeps_notes_and_projects_added_meanwhile()
    {
        var clients = new ClientService(store);
        var karoo = clients.Add("Karoo Coffee Roasters");
        var openOnThePage = karoo; // the page's copy, from before the note
        clients.Change(karoo.Id, c => ClientRecords.AddNote(c, "Wants the shop in phase two", Samples.Today));
        clients.Change(karoo.Id, c => c with { Projects = [new ClientProject { Id = "p1", Name = "New website" }] });

        var (saved, problems) = clients.SaveDetails(openOnThePage with { Email = "thandi@karoocoffee.co.za" });

        Assert.Empty(problems);
        Assert.Equal("thandi@karoocoffee.co.za", saved!.Email);
        Assert.Single(saved.Log);
        Assert.Single(saved.Projects);
    }

    [Fact]
    public void Client_details_with_a_problem_change_nothing()
    {
        var clients = new ClientService(store);
        var karoo = clients.Add("Karoo Coffee Roasters");
        clients.Add("Fynbos Physio");
        var (saved, problems) = clients.SaveDetails(karoo with { Name = "fynbos  physio" });
        Assert.Null(saved);
        Assert.NotEmpty(problems);
        Assert.Equal("Karoo Coffee Roasters", clients.Get(karoo.Id)!.Name);
    }

    [Fact]
    public void A_draft_saves_while_on_this_pc_and_not_once_it_is_in_xero()
    {
        var documents = new DocumentService(store);
        var draft = documents.Create(Samples.Completed(Samples.NewInvoice()));
        var typed = draft.Document with { Reference = "Website, November" };
        Assert.Equal("Website, November", documents.SaveDraft(draft.Id, typed).Document.Reference);

        documents.Change(draft.Id, d => d with { Xero = d.Xero with { State = XeroWriteState.Verified, Id = "x1" } });
        var refused = documents.SaveDraft(draft.Id, typed with { Reference = "Changed after" });
        Assert.Equal("Website, November", refused.Document.Reference);
        Assert.Equal(XeroWriteState.Verified, refused.Xero.State);
    }

    [Fact]
    public void A_new_draft_is_saved_under_the_id_it_was_given()
    {
        var documents = new DocumentService(store);
        var saved = documents.SaveDraft("new-1", Samples.Completed(Samples.NewInvoice()));
        Assert.Equal("new-1", saved.Id);
        Assert.NotNull(documents.Get("new-1"));
    }

    [Fact]
    public void Only_assistant_work_that_never_reached_xero_is_rejected_and_undo_brings_it_back()
    {
        var documents = new DocumentService(store);
        var fromClaude = documents.Put(Samples.Stored() with { Status = DocumentStatus.AwaitingApproval, Source = DocumentSource.Claude });
        var gone = documents.Reject(new WaitingItem(fromClaude, WaitingKind.FromAssistant, ""));
        Assert.NotNull(gone);
        Assert.Null(documents.Get(fromClaude.Id));
        documents.Restore(gone);
        Assert.NotNull(documents.Get(fromClaude.Id));

        // It went to Xero from another page meanwhile: no longer thrown away from here.
        documents.Change(fromClaude.Id, d => d with { Xero = d.Xero with { Id = "x9" } });
        Assert.Null(documents.Reject(new WaitingItem(fromClaude, WaitingKind.FromAssistant, "")));
        Assert.NotNull(documents.Get(fromClaude.Id));
    }
}
