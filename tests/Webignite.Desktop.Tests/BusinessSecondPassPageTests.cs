using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Webignite.Core.Clients;
using Webignite.Core.Documents;
using Webignite.Core.Finance;
using Webignite.Core.People;
using Webignite.Core.Projects;
using Webignite.Core.Renewals;
using Webignite.Core.Retainers;
using Webignite.Core.Time;
using Webignite.Desktop.ViewModels;
using Webignite.Desktop.Views;

namespace Webignite.Desktop.Tests;

/// <summary>The second pass over Business in docs/bug-review.md, as the person met each on the page.</summary>
public sealed class BusinessSecondPassPageTests
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.Today);

    private static void OneCompany(TestApp app, params Company[] companies) => app.Services.Settings.Companies = new CompanySettings { Companies = companies };

    [Fact] // B40, B41
    public Task A_draft_from_a_spreadsheet_adds_up_and_keeps_its_terms_when_its_changed() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var draft = app.Add(DocumentKind.Invoice, "Karoo Coffee", "Hosting", 450m);
        draft = app.Store.Save(draft with { Document = draft.Document with { Origin = DocumentOrigin.Import, Terms = "50% up front", Subtotal = null, Total = 450m } });
        var editor = new DocumentEditorViewModel(draft, app.Services, () => { });
        Assert.True(editor.CanPickDates);
        editor.Lines[0].Price = "500";
        editor.Keep();
        var saved = app.Services.Documents.Get(draft.Id)!.Document;
        Assert.Equal((500m, "50% up front", DocumentOrigin.New), (saved.Total, saved.Terms, saved.Origin));
    });

    [Fact] // B43
    public Task The_time_page_keeps_its_project_when_it_refreshes() => Ui.Run(() =>
    {
        using var app = new TestApp();
        app.Store.SaveClient(new Client { Id = "c", Name = "Karoo Coffee" });
        app.Store.SaveProject(new Project { Id = "p", Name = "New site", ClientId = "c" });
        using var page = new TimeViewModel(app.Services);
        page.ClientChoice = page.ClientChoices.First(c => c.Value?.Id == "c");
        page.ProjectChoice = page.ProjectChoices.First(p => p.Label.Contains("New site", StringComparison.Ordinal));
        page.Refresh();
        Assert.Contains("New site", page.ProjectChoice!.Label, StringComparison.Ordinal);
    });

    [Fact] // B46, B47, B64
    public Task Money_typed_in_goes_to_the_only_company_and_a_picked_date_stays() => Ui.Run(() =>
    {
        using var app = new TestApp();
        OneCompany(app, new Company("za", "Karoo Studio", "blue"));
        using var page = new MoneyViewModel(app.Services);
        var picked = page.InDate!.Value.AddDays(-1);
        page.InDate = picked;
        page.Refresh();
        Assert.Equal(picked, page.InDate);

        page.InAmount = "450";
        page.InFrom = "Karoo Coffee";
        page.AddReceivedCommand.Execute(null);
        Assert.Equal("za", Assert.Single(app.Store.ListAllEntries()).CompanyId);

        page.RecName = "Adobe";
        page.RecAmount = "350";
        page.AddRecurringCommand.Execute(null);
        Assert.Equal("za", Assert.Single(app.Store.ListRecurring()).CompanyId);
    });

    [Fact] // B54
    public Task A_companys_money_is_shown_in_its_own_currency() => Ui.Run(() =>
    {
        using var app = new TestApp();
        OneCompany(app, new Company("us", "Karoo Inc", "blue") { Currency = "USD" });
        app.Store.SaveEntry(new MoneyEntry { Id = "a", Kind = EntryKind.Received, Date = Today, Amount = 200m, CompanyId = "us", Party = "Karoo Coffee" });
        app.Store.SaveEntry(new MoneyEntry { Id = "b", Kind = EntryKind.Received, Date = Today, Amount = 90m, CompanyId = "us", Currency = "ZAR", Party = "Fynbos" });
        using var page = new MoneyViewModel(app.Services);
        Assert.Equal(Money.Show(200m, "USD"), page.Received);
        Assert.Contains(Money.Show(90m, "ZAR"), page.MissingReceipts, StringComparison.Ordinal);
        var reports = new ReportsViewModel(app.Services);
        reports.Refresh();
        Assert.Contains(Money.Show(90m, "ZAR"), reports.NotCounted, StringComparison.Ordinal);
    });

    [Fact] // B67
    public Task Pausing_and_paying_go_by_what_is_stored_now() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var retainer = new Retainer { Id = "r", ClientName = "Karoo Coffee", Title = "Hosting", Lines = [new Line { Description = "Hosting", Quantity = 1, UnitPrice = 450m }], DayOfMonth = 1, Starts = Today.AddYears(1) };
        app.Store.SaveRetainer(retainer);
        var retainers = new RetainersViewModel(app.Services);
        app.Store.SaveRetainer(retainer with { Title = "Hosting and care" });
        retainers.SetPaused(retainer, true);
        Assert.Equal(("Hosting and care", true), (app.Store.GetRetainer("r")!.Title, app.Store.GetRetainer("r")!.Paused));

        var bill = new SupplierBill { Id = "b", Supplier = "xneelo", Date = Today, Total = 99m };
        app.Store.SaveSupplierBill(bill);
        using var money = new MoneyViewModel(app.Services);
        app.Store.SaveSupplierBill(bill with { Total = 120m });
        money.PayBill(bill);
        Assert.Equal(120m, Assert.Single(app.Store.ListAllEntries()).Amount);
        money.PayBill(bill);
        Assert.Single(app.Store.ListAllEntries());
        Assert.True(app.Services.UndoLast());
        Assert.Empty(app.Store.ListAllEntries());
        Assert.True(SupplierBills.IsOwed(app.Store.GetSupplierBill("b")!));
    });

    [Fact] // B67
    public Task Undo_of_a_removed_card_leaves_what_changed_since() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var card = new Card("c1", "Business card");
        app.Services.Settings.Cards = new CardSettings { Cards = [card, new Card("c2", "Other")] };
        var page = new CardsViewModel(app.Services);
        page.RemoveCard(card);
        app.Services.Settings.Cards = app.Services.Settings.Cards with { Cards = [.. app.Services.Settings.Cards.Cards, new Card("c3", "New one")] };
        Assert.True(app.Services.UndoLast());
        Assert.Equal(["c1", "c2", "c3"], app.Services.Settings.Cards.Cards.Select(c => c.Id));
    });

    [Fact] // B69
    public Task A_card_statement_can_be_taken_out_again_and_brought_in_once_more() => Ui.Run(() =>
    {
        using var app = new TestApp();
        app.Services.Settings.Cards = new CardSettings { Cards = [new Card("c1", "Business card")] };
        var page = new CardsViewModel(app.Services);
        page.StatementCard = page.CardChoices.First(c => c.Value == "c1");
        var csv = $"Date,Description,Amount\n{Today:yyyy-MM-dd},TAKEALOT,-300.00\n{Today:yyyy-MM-dd},MAKRO,-80.00\n";
        page.BringIn("card.csv", csv);
        Assert.Equal(2, app.Store.ListAllEntries().Count);
        Assert.True(app.Services.UndoLast());
        Assert.Empty(app.Store.ListAllEntries());
        Assert.Empty(app.Services.Settings.CardStatements);
        page.BringIn("card.csv", csv);
        Assert.Equal(2, app.Store.ListAllEntries().Count);
    });

    [Fact] // B73
    public Task Credit_is_paid_back_from_the_company_it_is_with() => Ui.Run(() =>
    {
        using var app = new TestApp();
        OneCompany(app, new Company("za", "Karoo Studio", "blue"), new Company("us", "Karoo Inc", "green") { Currency = "USD" });
        var client = new Client { Id = "c", Name = "Karoo Coffee" };
        app.Store.SaveClient(client);
        app.Services.Documents.KeepCredit("Karoo Coffee", 300m, Today, "za", null, DateTimeOffset.Now);
        app.Services.Documents.KeepCredit("Karoo Coffee", 50m, Today, "us", null, DateTimeOffset.Now, "USD");
        var page = new ClientDetailViewModel(client, isNew: false, app.Services, () => { });
        Assert.Equal(2, page.Credits.Count);
        page.Credits.Single(c => c.Text.Contains("Karoo Inc", StringComparison.Ordinal)).RefundCommand.Execute(null);
        page.RefundCommand.Execute(null);
        Assert.Equal((0m, 300m), (app.Services.Documents.CreditHeld("Karoo Coffee", "us", "USD"), app.Services.Documents.CreditHeld("Karoo Coffee", "za")));
        Assert.Single(page.Credits);
    });

    [Fact] // B74
    public Task A_retainer_that_ended_is_started_again_by_clearing_its_end() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var ended = new Retainer { Id = "r", ClientName = "Karoo Coffee", Title = "Hosting", Lines = [new Line { Description = "Hosting", Quantity = 1, UnitPrice = 450m }], DayOfMonth = 1, Starts = Today.AddYears(-1), Ends = Today.AddMonths(-3) };
        app.Store.SaveRetainer(ended);
        var editor = new RetainerEditorViewModel(ended, app.Services, _ => { });
        Assert.NotNull(editor.Ends);
        editor.Ends = null;
        editor.SaveCommand.Execute(null);
        var on = app.Store.GetRetainer("r")!;
        Assert.Null(on.Ends);
        Assert.Equal(new DateOnly(Today.Year, Today.Month, 1), on.Starts);
    });

    [Fact] // B78
    public Task A_half_filled_renewal_keeps_its_page() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var page = new RenewalsViewModel(app.Services);
        Assert.False(page.HoldsWork);
        page.Kind = RenewalsViewModel.Kinds.First(k => k.Value == RenewalKind.Mot);
        Assert.False(page.HoldsWork);
        page.Provider = "City of Cape Town";
        Assert.True(page.HoldsWork);
        Assert.Contains("isn't saved", page.Unsaved(), StringComparison.Ordinal);
    });

    [Fact] // B80
    public Task Removing_time_on_an_invoice_says_so() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var invoice = app.Add(DocumentKind.Invoice, "Karoo Coffee", "Hours", 450m);
        app.Store.SaveTime(new TimeEntry { Id = "t", Date = Today, Minutes = 60, InvoiceId = invoice.Id });
        using var page = new TimeViewModel(app.Services);
        page.Delete(app.Store.ListTime(Today, Today).Single());
        Assert.Contains("a draft invoice for Karoo Coffee", page.Message, StringComparison.Ordinal);
    });

    [Fact] // B83
    public Task A_month_in_reports_opens_with_enter() => Ui.Run(() =>
    {
        using var app = new TestApp();
        app.Store.SaveEntry(new MoneyEntry { Id = "a", Kind = EntryKind.Received, Date = Today, Amount = 200m, Party = "Karoo Coffee" });
        var opened = 0;
        var reports = new ReportsViewModel(app.Services, _ => opened++);
        reports.Refresh();
        var window = new Window { Content = new ReportsView { DataContext = reports }, Width = 1000, Height = 800 };
        window.Show();
        var month = window.GetVisualDescendants().OfType<Border>().First(b => b.Focusable && b.DataContext is MonthRowViewModel);
        month.Focus();
        month.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
        Assert.Equal(1, opened);
        window.Close();
    });
}
