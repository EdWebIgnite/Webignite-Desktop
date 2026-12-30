using System.Security.Cryptography;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Webignite.Core.Mail;
using Webignite.Core.Phone;
using Webignite.Core.Projects;
using Webignite.Core.Tasks;
using Webignite.Data;
using Webignite.Phone.ViewModels;
using Webignite.Services;

namespace Webignite.Phone.Tests;

/// <summary>
/// Signing in and out on a real phone's line: the code checked away from the screen, the welcome screen after signing
/// in, a first bringing over that fails, a line that hangs while signing out, smaller pages, a second PC, and what was
/// done to a mailbox on the phone standing against the PC's copy. Against the real sync server, in memory, through a
/// line the tests can cut or hold up.
/// </summary>
public sealed class PhoneSignInFlowTests : IAsyncDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("ignis-phone-flow-").FullName;
    private readonly WebApplicationFactory<Program> server;
    private readonly LocalStore pcStore;
    private readonly MemorySecretStore pcSecrets = new();
    private readonly AccountClient pc;
    private readonly SyncService pcSync;
    private readonly StandInPhone phone = new();
    private readonly Line line;
    private readonly PhoneShell shell;
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.Now);
    private const string Password = "karoo rooibos sunrise";

    public PhoneSignInFlowTests()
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
        pcSync = new SyncService(pcStore, pc) { MailPassword = a => pcSecrets.Read(Webignite.Mail.MailService.SecretName(a)) };
        line = new Line(server.Server.CreateHandler());
        shell = new PhoneShell(new PhoneServices(phone, syncHandler: line) { FetchReleases = _ => Task.FromResult("[]") })
        {
            // Nothing goes by itself: each test says when.
            Wait = (_, cancel) => Task.Delay(Timeout.Infinite, cancel),
        };
    }

    public async ValueTask DisposeAsync()
    {
        line.Free();
        await shell.DisposeAsync();
        pcSync.Dispose();
        pc.Dispose();
        pcStore.Dispose();
        line.Dispose();
        await server.DisposeAsync();
        phone.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(folder, recursive: true);
    }

    /// <summary>The phone's line to the sync server: what was asked, and a way to cut it or hold an answer up.</summary>
    private sealed class Line(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        private readonly List<(string Path, string Body)> asked = [];
        private TaskCompletionSource held = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>Requests to these paths fail as with no signal.</summary>
        public Func<string, bool>? Cut { get; set; }

        /// <summary>Requests to these paths get no answer until <see cref="Free"/>.</summary>
        public Func<string, bool>? Holds { get; set; }

        public IReadOnlyList<(string Path, string Body)> Asked
        {
            get
            {
                lock (asked)
                    return [.. asked];
            }
        }

        public void Free()
        {
            Holds = null;
            var was = held;
            held = new(TaskCreationOptions.RunContinuationsAsynchronously);
            was.TrySetResult();
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            lock (asked)
                asked.Add((path, body));
            if (Cut?.Invoke(path) == true)
                throw new HttpRequestException("No signal");
            var wait = held.Task;
            if (Holds?.Invoke(path) == true)
                await wait.WaitAsync(cancellationToken);
            return await base.SendAsync(request, cancellationToken);
        }
    }

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private PhoneServices Services => shell.Services;

    private static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 3000 && !done(); i++)
            await Task.Delay(10, Cancel);
        Assert.True(done());
    }

    // Nothing listens there, so fetching its folders fails at once and the mailbox is kept all the same.
    private MailAccount OnThePc(string address, string? signature = null)
    {
        var account = pcStore.SaveMailAccount(new MailAccount
            { Id = "pc-" + address, DisplayName = "Webignite", Address = address, ImapHost = "127.0.0.1", ImapPort = 1, SmtpHost = "127.0.0.1", SmtpPort = 1, Signature = signature });
        pcSecrets.Write(Webignite.Mail.MailService.SecretName(account), "karoo-sunrise");
        return account;
    }

    private async Task SignUp() => Assert.True((await pc.SignUpAsync("eddie@webignite.co.za", Password, "Webignite", null, Cancel)).Worked);

    /// <summary>The PC shows its code and sends what is for the phone, as Put Ignis on a phone does.</summary>
    private async Task<PhoneSignInCode> CodeOnThePc()
    {
        var code = (await pc.PairPhoneAsync(Cancel)).Value!;
        pcSync.SendMyWorkToPhone();
        Assert.True((await pcSync.SyncAsync(Cancel)).Worked);
        return code;
    }

    private async Task SignIn()
    {
        await SignUp();
        shell.Start();
        var code = await CodeOnThePc();
        var (handover, _) = PhoneSignIn.Open(code.Payload, code.Code, DateTimeOffset.UtcNow);
        Assert.True((await Services.Account.SignInFromPcAsync(handover! with { ServerAddress = "http://localhost" }, phone.DeviceName, Cancel)).Worked);
        shell.SignInChanged();
        Assert.True((await Services.SyncBusinessAsync(Cancel)).Worked);
    }

    [Fact] // S10
    public async Task The_sign_in_code_is_checked_away_from_the_screen_which_says_it_is_busy_first()
    {
        await SignUp();
        var code = await CodeOnThePc();
        shell.Start();
        var scan = new ScanSignInViewModel(shell);
        shell.Go(scan);
        phone.NextScan = code.Payload;
        await scan.ScanCommand.ExecuteAsync(null);

        // Turning the letters into the key takes a while: the tap comes straight back, with the screen saying so.
        scan.Code = "ABCD-EFGH";
        var going = scan.SignInCommand.ExecuteAsync(null);
        Assert.False(going.IsCompleted);
        Assert.True(scan.IsBusy);
        Assert.Equal("Checking the code…", scan.Message);
        Assert.False(scan.MessageIsProblem);
        await going;
        Assert.False(scan.IsBusy);
        Assert.Contains("doesn't fit", scan.Message, StringComparison.Ordinal);
        Assert.True(scan.MessageIsProblem);
        Assert.False(Services.Account.IsSignedIn);
    }

    [Fact] // S10
    public async Task A_mailboxs_code_is_checked_away_from_the_screen_too()
    {
        var made = MailboxTransfer.Make(new MailAccount { Id = "m", DisplayName = "Eddie", Address = "eddie@webignite.example", ImapHost = "127.0.0.1", ImapPort = 1, SmtpHost = "127.0.0.1", SmtpPort = 1 },
            "karoo-sunrise", DateTimeOffset.Now);
        shell.Start();
        var scan = new ScanMailboxViewModel(shell);
        shell.Go(scan);
        phone.NextScan = made.Payload;
        await scan.ScanCommand.ExecuteAsync(null);

        scan.Code = "ABCD-EFGH";
        var going = scan.AddCommand.ExecuteAsync(null);
        Assert.False(going.IsCompleted);
        Assert.True(scan.IsBusy);
        Assert.Equal("Checking the code…", scan.Message);
        await going;
        Assert.False(scan.IsBusy);
        Assert.Contains("doesn't fit", scan.Message, StringComparison.Ordinal);
        Assert.Empty(Services.Store.ListMailAccounts());
    }

    [Fact] // S9
    public async Task Signed_in_from_welcome_the_sign_in_card_goes_and_a_first_bringing_over_that_fails_says_so_with_try_again()
    {
        await SignUp();
        OnThePc("info@webignite.co.za");
        var code = await CodeOnThePc();
        shell.Start();
        var welcome = Assert.IsType<WelcomeViewModel>(shell.Current);
        Assert.False(welcome.IsSignedIn);
        Assert.Equal("", welcome.SignedInText);
        var said = new List<string?>();
        welcome.PropertyChanged += (_, e) => said.Add(e.PropertyName);

        welcome.SignInCommand.Execute(null);
        var scan = Assert.IsType<ScanSignInViewModel>(shell.Current);
        phone.NextScan = code.Payload;
        await scan.ScanCommand.ExecuteAsync(null);
        scan.Code = code.Code;
        // Signed in, and then the signal goes before anything has come over.
        line.Cut = path => path.EndsWith("/sync/pull", StringComparison.Ordinal);
        await scan.SignInCommand.ExecuteAsync(null);
        Assert.True(Services.Account.IsSignedIn);

        // Back on the welcome screen, which is kept as it was drawn: it is told that it's signed in now.
        Assert.Same(welcome, shell.Current);
        Assert.True(welcome.IsSignedIn);
        Assert.Contains(nameof(WelcomeViewModel.IsSignedIn), said);

        await Until(() => shell.BringOverProblem.Length > 0 && !shell.BringingOver);
        Assert.Equal(AccountClient.CouldNotReach + " Nothing has come over from the PC yet.", shell.Note!.Text);
        Assert.True(shell.Note.IsProblem);
        Assert.Equal("Try again", shell.Note.ActionText);
        Assert.True(welcome.BringFailed);
        Assert.Equal(AccountClient.CouldNotReach + " Nothing has come over from the PC yet.", welcome.SignedInText);
        Assert.Equal("Try again", welcome.LookText);
        Assert.True(welcome.CanLook);
        Assert.Empty(Services.Store.ListMailAccounts());

        // With the signal back, Try again brings the PC's mailbox, and the inbox takes the welcome screen's place.
        line.Cut = null;
        await shell.Note.ActCommand.ExecuteAsync(null);
        Assert.Equal("", shell.BringOverProblem);
        await Until(() => shell.Current is MailListViewModel);
        Assert.Equal("info@webignite.co.za", Assert.Single(Services.Store.ListMailAccounts()).Address);
        Assert.True(shell.ShowsTabs);
    }

    [Fact] // S9
    public async Task While_the_pcs_things_come_over_welcome_says_so_and_a_mailbox_that_comes_later_shows_its_inbox()
    {
        await SignUp();
        var code = await CodeOnThePc();
        shell.Start();
        var welcome = Assert.IsType<WelcomeViewModel>(shell.Current);
        var (handover, _) = PhoneSignIn.Open(code.Payload, code.Code, DateTimeOffset.UtcNow);
        Assert.True((await Services.Account.SignInFromPcAsync(handover! with { ServerAddress = "http://localhost" }, phone.DeviceName, Cancel)).Worked);
        shell.SignInChanged();

        line.Holds = path => path.EndsWith("/sync/pull", StringComparison.Ordinal);
        var bringing = shell.BringOverAsync();
        Assert.True(shell.BringingOver);
        Assert.True(welcome.IsBringing);
        Assert.False(welcome.CanLook);
        Assert.Equal("Bringing your mailboxes, clients, quotes and invoices over from the PC…", welcome.SignedInText);
        line.Free();
        await bringing;
        Assert.False(welcome.IsBringing);
        Assert.False(welcome.BringFailed);
        Assert.Equal("Look again", welcome.LookText);
        Assert.StartsWith("The mailboxes on your PC come over by themselves", welcome.SignedInText, StringComparison.Ordinal);
        // No mailbox on the PC yet, so the welcome screen stays.
        Assert.Same(welcome, shell.Current);

        // One added on the PC comes with a later sync, whoever asked for it: the inbox shows without a tap.
        OnThePc("info@webignite.co.za");
        Assert.True((await pcSync.SyncAsync(Cancel)).Worked);
        Assert.True((await Services.SyncBusinessAsync(Cancel)).Worked);
        await Until(() => shell.Current is MailListViewModel);
    }

    [Fact] // S13
    public async Task Sign_out_says_it_is_sending_what_was_changed_and_signs_out_here_without_waiting_for_the_server()
    {
        pcStore.SaveTask(new TaskItem { Id = "bank", Title = "Phone the bank", Due = Today });
        await SignIn();
        Services.Queue.Add(new PhoneChange { Id = PhoneChange.NewId(), At = DateTimeOffset.UtcNow.AddMinutes(-1), Kind = PhoneChangeKind.TaskDone, Target = "bank", Name = "Phone the bank" });
        var settings = new SettingsViewModel(shell);
        shell.Go(settings);
        settings.SignOutCommand.Execute(null);
        Assert.False(settings.CanAskToSignOut);

        // A slow line: what was changed here goes first, and the screen says that is what it's doing.
        line.Holds = path => path.EndsWith("/sync/pull", StringComparison.Ordinal);
        var going = settings.ConfirmSignOutCommand.ExecuteAsync(null);
        Assert.True(settings.IsSigningOut);
        Assert.Equal("Sending what you changed here first…", settings.SigningOutNote);
        Assert.False(settings.AskingToSignOut);
        Assert.False(settings.CanAskToSignOut);
        Assert.True(Services.Account.IsSignedIn);

        // Sent. The server's answer to the sign-out itself never comes, and the phone is signed out all the same.
        line.Free();
        line.Holds = path => path.EndsWith("/sessions/current", StringComparison.Ordinal);
        await going.WaitAsync(TimeSpan.FromSeconds(30), Cancel);
        Assert.False(settings.IsSigningOut);
        Assert.Equal("", settings.SigningOutNote);
        Assert.False(settings.IsSignedIn);
        Assert.False(Services.Account.IsSignedIn);
        Assert.False(Services.Account.HasWorkspaceKey);
        Assert.Empty(Services.Queue.Waiting());
        Assert.StartsWith("Signed out on this phone.", shell.Note!.Text, StringComparison.Ordinal);
        // The change reached the PC before that.
        Assert.True((await pcSync.SyncAsync(Cancel)).Worked);
        Assert.Equal("bank", Assert.Single(new PhoneInbox(pcStore).ToDo()).Target);

        // The server is told all the same, with the sign-in the phone held a moment before.
        await Until(() => line.Asked.Any(a => a.Path.EndsWith("/sessions/current", StringComparison.Ordinal)));
    }

    [Fact] // S13
    public async Task With_nothing_to_send_and_no_signal_sign_out_is_done_at_once()
    {
        await SignIn();
        var settings = new SettingsViewModel(shell);
        shell.Go(settings);
        settings.SignOutCommand.Execute(null);
        line.Holds = _ => true;
        await settings.ConfirmSignOutCommand.ExecuteAsync(null).WaitAsync(TimeSpan.FromSeconds(30), Cancel);
        Assert.False(Services.Account.IsSignedIn);
        Assert.Empty(Services.Store.ListClients());
        Assert.StartsWith("Signed out on this phone.", shell.Note!.Text, StringComparison.Ordinal);
    }

    [Fact] // S2
    public async Task The_phone_asks_for_a_fifth_of_a_pcs_page_and_still_reads_a_whole_workspace_in_one_go()
    {
        await SignUp();
        // More clients than one of the phone's pages holds.
        for (var i = 0; i < PhoneBusiness.PullAtMost + 30; i++)
            pcStore.SaveClient(new Webignite.Core.Clients.Client { Id = "c" + i.ToString(System.Globalization.CultureInfo.InvariantCulture), Name = "Client " + i.ToString(System.Globalization.CultureInfo.InvariantCulture) });
        shell.Start();
        var code = await CodeOnThePc();
        var (handover, _) = PhoneSignIn.Open(code.Payload, code.Code, DateTimeOffset.UtcNow);
        Assert.True((await Services.Account.SignInFromPcAsync(handover! with { ServerAddress = "http://localhost" }, phone.DeviceName, Cancel)).Worked);
        Assert.True((await Services.SyncBusinessAsync(Cancel)).Worked);

        Assert.Equal(PhoneBusiness.PullAtMost + 30, Services.Store.ListClients().Count);
        var pulls = line.Asked.Where(a => a.Path.EndsWith("/sync/pull", StringComparison.Ordinal)).ToList();
        Assert.True(pulls.Count >= 2);
        Assert.All(pulls, p => Assert.Contains("\"limit\":100", p.Body, StringComparison.Ordinal));
        Assert.Equal(100, PhoneBusiness.PullAtMost);
        Assert.Equal(PhoneBusiness.PullWait, Services.Account.PullWait);
        Assert.True(PhoneBusiness.PullWait > Services.Account.Wait);
    }

    [Fact] // S2
    public async Task A_pull_is_waited_for_longer_than_anything_else()
    {
        await SignUp();
        using var slow = new Line(server.Server.CreateHandler());
        using var store = new LocalStore(Path.Combine(folder, "slow.db"), new Vault(RandomNumberGenerator.GetBytes(32)));
        var secrets = new MemorySecretStore();
        // Signed in with the usual wait: checking a password is slow on purpose, and on a busy PC takes seconds.
        using (var signingIn = new AccountClient(store, secrets, server.Server.CreateHandler()))
        {
            Assert.Null(signingIn.UseServer("http://localhost"));
            Assert.True((await signingIn.SignInAsync("eddie@webignite.co.za", Password, null, Cancel)).Worked);
        }
        var wait = TimeSpan.FromSeconds(3);
        using var client = new AccountClient(store, secrets, slow) { Wait = wait, PullWait = TimeSpan.FromSeconds(60) };

        // An answer that never comes is given up on.
        slow.Holds = asked => asked.EndsWith("/account", StringComparison.Ordinal);
        Assert.True((await client.RefreshAccountAsync(Cancel)).Unreachable);
        slow.Free();

        // A pull may be megabytes on a slow line, so one that takes longer than that still arrives.
        slow.Holds = asked => asked.EndsWith("/sync/pull", StringComparison.Ordinal);
        var pulling = client.PullAsync(0, null, Cancel);
        await Task.Delay(wait + TimeSpan.FromSeconds(1), Cancel);
        Assert.False(pulling.IsCompleted);
        slow.Free();
        Assert.True((await pulling).Worked);
    }

    [Fact] // S4
    public async Task A_second_pcs_copy_never_takes_the_place_of_the_one_this_phone_can_open()
    {
        pcStore.SaveTask(new TaskItem { Id = "bank", Title = "Phone the bank", Due = Today });
        OnThePc("info@webignite.co.za");
        await SignIn();
        await Until(() => shell.Current is MailListViewModel);
        var me = Services.Sync.State.Me!;
        Assert.Equal("Phone the bank", Assert.Single(Services.MyWork()!.Lines).Title);
        Assert.NotNull(Services.MyCalendar());

        // The same person's laptop: its own personal key, made when its own Put Ignis on a phone was picked.
        using var laptopStore = new LocalStore(Path.Combine(folder, "laptop.db"), new Vault(RandomNumberGenerator.GetBytes(32)));
        using var laptop = new AccountClient(laptopStore, new MemorySecretStore(), server.Server.CreateHandler());
        Assert.Null(laptop.UseServer("http://localhost"));
        Assert.True((await laptop.SignInAsync("eddie@webignite.co.za", Password, null, Cancel)).Worked);
        using var laptopSync = new SyncService(laptopStore, laptop) { MailPassword = _ => null };
        Assert.True((await laptopSync.SyncAsync(Cancel)).Worked);
        Assert.True((await laptop.PairPhoneAsync(Cancel)).Worked);
        Assert.NotEqual(pc.PersonalKey, laptop.PersonalKey);
        laptopStore.SaveTask(new TaskItem { Id = "laptop", Title = "Only on the laptop", Due = Today });
        laptopSync.SendMyWorkToPhone();
        Assert.True((await laptopSync.SyncAsync(Cancel)).Worked);

        // Its copies are the newest on the server now, under the same person's id, and this phone can't open them.
        Assert.True((await Services.SyncBusinessAsync(Cancel)).Worked);
        Assert.Equal(me, Services.Sync.State.Me);
        Assert.False(Services.WorkLocked);
        Assert.False(Services.CalendarLocked);
        Assert.Equal("Phone the bank", Assert.Single(Services.MyWork()!.Lines).Title);
        Assert.NotNull(Services.MyCalendar());
        // Its (empty) list of mailboxes doesn't take this PC's mailbox off the phone either.
        Assert.Equal("info@webignite.co.za", Assert.Single(Services.Store.ListMailAccounts()).Address);

        // This phone's own PC still gets through.
        pcStore.SaveTask(new TaskItem { Id = "post", Title = "Post the parcel", Due = Today });
        Assert.True((await pcSync.SyncAsync(Cancel)).Worked);
        Assert.True((await Services.SyncBusinessAsync(Cancel)).Worked);
        Assert.Equal(["Phone the bank", "Post the parcel"], Services.MyWork()!.Lines.Select(l => l.Title).Order());
    }

    [Fact] // S5
    public async Task A_mailbox_taken_off_in_settings_stays_off_and_a_signature_saved_here_stays_and_undoes_nothing_the_pc_sent()
    {
        OnThePc("info@webignite.co.za", signature: "Webignite, from the PC");
        OnThePc("eddie@webignite.co.za", signature: "Eddie, from the PC");
        await SignIn();
        await Until(() => shell.Current is MailListViewModel);
        Assert.Equal(2, Services.Store.ListMailAccounts().Count);

        var settings = new SettingsViewModel(shell);
        shell.Go(settings);
        await settings.ShownAsync();
        var eddie = settings.Mailboxes.Single(m => m.Address == "eddie@webignite.co.za");
        var info = settings.Mailboxes.Single(m => m.Address == "info@webignite.co.za");

        // While Settings is open, the PC's new name for the mailbox comes over: saving a signature keeps it.
        pcStore.SaveMailAccount(pcStore.ListMailAccounts().Single(a => a.Address == "eddie@webignite.co.za") with { DisplayName = "Eddie M" });
        Assert.True((await pcSync.SyncAsync(Cancel)).Worked);
        Assert.True((await Services.SyncBusinessAsync(Cancel)).Worked);
        eddie.Signature = "Eddie, on the road";
        eddie.SaveSignatureCommand.Execute(null);
        Assert.Equal("Eddie M", Services.Store.ListMailAccounts().Single(a => a.Address == "eddie@webignite.co.za").DisplayName);

        info.RemoveCommand.Execute(null);
        await info.ConfirmRemoveCommand.ExecuteAsync(null);
        Assert.Equal("eddie@webignite.co.za", Assert.Single(Services.Store.ListMailAccounts()).Address);

        // The PC changes something about both and syncs: what was done here stands.
        pcStore.SaveMailAccount(pcStore.ListMailAccounts().Single(a => a.Address == "eddie@webignite.co.za") with { Signature = "Eddie, changed on the PC", SmtpPort = 587 });
        pcStore.SaveMailAccount(pcStore.ListMailAccounts().Single(a => a.Address == "info@webignite.co.za") with { DisplayName = "Webignite Studio" });
        Assert.True((await pcSync.SyncAsync(Cancel)).Worked);
        Assert.True((await Services.SyncBusinessAsync(Cancel)).Worked);
        var left = Assert.Single(Services.Store.ListMailAccounts());
        Assert.Equal("eddie@webignite.co.za", left.Address);
        Assert.Equal(587, left.SmtpPort);
        Assert.Equal("Eddie, on the road", left.Signature);
    }
}
