using System.Security.Cryptography;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Webignite.Core.Accounts;
using Webignite.Core.Phone;
using Webignite.Data;
using Webignite.Services;

namespace Webignite.Tests;

/// <summary>The app's side of accounts, against the real sync server running in memory.</summary>
public sealed class AccountClientTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("webignite-client-").FullName;
    private readonly WebApplicationFactory<Program> server;
    private readonly LocalStore store;
    private readonly MemorySecretStore secrets = new();

    public AccountClientTests()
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
        store = new LocalStore(Path.Combine(folder, "app.db"), new Vault(RandomNumberGenerator.GetBytes(32)));
    }

    public void Dispose()
    {
        store.Dispose();
        server.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(folder, recursive: true);
    }

    private AccountClient Client(ISecretStore? vault = null)
    {
        var client = new AccountClient(store, vault ?? secrets, server.Server.CreateHandler());
        Assert.Null(client.UseServer("http://localhost"));
        return client;
    }

    // A line that is slow: an answer comes in small pieces, and what is sent takes a while to go up. The server's answers
    // are kept while it isn't slow and given again once it is, so only the line is timed and not a busy computer's server.
    private sealed class SlowLine(HttpMessageHandler server) : DelegatingHandler(server)
    {
        private readonly Dictionary<string, (System.Net.HttpStatusCode Status, byte[] Body)> kept = [];

        public bool IsSlow { get; set; }
        public TimeSpan Up { get; set; }
        public TimeSpan EachPieceOfAPull { get; init; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (!IsSlow)
            {
                var answer = await base.SendAsync(request, cancel);
                kept[path] = (answer.StatusCode, await answer.Content.ReadAsByteArrayAsync(cancel));
                return answer;
            }
            await Task.Delay(Up, cancel);
            var (status, body) = kept[path];
            return new HttpResponseMessage(status)
            {
                Content = path.EndsWith("/pull", StringComparison.Ordinal) ? new StreamContent(new Dribble(body, EachPieceOfAPull)) : new ByteArrayContent(body),
            };
        }
    }

    private sealed class Dribble(byte[] body, TimeSpan each) : MemoryStream(body)
    {
        private readonly int piece = Math.Max(1, body.Length / 10);

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancel = default)
        {
            await Task.Delay(each, cancel);
            return await base.ReadAsync(buffer[..Math.Min(piece, buffer.Length)], cancel);
        }
    }

    [Fact] // S50 in the bug review
    public async Task A_slow_line_isnt_a_server_that_cant_be_reached()
    {
        var cancel = TestContext.Current.CancellationToken;
        using (var first = Client())
            Assert.True((await first.SignUpAsync("eddie@webignite.co.za", "karoo rooibos sunrise", "Webignite", null, cancel)).Worked);
        var wait = TimeSpan.FromSeconds(2.5);
        using var line = new SlowLine(server.Server.CreateHandler()) { EachPieceOfAPull = TimeSpan.FromSeconds(0.4) };
        using (var before = new AccountClient(store, secrets, line))
        {
            Assert.True((await before.PullAsync(0, null, cancel)).Worked);
            Assert.True((await before.PushAsync([new Webignite.Core.Sync.SyncRecord("client", "a", "AAAA")], cancel)).Worked);
        }
        line.IsSlow = true;
        using var client = new AccountClient(store, secrets, line) { Wait = wait };

        // In: each piece comes within the wait, all of it takes longer.
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Assert.True((await client.PullAsync(0, null, cancel)).Worked);
        Assert.True(clock.Elapsed > wait);

        // Up: 80 000 characters get five seconds on top of the wait; a small one doesn't.
        line.Up = TimeSpan.FromSeconds(4);
        Assert.True((await client.PushAsync([new Webignite.Core.Sync.SyncRecord("client", "a", new string('A', 80_000))], cancel)).Worked);
        Assert.True((await client.PushAsync([new Webignite.Core.Sync.SyncRecord("client", "b", "AAAA")], cancel)).Unreachable);
    }

    [Fact] // S45 in the bug review
    public async Task The_password_can_be_changed_before_the_account_was_read()
    {
        var cancel = TestContext.Current.CancellationToken;
        using (var first = Client())
            Assert.True((await first.SignUpAsync("eddie@webignite.co.za", "karoo rooibos sunrise", "Webignite", null, cancel)).Worked);

        // The app started again, and nothing has asked the server about the account yet.
        using var again = new AccountClient(store, secrets, server.Server.CreateHandler());
        Assert.Null(again.Account);
        var changed = await again.ChangePasswordAsync("karoo rooibos sunrise", "fynbos table mountain", cancel);
        Assert.True(changed.Worked, changed.Problem);
    }

    [Fact]
    public async Task Sign_up_stay_signed_in_and_sign_in_with_two_factor()
    {
        using var client = Client();
        var signedUp = await client.SignUpAsync("eddie@webignite.co.za", "karoo rooibos sunrise", "Webignite", null, TestContext.Current.CancellationToken);
        Assert.True(signedUp.Worked, signedUp.Problem);
        Assert.NotNull(client.EncryptionKey);
        Assert.True(client.HasWorkspaceKey);
        var workspaceKey = client.WorkspaceKey;
        Assert.Matches("^([A-Z2-7]{4}-){12}[A-Z2-7]{4}$", signedUp.Value!.RecoveryKey);
        Assert.True(client.IsSignedIn);
        Assert.Equal("eddie@webignite.co.za", client.Settings.Email);

        // Another start of the app: the kept sign-in still works, without the password.
        using (var later = Client())
            Assert.Equal("Webignite", (await later.RefreshAccountAsync(TestContext.Current.CancellationToken)).Value!.Workspace.Name);

        var setup = (await client.StartTwoFactorAsync(TestContext.Current.CancellationToken)).Value!;
        var key = Base32.Decode(setup.Secret)!;
        var codes = await client.ConfirmTwoFactorAsync(Totp.Code(key, Totp.StepOf(DateTimeOffset.UtcNow)), TestContext.Current.CancellationToken);
        Assert.Equal(8, codes.Value!.Codes.Count);
        Assert.True(client.Account!.TwoFactor);
        await client.SignOutAsync(TestContext.Current.CancellationToken);
        Assert.False(client.IsSignedIn);
        Assert.False(client.HasWorkspaceKey);

        using var fresh = Client(new MemorySecretStore());
        var first = await fresh.SignInAsync("eddie@webignite.co.za", "karoo rooibos sunrise", cancel: TestContext.Current.CancellationToken);
        Assert.Equal(Needs.Code, first.Need);
        Assert.False((await fresh.SignInAsync("eddie@webignite.co.za", "wrong password here", codes.Value.Codes[0], TestContext.Current.CancellationToken)).Worked);
        var second = await fresh.SignInAsync("eddie@webignite.co.za", "karoo rooibos sunrise", codes.Value.Codes[1], TestContext.Current.CancellationToken);
        Assert.True(second.Worked, second.Problem);
        Assert.Equal(signedUp.Value!.Account.Id, second.Value!.Id);
        Assert.Equal(workspaceKey, fresh.WorkspaceKey);
    }

    // The line goes down part way through the server's answer.
    private sealed class CutOff : HttpMessageHandler
    {
        private sealed class HalfAnAnswer : MemoryStream
        {
            private bool begun;
            public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            {
                if (begun)
                    throw new HttpIOException(HttpRequestError.ResponseEnded);
                begun = true;
                "{"u8.CopyTo(buffer.Span);
                return ValueTask.FromResult(1);
            }
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StreamContent(new HalfAnAnswer()) });
    }

    [Fact]
    public async Task An_answer_that_breaks_off_part_way_is_a_server_that_cant_be_reached()
    {
        using var client = new AccountClient(store, secrets, new CutOff());
        Assert.Null(client.UseServer("http://localhost"));
        var signUp = await client.SignUpAsync("eddie@webignite.co.za", "karoo rooibos sunrise", "Webignite", null, TestContext.Current.CancellationToken);
        Assert.Equal((false, AccountClient.CouldNotReach), (signUp.Worked, signUp.Problem));
        Assert.False(client.IsSignedIn);
    }

    private sealed class NoServer : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromException<HttpResponseMessage>(new HttpRequestException(HttpRequestError.ConnectionError));
    }

    [Fact]
    public async Task A_server_that_cant_be_reached_says_so_and_the_sign_in_is_kept()
    {
        using (var client = Client())
            Assert.True((await client.SignUpAsync("eddie@webignite.co.za", "karoo rooibos sunrise", "Webignite", null, TestContext.Current.CancellationToken)).Worked);

        // Another start of the app, with the server down: it must not say "Sign in again", which signing in wouldn't fix.
        using (var offline = new AccountClient(store, secrets, new NoServer()))
        {
            Assert.Null(offline.UseServer("http://localhost"));
            var reply = await offline.RefreshAccountAsync(TestContext.Current.CancellationToken);
            Assert.False(reply.Worked);
            Assert.StartsWith("Couldn't reach the sync server.", reply.Problem, StringComparison.Ordinal);
            Assert.True(offline.IsSignedIn);
            Assert.True(offline.HasWorkspaceKey);
        }

        // The server back, the kept sign-in works as before.
        using var back = Client();
        Assert.True((await back.RefreshAccountAsync(TestContext.Current.CancellationToken)).Worked);
    }

    [Fact]
    public async Task Requests_that_renew_the_sign_in_at_the_same_moment_dont_sign_the_PC_out()
    {
        using (var client = Client())
            Assert.True((await client.SignUpAsync("eddie@webignite.co.za", "karoo rooibos sunrise", "Webignite", null, TestContext.Current.CancellationToken)).Worked);

        // Another start of the app: a sync, the licence check and Settings all ask at once, each needing the kept
        // sign-in renewed. The server takes an old one coming back as stolen and signs the PC out, so it is renewed once.
        using var later = Client();
        var replies = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => later.RefreshAccountAsync(TestContext.Current.CancellationToken)));
        Assert.All(replies, reply => Assert.True(reply.Worked, reply.Problem));
        Assert.True(later.IsSignedIn);
        Assert.True(later.HasWorkspaceKey);

        using var next = Client();
        Assert.True((await next.RefreshAccountAsync(TestContext.Current.CancellationToken)).Worked);
    }

    [Fact]
    public async Task Two_clients_in_one_app_renewing_at_once_dont_sign_the_phone_out()
    {
        using (var client = Client())
            Assert.True((await client.SignUpAsync("eddie@webignite.co.za", "karoo rooibos sunrise", "Webignite", null, TestContext.Current.CancellationToken)).Worked);

        // On the phone after an update: the look for new mail in the background has its own client while Ignis opens
        // with another, both fresh, both needing the kept sign-in renewed at once.
        using var background = Client();
        using var app = Client();
        var replies = await Task.WhenAll(Enumerable.Range(0, 8).Select(i =>
            (i % 2 == 0 ? background : app).RefreshAccountAsync(TestContext.Current.CancellationToken)));
        Assert.All(replies, reply => Assert.True(reply.Worked, reply.Problem));

        using var next = Client();
        Assert.True((await next.RefreshAccountAsync(TestContext.Current.CancellationToken)).Worked);
        Assert.True(next.IsSignedIn);
    }

    [Fact]
    public async Task A_partner_joins_with_an_invite_code()
    {
        using var eddie = Client();
        await eddie.SignUpAsync("eddie@webignite.co.za", "karoo rooibos sunrise", "Webignite", null, TestContext.Current.CancellationToken);
        var invite = (await eddie.InviteAsync(TestContext.Current.CancellationToken)).Value!;

        using var jaco = Client(new MemorySecretStore());
        var joined = await jaco.SignUpAsync("jaco@webignite.co.za", "bosveld thunder storm", null, invite.Code, TestContext.Current.CancellationToken);
        Assert.True(joined.Worked, joined.Problem);
        Assert.Equal(eddie.Account!.Workspace.Id, joined.Value!.Account.Workspace.Id);
        // The partner has the same workspace key; the server never had it unlocked.
        Assert.Equal(eddie.WorkspaceKey, jaco.WorkspaceKey);
    }

    [Fact]
    public void Only_https_or_this_pc_is_accepted_and_weak_passwords_are_stopped_here()
    {
        using var client = new AccountClient(store, secrets);
        Assert.Null(client.UseServer("https://sync.webignite.co.za/"));
        Assert.Equal("https://sync.webignite.co.za", client.Settings.ServerAddress);
        Assert.NotNull(client.UseServer("http://sync.webignite.co.za"));
        Assert.NotNull(client.UseServer("https://user:pass@sync.webignite.co.za"));
        Assert.Null(client.UseServer("http://127.0.0.1:5080"));
        Assert.NotNull(AccountRules.PasswordProblem("short"));
    }

    [Fact]
    public async Task A_forgotten_password_is_replaced_with_the_recovery_key_and_the_workspace_key_survives()
    {
        using var client = Client();
        var signedUp = (await client.SignUpAsync("eddie@webignite.co.za", "karoo rooibos sunrise", "Webignite", null, TestContext.Current.CancellationToken)).Value!;
        var workspaceKey = client.WorkspaceKey;

        using var lostPc = Client(new MemorySecretStore());
        Assert.False((await lostPc.RecoverAsync("eddie@webignite.co.za", WorkspaceKeys.NewRecoveryKey(), "new password for karoo", cancel: TestContext.Current.CancellationToken)).Worked);
        var recovered = await lostPc.RecoverAsync("eddie@webignite.co.za", signedUp.RecoveryKey.ToLowerInvariant().Replace("-", " ", StringComparison.Ordinal),
            "new password for karoo", cancel: TestContext.Current.CancellationToken);
        Assert.True(recovered.Worked, recovered.Problem);
        Assert.Equal(workspaceKey, lostPc.WorkspaceKey);
        // A new recovery key comes back; the old one no longer works.
        Assert.NotEqual(signedUp.RecoveryKey, recovered.Value!.RecoveryKey);
        using var another = Client(new MemorySecretStore());
        Assert.False((await another.RecoverAsync("eddie@webignite.co.za", signedUp.RecoveryKey, "third password for karoo", cancel: TestContext.Current.CancellationToken)).Worked);
        Assert.True((await another.RecoverAsync("eddie@webignite.co.za", recovered.Value.RecoveryKey, "third password for karoo", cancel: TestContext.Current.CancellationToken)).Worked);

        using var later = Client(new MemorySecretStore());
        Assert.False((await later.SignInAsync("eddie@webignite.co.za", "karoo rooibos sunrise", cancel: TestContext.Current.CancellationToken)).Worked);
        Assert.True((await later.SignInAsync("eddie@webignite.co.za", "third password for karoo", cancel: TestContext.Current.CancellationToken)).Worked);
        Assert.Equal(workspaceKey, later.WorkspaceKey);
    }

    [Fact]
    public async Task A_new_password_keeps_the_workspace_key_and_the_old_one_stops_working()
    {
        using var client = Client();
        Assert.True((await client.SignUpAsync("eddie@webignite.co.za", "karoo rooibos sunrise", "Webignite", null, TestContext.Current.CancellationToken)).Worked);
        var workspaceKey = client.WorkspaceKey;
        Assert.False((await client.ChangePasswordAsync("not my password", "a fresh password for karoo", TestContext.Current.CancellationToken)).Worked);
        var changed = await client.ChangePasswordAsync("karoo rooibos sunrise", "a fresh password for karoo", TestContext.Current.CancellationToken);
        Assert.True(changed.Worked, changed.Problem);

        using var later = Client(new MemorySecretStore());
        Assert.False((await later.SignInAsync("eddie@webignite.co.za", "karoo rooibos sunrise", cancel: TestContext.Current.CancellationToken)).Worked);
        Assert.True((await later.SignInAsync("eddie@webignite.co.za", "a fresh password for karoo", cancel: TestContext.Current.CancellationToken)).Worked);
        Assert.Equal(workspaceKey, later.WorkspaceKey);
    }

    [Fact]
    public async Task An_invite_code_missing_its_secret_half_is_refused_before_anything_is_sent()
    {
        using var eddie = Client();
        await eddie.SignUpAsync("eddie@webignite.co.za", "karoo rooibos sunrise", "Webignite", null, TestContext.Current.CancellationToken);
        var invite = (await eddie.InviteAsync(TestContext.Current.CancellationToken)).Value!;
        using var jaco = Client(new MemorySecretStore());
        var serverHalfOnly = string.Join('-', invite.Code.Split('-').Take(3));
        Assert.False((await jaco.SignUpAsync("jaco@webignite.co.za", "bosveld thunder storm", null, serverHalfOnly, TestContext.Current.CancellationToken)).Worked);
        var tampered = invite.Code[..^1] + (invite.Code[^1] == 'A' ? 'B' : 'A');
        Assert.False((await jaco.SignUpAsync("jaco@webignite.co.za", "bosveld thunder storm", null, tampered, TestContext.Current.CancellationToken)).Worked);
        Assert.True((await jaco.SignUpAsync("jaco@webignite.co.za", "bosveld thunder storm", null, invite.Code, TestContext.Current.CancellationToken)).Worked);
    }

    [Fact]
    public async Task A_phone_signs_in_from_the_pc_qr_code_once_without_the_password()
    {
        var token = TestContext.Current.CancellationToken;
        using var pc = Client();
        Assert.True((await pc.SignUpAsync("eddie@webignite.co.za", "karoo rooibos sunrise", "Webignite", null, token)).Worked);
        var made = await pc.PairPhoneAsync(token);
        Assert.True(made.Worked, made.Problem);
        var (handover, problem) = PhoneSignIn.Open(made.Value!.Payload, made.Value.Code, DateTimeOffset.UtcNow);
        Assert.Null(problem);
        Assert.Equal("eddie@webignite.co.za", handover!.Email);

        // The phone has its own database and key store.
        using var phoneStore = new LocalStore(Path.Combine(folder, "phone.db"), new Vault(RandomNumberGenerator.GetBytes(32)));
        using var phone = new AccountClient(phoneStore, new MemorySecretStore(), server.Server.CreateHandler());
        var signedIn = await phone.SignInFromPcAsync(handover with { ServerAddress = "http://localhost" }, "Ignis on a phone", token);
        Assert.True(signedIn.Worked, signedIn.Problem);
        Assert.Equal(pc.WorkspaceKey, phone.WorkspaceKey);
        Assert.True(phone.IsSignedIn);
        Assert.Equal("Webignite", (await phone.RefreshAccountAsync(token)).Value!.Workspace.Name);
        // The PC is still signed in.
        Assert.True((await pc.RefreshAccountAsync(token)).Worked);

        // The code works once.
        using var again = new AccountClient(phoneStore, new MemorySecretStore(), server.Server.CreateHandler());
        var second = await again.SignInFromPcAsync(handover with { ServerAddress = "http://localhost" }, "Another phone", token);
        Assert.False(second.Worked);
        Assert.Contains("used or has run out", second.Problem, StringComparison.Ordinal);
        Assert.False(again.IsSignedIn);
    }

    [Fact]
    public async Task A_pc_that_isnt_signed_in_cant_make_a_phone_code()
    {
        using var pc = Client();
        Assert.Equal("Sign this PC in first.", (await pc.PairPhoneAsync(TestContext.Current.CancellationToken)).Problem);
    }
}
