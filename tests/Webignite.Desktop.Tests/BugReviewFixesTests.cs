using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Webignite.Core.Clients;
using Webignite.Core.Documents;
using Webignite.Core.Finance;
using Webignite.Core.Retainers;
using Webignite.Desktop.Files;
using Webignite.Desktop.ViewModels;
using Webignite.Desktop.Views;

namespace Webignite.Desktop.Tests;

/// <summary>Bugs from docs/bug-review.md, each as the person met it on the page.</summary>
public sealed class BugReviewFixesTests
{
    private static async Task<StoredDocument> IssuedInvoice(TestApp app)
    {
        app.Services.Settings.Documents = app.Services.Settings.Documents with { MakeInWebignite = true };
        var editor = new DocumentEditorViewModel(DocumentKind.Invoice, app.Services, () => { });
        editor.CustomerName = "Karoo Coffee Roasters";
        editor.Lines[0].Description = "Website hosting";
        editor.Lines[0].Price = "450";
        await editor.IssueOnlyCommand.ExecuteAsync(null);
        return app.Services.Documents.List(DocumentKind.Invoice).Single();
    }

    private static async Task<StoredDocument> PaidInvoice(TestApp app)
    {
        app.Services.Settings.Documents = app.Services.Settings.Documents with { MakeInWebignite = true };
        var editor = new DocumentEditorViewModel(DocumentKind.Invoice, app.Services, () => { });
        editor.CustomerName = "Karoo Coffee Roasters";
        editor.Lines[0].Description = "Website hosting";
        editor.Lines[0].Price = "450";
        await editor.IssueOnlyCommand.ExecuteAsync(null);
        await editor.StartPaymentCommand.ExecuteAsync(null);
        await editor.RecordPaymentCommand.ExecuteAsync(null);
        return app.Services.Documents.List(DocumentKind.Invoice).Single();
    }

    private static Action LastUndo(TestApp app)
    {
        Action? undo = null;
        app.Services.ShowNote = (_, _, act) => undo = act;
        return () => (undo ?? throw new InvalidOperationException("Nothing offered an Undo."))();
    }

    [Fact]
    public Task Removing_a_payment_under_money_opens_the_invoice_again_and_undo_pays_it() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var id = (await PaidInvoice(app)).Id;
        var undo = LastUndo(app);
        var line = app.Store.ListAllEntries().Single();

        new MoneyViewModel(app.Services).Delete(line);
        var open = app.Services.Documents.Get(id)!;
        Assert.Null(open.Settled);
        Assert.Equal(450m, OwnInvoicing.Due(open));
        Assert.Empty(app.Store.ListAllEntries());

        undo();
        Assert.Equal(Settlement.Paid, app.Services.Documents.Get(id)!.Settled?.As);
        Assert.Equal(line.Id, app.Store.ListAllEntries().Single().Id);
    });

    [Fact]
    public Task A_payment_can_be_taken_off_on_the_invoice_itself() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var paid = await PaidInvoice(app);
        // As it was left by the old Remove under Money: the line gone, the invoice still paid.
        app.Store.DeleteEntry(app.Store.ListAllEntries().Single().Id);
        var editor = new DocumentEditorViewModel(paid, app.Services, () => { });
        Assert.StartsWith("Paid ", Assert.Single(editor.PaymentRows).Text);

        editor.PaymentRows[0].TakeOffCommand.Execute(null);
        Assert.False(editor.HasPayments);
        Assert.True(editor.CanRecordPayment);
        Assert.Null(app.Services.Documents.Get(paid.Id)!.Settled);
    });

    [Fact]
    public Task Removing_a_paid_bills_expense_leaves_the_bill_owed() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var undo = LastUndo(app);
        var today = DateOnly.FromDateTime(DateTime.Today);
        var bill = new SupplierBill { Id = "b", Supplier = "xneelo", Date = today, Total = 899m, Created = DateTimeOffset.Now };
        var (paid, expense) = SupplierBills.Pay(bill, today, DateTimeOffset.Now)!.Value;
        app.Store.SavePaidBill(paid, expense);

        new MoneyViewModel(app.Services).Delete(expense);
        Assert.True(SupplierBills.IsOwed(app.Store.GetSupplierBill("b")!));
        undo();
        Assert.False(SupplierBills.IsOwed(app.Store.GetSupplierBill("b")!));
        Assert.Single(app.Store.ListAllEntries());
    });

    [Fact]
    public Task A_draft_given_to_another_client_leaves_the_old_address_behind_however_often_it_saves() => Ui.Run(() =>
    {
        using var app = new TestApp();
        app.Services.Clients.Add("Bosveld Builders");
        var draft = app.Services.Documents.Create(new Document
        {
            Kind = DocumentKind.Invoice, Origin = DocumentOrigin.New, Lines = [new Line { Description = "Site", Quantity = 1, UnitPrice = 100m }],
            Customer = new Customer { Name = "Karoo Coffee", Email = "accounts@karoo.example", City = "Cape Town" },
        });
        var editor = new DocumentEditorViewModel(draft, app.Services, () => { });
        editor.CustomerName = "Bos";
        editor.Keep();
        // Typed back before leaving: their details are still theirs.
        editor.CustomerName = "Karoo Coffee";
        Assert.Equal("Cape Town", editor.Build().Customer.City);

        editor.CustomerName = "Bosveld Builders";
        editor.Keep();
        var saved = app.Services.Documents.Get(draft.Id)!.Document.Customer;
        Assert.Equal(("Bosveld Builders", null, null), (saved.Name, saved.Email, saved.City));
    });

    [Fact]
    public Task Domains_and_hosting_on_recurring_shows_its_page() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var page = new RetainersViewModel(app.Services);
        var window = new Window { Width = 1100, Height = 800, Content = new RetainersView { DataContext = page } };
        window.Show();
        page.ShowRenewalsCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Single(window.GetVisualDescendants().OfType<DomainsView>());
        Assert.DoesNotContain(window.GetVisualDescendants().OfType<TextBlock>(), t => t.Text?.Contains("ViewModel", StringComparison.Ordinal) == true);
        window.Close();
    });

    [Fact] // B14
    public Task A_maybe_left_unticked_is_offered_again_and_one_unticked_by_hand_isnt() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        await IssuedInvoice(app);
        var file = Path.Combine(Path.GetTempPath(), $"ignis bank {Guid.NewGuid():N}.csv");
        var on = DateTime.Today.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        await File.WriteAllTextAsync(file, $"Date,Description,Amount\n{on},CREDIT LERATO,450.00\n{on},PARKING,-20.00\n");
        var page = new MoneyViewModel(app.Services);
        await page.StartBankAsync(file);
        Assert.Equal([false, true], page.BankLines.OrderByDescending(l => l.Line.Amount).Select(l => l.Include));
        page.BankLines.Single(l => l.Include).Include = false;
        page.AddBankLinesCommand.Execute(null);

        await page.StartBankAsync(file);
        Assert.Equal("CREDIT LERATO", Assert.Single(page.BankLines).Description);
        File.Delete(file);
    });

    [Fact] // B24
    public Task Changing_a_retainer_keeps_a_pause_made_meanwhile() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var retainer = app.Store.SaveRetainer(new Retainer
        {
            Id = Retainer.NewId(), ClientName = "Karoo Coffee Roasters", Title = "Hosting", Lines = [new Line { Description = "Hosting", Quantity = 1, UnitPrice = 450m }],
            Starts = new DateOnly(2026, 1, 1), DayOfMonth = 1, Created = DateTimeOffset.UtcNow,
        });
        var editor = new RetainerEditorViewModel(retainer, app.Services, _ => { });
        app.Store.SaveRetainer(retainer with { Paused = true });
        editor.RetainerTitle = "Hosting and care";
        editor.SaveCommand.Execute(null);
        Assert.Equal(("Hosting and care", true), app.Store.ListRetainers().Single() is var r ? (r.Title, r.Paused) : default);
    });

    [Fact] // B31
    public Task A_receipt_goes_onto_the_expense_as_it_is_now() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var spend = app.Store.SaveEntry(new MoneyEntry { Id = MoneyEntry.NewId(), Kind = EntryKind.Expense, Date = DateOnly.FromDateTime(DateTime.Today), Amount = 20m, Party = "Parking", Category = "Other" });
        var file = Path.Combine(Path.GetTempPath(), $"ignis slip {Guid.NewGuid():N}.txt");
        await File.WriteAllTextAsync(file, "slip");
        var page = new MoneyViewModel(app.Services)
        {
            PickReceipt = () =>
            {
                app.Store.SaveEntry(spend with { Category = "Travel" });
                return Task.FromResult<string?>(file);
            },
        };
        await page.AddReceipt(spend);
        var now = app.Store.GetEntry(spend.Id)!;
        Assert.Equal("Travel", now.Category);
        Assert.NotNull(now.Receipt);
        File.Delete(file);
    });

    [Fact] // B29
    public Task What_was_in_the_bank_at_the_start_is_kept_with_the_books() => Ui.Run(() =>
    {
        using var app = new TestApp();
        app.Store.SaveEntry(new MoneyEntry { Id = MoneyEntry.NewId(), Kind = EntryKind.Expense, Date = DateOnly.FromDateTime(DateTime.Today), Amount = 100m, Party = "Parking", Category = "Travel" });
        var books = new BooksViewModel(app.Services, () => null) { Opening = "R 5 000" };
        books.SaveOpeningCommand.Execute(null);
        Assert.Equal(Money.Show(4900m), books.Balances.First(r => r.Name == "Business bank account").Amount);
        Assert.Equal("5000.00", new BooksViewModel(app.Services, () => null).Opening);
        books.Opening = "";
        books.SaveOpeningCommand.Execute(null);
        Assert.Empty(app.Services.Settings.BookOpenings);
    });

    [Fact]
    public void A_deleted_file_goes_to_windows_recycle_bin()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows' own delete.");
        var file = Path.Combine(Path.GetTempPath(), $"ignis delete {Guid.NewGuid():N}.txt");
        File.WriteAllText(file, "to delete");
        Assert.Equal(Webignite.Core.Files.Deleted.InBin, FileOps.Delete([file]));
        Assert.False(File.Exists(file));
    }
}
