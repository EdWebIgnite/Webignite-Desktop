using Webignite.Core.Clients;
using Webignite.Core.Documents;
using Webignite.Core.Finance;
using Webignite.Core.People;
using Webignite.Core.Projects;
using Webignite.Core.Renewals;
using Webignite.Core.Retainers;
using Webignite.Core.Time;
using Webignite.Core.Xero;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Tests;

/// <summary>The third pass over Business in docs/bug-review.md, as the person met each on the page.</summary>
public sealed class BusinessThirdPassPageTests
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.Today);

    private static ClientDetailViewModel ClientPage(TestApp app, Client client)
    {
        app.Store.SaveClient(client);
        return new ClientDetailViewModel(client, isNew: false, app.Services, () => { });
    }

    [Fact] // B91
    public Task Who_the_timer_is_for_can_be_picked_while_it_runs() => Ui.Run(() =>
    {
        using var app = new TestApp();
        app.Store.SaveClient(new Client { Id = "c", Name = "Karoo Coffee" });
        app.Store.SaveClient(new Client { Id = "f", Name = "Fynbos Physio" });
        app.Store.SaveProject(new Project { Id = "p", Name = "New site", ClientId = "c" });
        using var page = new TimeViewModel(app.Services);
        page.StartCommand.Execute(null);
        page.ClientChoice = page.ClientChoices.First(c => c.Value?.Id == "c");
        page.ProjectChoice = page.ProjectChoices.First(p => p.Project?.Id == "p");
        Assert.Equal(("c", "p"), (app.Services.Timer.Running!.ClientId, app.Services.Timer.Running.ProjectId));
        page.Refresh();
        Assert.Equal(("c", "p"), (app.Services.Timer.Running!.ClientId, app.Services.Timer.Running.ProjectId));

        // Time typed in by hand for someone else isn't the timer's, and closing that shows who the timer is for again.
        page.ToggleByHandCommand.Execute(null);
        page.ClientChoice = page.ClientChoices.First(c => c.Value?.Id == "f");
        Assert.Equal("c", app.Services.Timer.Running!.ClientId);
        page.ToggleByHandCommand.Execute(null);
        Assert.Equal(("c", "p"), (page.ClientChoice?.Value?.Id, page.ProjectChoice?.Project?.Id));

        // Opened again, the page says who it is for.
        using var again = new TimeViewModel(app.Services);
        Assert.Equal(("c", "p"), (again.ClientChoice?.Value?.Id, again.ProjectChoice?.Project?.Id));
        Assert.Equal("c", app.Services.Timer.Running!.ClientId);

        // One started elsewhere is shown for who that is, not for who was picked here.
        app.Services.Timer.Stop();
        app.Services.Timer.Start(new RunningTimer { Started = DateTimeOffset.Now.AddMinutes(1), ClientId = "f" });
        Assert.Equal(("f", "f"), (page.ClientChoice?.Value?.Id, app.Services.Timer.Running!.ClientId));
        app.Services.Timer.Stop();
    });

    [Fact] // B92
    public Task Changing_the_people_keeps_what_was_typed_about_the_client() => Ui.Run(() =>
    {
        using var app = new TestApp();
        app.Services.Contacts.Save(new Person { Id = "p", Name = "Thandi Mokoena", ClientId = "c" });
        var page = ClientPage(app, new Client { Id = "c", Name = "Karoo Coffee" });
        page.EditDetailsCommand.Execute(null);
        page.Website = "karoocoffee.co.za";
        page.MakeMain(app.Services.Contacts.Get("p")!);
        Assert.Equal("karoocoffee.co.za", page.Website);
        var stored = app.Services.Clients.Get("c")!;
        Assert.Equal(("karoocoffee.co.za", "p"), (stored.Website, stored.MainContactId));
    });

    [Fact] // B93
    public Task A_login_being_typed_is_kept_on_leaving_and_when_another_is_opened() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var page = ClientPage(app, new Client { Id = "c", Name = "Karoo Coffee" });
        page.AddLoginCommand.Execute(null);
        page.LoginSite = "WordPress";
        page.LoginAddress = "karoocoffee.co.za/wp-admin";
        page.LoginUser = "eddie";
        page.AddLoginCommand.Execute(null);
        Assert.Equal("eddie", Assert.Single(app.Services.Clients.Logins("c")).UserName);

        // One with nothing typed in it just closes.
        Assert.True(page.Leave());
        Assert.False(page.EditingLogin);
        Assert.Single(app.Services.Clients.Logins("c"));

        // One that can't be saved yet stays open, saying why.
        page.AddLoginCommand.Execute(null);
        page.LoginUser = "sam";
        Assert.False(page.Leave());
        Assert.True(page.EditingLogin && page.HasLoginProblems);
    });

    [Fact] // B110
    public Task A_cleared_checklist_comes_back_with_undo() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var page = ClientPage(app, new Client { Id = "c", Name = "Karoo Coffee" });
        page.StartOnboardingCommand.Execute(null);
        var items = app.Services.Clients.Get("c")!.Onboarding;
        Assert.NotEmpty(items);
        page.RemoveOnboardingItem(items[0].Name);
        Assert.Equal(items.Count - 1, app.Services.Clients.Get("c")!.Onboarding.Count);
        Assert.True(app.Services.UndoLast());
        page.ClearOnboardingCommand.Execute(null);
        Assert.Empty(app.Services.Clients.Get("c")!.Onboarding);
        Assert.True(app.Services.UndoLast());
        Assert.Equal(items, app.Services.Clients.Get("c")!.Onboarding);
    });

    [Fact] // B98, B113
    public Task A_renewal_keeps_how_often_it_repeats_and_that_it_has_no_reminders() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var renewal = new Renewal { Id = "r", Name = "Office lease", Kind = RenewalKind.Contract, RenewsOn = Today.AddDays(40), PeriodMonths = 18, RemindDays = [] };
        app.Store.SaveRenewal(renewal);
        var page = new RenewalsViewModel(app.Services);
        page.Edit(renewal);
        Assert.Equal(18, page.Repeat.Value);
        page.Name = "Shop lease";
        page.SaveCommand.Execute(null);
        var saved = app.Store.ListRenewals().Single();
        Assert.Equal(("Shop lease", 18), (saved.Name, saved.PeriodMonths));
        Assert.Empty(saved.RemindDays!);

        var domain = new Renewal { Id = "d", Name = "karoocoffee.co.za", RenewsOn = Today.AddDays(40), PeriodMonths = 36 };
        app.Store.SaveRenewal(domain);
        var domains = new DomainsViewModel(app.Services);
        domains.Edit(domain);
        Assert.Equal(36, domains.FormPeriod!.Months);
        domains.SaveFormCommand.Execute(null);
        Assert.Equal(36, app.Store.ListRenewals().Single(r => r.Id == "d").PeriodMonths);
    });

    [Fact] // B99
    public Task Retainers_count_towards_the_company_that_bills_them() => Ui.Run(() =>
    {
        using var app = new TestApp();
        app.Services.Settings.Companies = new CompanySettings { Companies = [new Company("za", "Karoo Studio", "blue") { Currency = "ZAR" }, new Company("us", "Karoo Inc", "green") { Currency = "USD" }] };
        var quote = app.Add(DocumentKind.Quote, "Karoo Coffee", "Website", 100m);
        app.Store.Save(quote with { Document = quote.Document with { CompanyId = "us" } });
        app.Store.SaveRetainer(new Retainer
        {
            Id = "r", ClientName = "Karoo Coffee", Title = "Hosting", DayOfMonth = 28, Starts = Today.AddMonths(-2),
            Lines = [new Line { Description = "Hosting", Quantity = 1, UnitPrice = 450m }],
        });
        using var page = new MoneyViewModel(app.Services);
        page.Refresh();
        Assert.DoesNotContain(page.ExpectedItems, i => i.Amount == Money.Show(450m, "ZAR"));
        page.Companies.Picked = page.Companies.Choices.First(c => c.Label == "Karoo Inc");
        Assert.Contains(page.ExpectedItems, i => i.Amount == Money.Show(450m, "USD"));
    });

    [Fact] // B112
    public Task A_payment_isnt_offered_on_a_Xero_invoice_once_Xero_is_off() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var stored = app.Add(DocumentKind.Invoice, "Karoo Coffee", "Hosting", 450m, DocumentStatus.InXero);
        stored = app.Store.Save(stored with { Xero = new() { Id = "inv1", Number = "INV-0111", State = XeroWriteState.Verified, Status = "AUTHORISED", AmountDue = 450m } });
        Assert.True(new DocumentRow(stored, Today).CanRecordPayment);
        Assert.False(new DocumentRow(stored, Today) { UsesXero = false }.CanRecordPayment);
    });
}
