using Webignite.Core.Demo;
using Webignite.Core.Documents;
using Webignite.Data;
using Webignite.Desktop.ViewModels;
using Webignite.Xero.Auth;

namespace Webignite.Desktop.Tests;

/// <summary>Demo data: loaded once into an empty folder, kept off everything real, and said on screen.</summary>
public sealed class DemoTests
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.Today);

    [Fact]
    public void The_demo_loads_into_an_empty_folder_and_reads_back()
    {
        using var app = new TestApp();
        var demo = AppServices.ForDemo(app.Store); // shares the test's store, which the test app closes

        Assert.True(DemoLoader.LoadIfEmpty(demo, Today));

        var expected = DemoData.Build(Today);
        Assert.Equal(expected.Clients.Count, app.Store.ListClients().Count);
        Assert.Equal(expected.Documents.Count(d => d.Document.Kind == DocumentKind.Invoice), app.Store.List(DocumentKind.Invoice).Count);
        foreach (var box in new[] { DemoLoader.MailAccountId, DemoLoader.BooksAccountId })
        {
            Assert.Equal(expected.Mail.Count(m => m.Mailbox == box), app.Store.ListMailSummaries(box, "INBOX", 200).Count);
            Assert.Equal(expected.Sent.Count(m => m.Mailbox == box), app.Store.ListMailSummaries(box, "Sent", 200).Count);
        }
        Assert.Equal(2, app.Store.ListMailAccounts().Count);
        // Board columns, notes, retainers and the client folders came in too.
        Assert.Equal(expected.Headings.Count, expected.Projects.Sum(p => demo.Projects.Headings(p.Id).Count));
        Assert.Equal(expected.Retainers.Count, app.Store.ListRetainers().Count);
        Assert.All(expected.Files, f => Assert.True(File.Exists(Path.Combine(demo.Settings.Files.ClientRoot!, f.Folder, f.Name))));
        Assert.Equal(DemoData.MailGroups.Count, demo.Settings.MailCategories.Count);
        var spends = app.Store.ListEntries(Today.AddDays(-40), Today).Where(e => e.Kind == Core.Finance.EntryKind.Expense).ToList();
        // Plus the receipt the demo's morning sweep kept from mail (The Ivy's).
        Assert.Equal(expected.Spends.Count(s => s.HasReceipt && s.Entry.Date >= Today.AddDays(-40)) + demo.Settings.Morning.Kept.Count, spends.Count(e => e.Receipt is not null));
        Assert.All(spends.Where(e => e.Receipt is not null), e => Assert.True(File.Exists(demo.Receipts.PathOf(e))));
    }

    [Fact]
    public void The_demo_is_loaded_only_once_and_never_into_real_data()
    {
        using var app = new TestApp();
        var demo = AppServices.ForDemo(app.Store); // shares the test's store, which the test app closes

        Assert.False(DemoLoader.LoadIfEmpty(app.Services, Today));
        Assert.True(DemoLoader.LoadIfEmpty(demo, Today));
        Assert.False(DemoLoader.LoadIfEmpty(demo, Today));
        Assert.Equal(DemoData.Build(Today).Clients.Count, app.Store.ListClients().Count);
    }

    [Fact]
    public async Task On_demo_data_nothing_real_is_reached()
    {
        using var app = new TestApp();
        var demo = AppServices.ForDemo(app.Store); // shares the test's store, which the test app closes
        demo.Settings.Xero = new XeroSettings { ClientId = "abc", TenantId = "t1", TenantName = "A real organisation" };
        demo.TokenStore.WriteRefreshToken("refresh");

        Assert.IsType<MemoryTokenStore>(demo.TokenStore);
        Assert.IsType<MemorySecretStore>(demo.Secrets);
        Assert.Null(demo.XeroApi);
        Assert.False(demo.MaySync);
        Assert.Equal("Demo data isn't backed up.", (await demo.TryBackUpAsync(now: true)).Skipped);
    }

    [Fact]
    public Task The_banner_shows_only_on_demo_data() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var demo = AppServices.ForDemo(app.Store); // shares the test's store, which the test app closes

        Assert.False(new MainViewModel(app.Services).IsDemo);
        Assert.True(new MainViewModel(demo).IsDemo);
    });

    [Fact]
    public Task Settings_switches_between_the_demo_and_the_real_data() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var demo = AppServices.ForDemo(app.Store); // shares the test's store, which the test app closes
        bool? asked = null;
        var real = new SettingsViewModel(app.Services);
        real.Demo.Switched = on => asked = on;

        Assert.Equal("Show demo data", real.Demo.SwitchText);
        real.Demo.SwitchCommand.Execute(null);
        Assert.True(asked);
        Assert.Equal("Back to my own data", new SettingsViewModel(demo).Demo.SwitchText);
        real.Dispose();
    });

    [Fact]
    public void A_folder_set_for_tests_never_opens_on_the_demo()
    {
        using var app = new TestApp();
        DataPaths.UseDemo(true);

        Assert.False(DataPaths.IsDemo());
        Assert.Equal(DataPaths.Home(), DataPaths.Root());
        DataPaths.UseDemo(false);
    }
}
