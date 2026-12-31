using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Webignite.Core.Clients;
using Webignite.Core.Documents;
using Webignite.Core.Phone;
using Webignite.Core.Projects;
using Webignite.Core.Tasks;
using Webignite.Data;
using Webignite.Phone.ViewModels;
using Webignite.Services;

namespace Webignite.Phone.Tests;

/// <summary>
/// The phone's sign-in ending, by the person in Settings or by the sync server (Sign out other PCs, a new password, 90
/// days): what goes from the phone, what is kept, and what the person is told. Against the real sync server, in memory.
/// </summary>
public sealed class PhoneSignedOutTests : IAsyncDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("ignis-phone-signed-out-").FullName;
    private readonly WebApplicationFactory<Program> server;
    private readonly LocalStore pcStore;
    private readonly AccountClient pc;
    private readonly SyncService pcSync;
    private readonly StandInPhone phone = new();
    private readonly PhoneShell shell;
    private readonly SlowLine slow;
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.Now);

    public PhoneSignedOutTests()
    {
        server = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Testing");
            b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Webignite:Database"] = Path.Combine(folder, "server.db"),
                ["Webignite:SignInPerMinute"] = "1000",
            }));
        });
        pcStore = new LocalStore(Path.Combine(folder, "pc.db"), new Vault(RandomNumberGenerator.GetBytes(32)));
        pcStore.SetSetting("team", ProjectRules.Ensure(new TeamSettings(), "Eddie"));
        pc = new AccountClient(pcStore, new MemorySecretStore(), server.Server.CreateHandler());
        Assert.Null(pc.UseServer("http://localhost"));
        pcSync = new SyncService(pcStore, pc);
        slow = new SlowLine(server.Server.CreateHandler());
        shell = new PhoneShell(new PhoneServices(phone, syncHandler: slow) { FetchReleases = _ => Task.FromResult("[]") })
        {
            // Nothing goes by itself: each test says when.
            Wait = (_, cancel) => Task.Delay(Timeout.Infinite, cancel),
        };
    }

    public async ValueTask DisposeAsync()
    {
        await shell.DisposeAsync();
        pcSync.Dispose();
        pc.Dispose();
        pcStore.Dispose();
        await server.DisposeAsync();
        phone.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(folder, recursive: true);
    }

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private PhoneServices Services => shell.Services;

    [Fact]
    public async Task Signing_out_breaks_off_a_sync_that_hangs_rather_than_waiting_minutes_for_it()
    {
        await SignIn();
        slow.Hangs = true;
        var hanging = Services.SyncBusinessAsync(Cancel);
        await Until(() => slow.Asked);

        await new SettingsViewModel(shell).ConfirmSignOutCommand.ExecuteAsync(null).WaitAsync(TimeSpan.FromSeconds(10), Cancel);

        Assert.False(Services.Account.IsSignedIn);
        // Whoever asked for that sync is told it was skipped, not that something went wrong.
        Assert.True((await hanging).Skipped);
        // The person signed out themselves: nothing says the server did it.
        Assert.Null(Services.SignedOut);
    }

    [Fact]
    public async Task My_other_pcs_copy_which_this_phone_cant_open_never_takes_the_place_of_the_one_it_can()
    {
        await SignIn();
        Assert.Equal("Phone the bank", Assert.Single(Services.MyWork()!.Lines).Title);

        // A second PC on the same account, that has put Ignis on a phone too: it has a key of its own.
        using var store = new LocalStore(Path.Combine(folder, "laptop.db"), new Vault(RandomNumberGenerator.GetBytes(32)));
        using var laptop = new AccountClient(store, new MemorySecretStore(), server.Server.CreateHandler());
        Assert.Null(laptop.UseServer("http://localhost"));
        Assert.True((await laptop.SignInAsync("eddie@webignite.co.za", "karoo rooibos sunrise", cancel: Cancel)).Worked);
        using var sync = new SyncService(store, laptop);
        // The second time everything the workspace has is here, so the copy it sends is a whole one.
        Assert.True((await sync.SyncAsync(Cancel)).Worked);
        Assert.True((await laptop.PairPhoneAsync(Cancel)).Worked);
        store.SaveTask(new TaskItem { Id = "laptop", Title = "Only on the laptop", Due = Today });
        sync.SendMyWorkToPhone();
        Assert.True((await sync.SyncAsync(Cancel)).Worked);

        Assert.True((await Services.SyncBusinessAsync(Cancel)).Worked);
        Assert.Contains(Services.MyWork()!.Lines, l => l.Title == "Phone the bank");
    }

    [Fact]
    public async Task A_first_bringing_over_that_fails_says_so_and_try_again_brings_it()
    {
        await SignIn();
        var welcome = new WelcomeViewModel(shell);
        slow.Breaks = true;
        await shell.BringOverAsync();
        Assert.True(welcome.BringFailed);
        Assert.Equal("Try again", welcome.LookText);
        Assert.Equal("Try again", shell.Note?.ActionText);

        slow.Breaks = false;
        await welcome.LookCommand.ExecuteAsync(null);
        Assert.False(welcome.BringFailed);
        Assert.False(welcome.IsBringing);
        Assert.Equal("Look again", welcome.LookText);
        welcome.Closed();
    }

    [Fact]
    public async Task Settings_says_when_android_keeps_notifications_back_and_opens_the_page_to_turn_them_on()
    {
        shell.Start();
        var settings = new SettingsViewModel(shell);
        Assert.False(settings.NotificationsOff);

        phone.CanNotify = false;
        var said = new List<string?>();
        settings.PropertyChanged += (_, e) => said.Add(e.PropertyName);
        await settings.ShownAsync();
        Assert.True(settings.NotificationsOff);
        settings.OpenNotificationSettingsCommand.Execute(null);
        Assert.Equal(1, phone.NotificationSettingsOpened);

        // Let through there and back again: the warning goes by itself.
        phone.CanNotify = true;
        said.Clear();
        await settings.CameBackAsync();
        Assert.False(settings.NotificationsOff);
        Assert.Contains(nameof(settings.NotificationsOff), said);
    }

    // The sync server with a line that can be made to hang on a pull, as a poor one does.
    private sealed class SlowLine(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        public bool Hangs { get; set; }
        public bool Asked { get; private set; }

        /// <summary>No signal: nothing reaches the server.</summary>
        public bool Breaks { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            if (Breaks)
                throw new HttpRequestException("No signal.");
            if (Hangs && request.RequestUri!.AbsolutePath.EndsWith("/pull", StringComparison.Ordinal))
            {
                Asked = true;
                await Task.Delay(Timeout.Infinite, cancel);
            }
            return await base.SendAsync(request, cancel);
        }
    }

    private static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 3000 && !done(); i++)
            await Task.Delay(10, Cancel);
        Assert.True(done());
    }

    /// <summary>The PC has a client, an invoice, a task and the business's own settings; the phone is signed in from it and has them.</summary>
    private async Task SignIn()
    {
        Assert.True((await pc.SignUpAsync("eddie@webignite.co.za", "karoo rooibos sunrise", "Webignite", null, Cancel)).Worked);
        pcStore.SaveClient(new Client { Id = "karoo", Name = "Karoo Coffee Roasters" });
        pcStore.Save(Invoice("From the PC"));
        pcStore.SaveTask(new TaskItem { Id = "bank", Title = "Phone the bank", Due = Today });
        pcStore.SetSetting("documents", new DocumentSettings { InvoiceDueDays = 9 });
        pcStore.SetSetting("price-list", new List<PriceEntry> { new() { Id = PriceEntry.NewId(), Name = "Website care" } });
        shell.Start();
        await SignInAgain();
        pcSync.SendMyWorkToPhone();
        Assert.True((await pcSync.SyncAsync(Cancel)).Worked);
        Assert.True((await Services.SyncBusinessAsync(Cancel)).Worked);
        Assert.Single(Services.Store.ListClients());
        Assert.NotNull(Services.Store.GetSetting<JsonElement?>("price-list"));
        Assert.Equal(9, Services.Billing.Settings.InvoiceDueDays);
    }

    private async Task SignInAgain()
    {
        var code = (await pc.PairPhoneAsync(Cancel)).Value!;
        var (handover, _) = PhoneSignIn.Open(code.Payload, code.Code, DateTimeOffset.UtcNow);
        var reply = await Services.Account.SignInFromPcAsync(handover! with { ServerAddress = "http://localhost" }, phone.DeviceName, Cancel);
        Assert.True(reply.Worked);
        Services.SignedInTo(reply.Value!.Workspace.Id);
        shell.SignInChanged();
    }

    private static StoredDocument Invoice(string customer) => new()
    {
        Id = StoredDocument.NewId(),
        Status = DocumentStatus.Draft,
        Document = new Document
        {
            Kind = DocumentKind.Invoice,
            Origin = DocumentOrigin.New,
            Customer = new Customer { Name = customer },
            Date = Today,
            Lines = [new Line { Description = "Website care", Quantity = 1, UnitPrice = 950m }],
            Subtotal = 950m,
            Total = 950m,
        },
    };

    private void NothingOfTheBusinessIsLeft()
    {
        Assert.Empty(Services.Store.ListClients());
        Assert.Null(Services.Store.GetSetting<JsonElement?>("my-work"));
        // The business's own settings, who is who and where the sync was up to went too.
        Assert.Null(Services.Store.GetSetting<JsonElement?>("documents"));
        Assert.Null(Services.Store.GetSetting<JsonElement?>("price-list"));
        Assert.Null(Services.Store.GetSetting<JsonElement?>(Webignite.Core.Sync.SharedSettings.StampsName));
        Assert.Null(Services.Store.GetSetting<JsonElement?>("team"));
        Assert.Equal("", Services.Sync.State.WorkspaceId);
        Assert.Null(Services.Sync.State.Me);
        Assert.Null(Services.Account.PersonalKey);
    }

    [Fact] // S6
    public async Task Signing_out_in_settings_takes_the_business_settings_the_team_and_the_sync_state_off_too()
    {
        await SignIn();
        var settings = new SettingsViewModel(shell);
        shell.Go(settings);
        settings.SignOutCommand.Execute(null);
        await settings.ConfirmSignOutCommand.ExecuteAsync(null);
        Assert.False(Services.Account.IsSignedIn);
        Assert.Empty(Services.Store.List());
        NothingOfTheBusinessIsLeft();
        // Nobody else ended it, so there is nothing more to say.
        Assert.Null(Services.SignedOut);

        // Signed in again, it all comes back.
        await SignInAgain();
        Assert.True((await Services.SyncBusinessAsync(Cancel)).Worked);
        Assert.Single(Services.Store.ListClients());
        Assert.Equal(9, Services.Billing.Settings.InvoiceDueDays);
        Assert.NotNull(Services.MyWork());
    }

    [Fact] // S1
    public async Task Signed_out_by_the_server_the_business_goes_the_screens_close_and_the_phone_says_how_to_sign_in_again()
    {
        await SignIn();
        shell.ShowClientsCommand.Execute(null);
        var clients = Assert.IsType<ClientsViewModel>(shell.Current);
        await clients.Reading;
        Assert.True(shell.ShowsTabs);

        // On the PC: Sign out other PCs, as for a phone that was lost.
        Assert.True((await pc.SignOutOtherPcsAsync(Cancel)).Worked);
        var result = await Services.SyncBusinessAsync(Cancel);
        Assert.False(result.Worked);
        Assert.False(Services.Account.IsSignedIn);
        Assert.Empty(Services.Store.List());
        NothingOfTheBusinessIsLeft();

        await Until(() => shell.Current is not ClientsViewModel);
        Assert.False(shell.ShowsTabs);
        Assert.IsType<WelcomeViewModel>(shell.Current);
        Assert.StartsWith("This phone was signed out, so clients, billing, your tasks and calendar are off it.", shell.Note!.Text, StringComparison.Ordinal);
        Assert.Contains("Put Ignis on a phone", shell.Note.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("is kept", shell.Note.Text, StringComparison.Ordinal);
        Assert.True(shell.Note.IsProblem);
        Assert.Null(phone.Reminds);

        // Pushed aside by another note, it is said again when Ignis is next opened, until OK.
        shell.Tell("Something else");
        shell.WentAway(DateTimeOffset.Now);
        shell.CameBack(DateTimeOffset.Now);
        Assert.StartsWith("This phone was signed out", shell.Note!.Text, StringComparison.Ordinal);
        await shell.Note.ActCommand.ExecuteAsync(null);
        Assert.Null(shell.Note);
        shell.WentAway(DateTimeOffset.Now);
        shell.CameBack(DateTimeOffset.Now);
        Assert.Null(shell.Note);
        Assert.Null(Services.SignedOut);
    }

    [Fact] // S1
    public async Task Found_out_while_ignis_was_closed_it_is_said_when_ignis_is_opened()
    {
        await SignIn();
        Assert.True((await pc.SignOutOtherPcsAsync(Cancel)).Worked);
        await Services.SyncBusinessAsync(Cancel);
        await Until(() => shell.Note is not null);

        // Ignis opened anew over the same phone.
        var again = new PhoneShell(Services) { Wait = (_, cancel) => Task.Delay(Timeout.Infinite, cancel) };
        again.Start();
        Assert.StartsWith("This phone was signed out", again.Note!.Text, StringComparison.Ordinal);
        Assert.False(again.ShowsTabs);
    }

    [Fact] // S1
    public async Task What_was_changed_here_and_never_sent_is_kept_for_the_same_workspace_only()
    {
        await SignIn();
        // An invoice made here and a task ticked off here, with no signal since.
        var mine = Services.Store.Save(Invoice("Made on the phone"));
        Services.Sync.SendDocument(mine.Id);
        Services.Queue.Add(new PhoneChange { Id = PhoneChange.NewId(), At = DateTimeOffset.UtcNow.AddMinutes(-1), Kind = PhoneChangeKind.TaskDone, Target = "bank", Name = "Phone the bank" });

        Assert.True((await pc.SignOutOtherPcsAsync(Cancel)).Worked);
        await Services.SyncBusinessAsync(Cancel);
        Assert.False(Services.Account.IsSignedIn);
        // Everything that came from the PC is gone; only what was made here stays, out of sight.
        Assert.Equal("Made on the phone", Assert.Single(Services.Store.List()).Document.Customer?.Name);
        Assert.Equal([mine.Id], Services.Sync.DocumentsToSend);
        Assert.Single(Services.Queue.Waiting());
        NothingOfTheBusinessIsLeft();
        await Until(() => shell.Note is not null);
        Assert.EndsWith("What you changed here that hadn't gone yet is kept, and goes once you've signed in again.", shell.Note!.Text, StringComparison.Ordinal);
        Assert.False(shell.ShowsTabs);

        // Told, it is still remembered whose it is.
        await shell.Note.ActCommand.ExecuteAsync(null);
        Assert.True(Services.SignedOut is { KeptUnsent: true, Told: true });

        // Signed in from the PC again, it goes.
        await SignInAgain();
        Assert.Null(Services.SignedOut);
        Services.SendsAll = true;
        Assert.True((await Services.SyncBusinessAsync(Cancel)).Worked);
        Assert.True((await pcSync.SyncAsync(Cancel)).Worked);
        Assert.NotNull(pcStore.Get(mine.Id));
        Assert.Equal("bank", Assert.Single(new PhoneInbox(pcStore).ToDo()).Target);
    }

    [Fact] // S1
    public async Task What_was_kept_never_goes_to_another_workspace()
    {
        await SignIn();
        var mine = Services.Store.Save(Invoice("Made on the phone"));
        Services.Sync.SendDocument(mine.Id);
        Assert.True((await pc.SignOutOtherPcsAsync(Cancel)).Worked);
        await Services.SyncBusinessAsync(Cancel);
        Assert.Single(Services.Store.List());

        Services.SignedInTo("another-workspace");
        Assert.Empty(Services.Store.List());
        Assert.Empty(Services.Sync.DocumentsToSend);
        Assert.Null(Services.SignedOut);
    }

    [Fact]
    public async Task Signed_in_to_another_workspace_the_phone_keeps_the_key_it_was_just_given()
    {
        await SignIn();
        Services.Sync.SendDocument(Services.Store.Save(Invoice("Made on the phone")).Id);
        Assert.True((await pc.SignOutOtherPcsAsync(Cancel)).Worked);
        await Services.SyncBusinessAsync(Cancel);
        Assert.Null(Services.Account.PersonalKey);
        // What was kept is said to be another workspace's than the one signed in to now.
        Services.Store.SetSetting("phone-signed-out", Services.SignedOut! with { WorkspaceId = "the-one-before" });

        await SignInAgain();
        Assert.Empty(Services.Store.List());
        // Without it the phone could open none of the tasks, calendar and mailboxes that come next.
        Assert.NotNull(Services.Account.PersonalKey);
        Assert.True(Services.CanChange);
    }

    [Fact]
    public async Task A_new_task_open_over_the_mail_goes_from_the_screen_when_the_phone_is_signed_out()
    {
        await SignIn();
        shell.Home();
        shell.Go(new TaskEditViewModel(shell) { Name = "Phone the bank" });
        Assert.True((await pc.SignOutOtherPcsAsync(Cancel)).Worked);
        await Services.SyncBusinessAsync(Cancel);
        await Until(() => shell.Note is not null);
        Assert.IsNotType<TaskEditViewModel>(shell.Current);
        Assert.Equal(1, shell.Depth);
    }
}
