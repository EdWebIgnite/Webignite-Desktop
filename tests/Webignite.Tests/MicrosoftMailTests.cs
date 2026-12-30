using System.Net;
using System.Security.Cryptography;
using System.Web;
using Webignite.Core.Mail;
using Webignite.Core.Phone;
using Webignite.Data;
using Webignite.Mail;
using Webignite.Services;

namespace Webignite.Tests;

/// <summary>
/// Microsoft's own sign-in for mail (Outlook.com, Hotmail, Live, Microsoft 365): what is asked of Microsoft, how its
/// answers are read, how a saved sign-in becomes what the mail servers take, and the sign-in itself, against a
/// made-up Microsoft and made-up mail servers.
/// </summary>
public sealed class MicrosoftMailTests : IDisposable
{
    private const string App = "11111111-2222-3333-4444-555555555555";
    private static readonly DateTimeOffset Now = new(2026, 12, 29, 10, 0, 0, TimeSpan.Zero);
    private readonly string folder = Directory.CreateTempSubdirectory("webignite-microsoft-mail").FullName;
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(folder, recursive: true);
    }

    private static readonly MailAccount Box = new()
    {
        Id = "a", DisplayName = "Thandi", Address = "thandi@outlook.com", ImapHost = "127.0.0.1", ImapPort = 1, SmtpHost = "127.0.0.1", SmtpPort = 1,
        SignInWith = MicrosoftMail.Name,
    };

    [Fact]
    public void The_sign_in_page_asks_for_mail_only_and_to_stay_signed_in()
    {
        var page = MicrosoftMail.SignInPage(App, "http://localhost:5000", "state1", "challenge1", " thandi@outlook.com ");
        Assert.StartsWith("https://login.microsoftonline.com/common/oauth2/v2.0/authorize?", page.AbsoluteUri, StringComparison.Ordinal);
        var asked = HttpUtility.ParseQueryString(page.Query);
        Assert.Equal(App, asked["client_id"]);
        Assert.Equal("code", asked["response_type"]);
        Assert.Equal("http://localhost:5000", asked["redirect_uri"]);
        Assert.Equal("https://outlook.office.com/IMAP.AccessAsUser.All https://outlook.office.com/SMTP.Send offline_access", asked["scope"]);
        Assert.Equal(("state1", "challenge1", "S256"), (asked["state"], asked["code_challenge"], asked["code_challenge_method"]));
        Assert.Equal("thandi@outlook.com", asked["login_hint"]);
        Assert.Null(HttpUtility.ParseQueryString(MicrosoftMail.SignInPage(App, "http://localhost:5000", "s", "c", null).Query)["login_hint"]);

        // No secret anywhere: a desktop app has none, and the code is tied to this sign-in instead.
        var forCode = MicrosoftMail.ForCode(App, "code1", "http://localhost:5000", "verifier1");
        Assert.Equal(("authorization_code", "code1", "verifier1"), (forCode["grant_type"], forCode["code"], forCode["code_verifier"]));
        var forRefresh = MicrosoftMail.ForRefresh(App, "refresh1");
        Assert.Equal(("refresh_token", "refresh1", App), (forRefresh["grant_type"], forRefresh["refresh_token"], forRefresh["client_id"]));
        Assert.DoesNotContain("client_secret", forCode.Keys.Concat(forRefresh.Keys));
    }

    [Fact]
    public void Ignis_is_registered_with_Microsoft()
    {
        // The Application (client) ID of Webignite's registration. It is no secret; without it Microsoft's mail can't be added.
        Assert.True(MicrosoftMail.Ready);
        Assert.True(Guid.TryParse(MicrosoftMail.ClientId, out _));
    }

    [Fact]
    public void Microsofts_answers_are_read_and_say_when_to_sign_in_again()
    {
        var good = MicrosoftMail.Read("""{"token_type":"Bearer","expires_in":3599,"access_token":"access1","refresh_token":"refresh2"}""");
        Assert.Equal(("access1", "refresh2", TimeSpan.FromSeconds(3599)), (good.Access, good.Refresh, good.Lasts));
        Assert.Null(good.Problem);

        var ranOut = MicrosoftMail.Read("""{"error":"invalid_grant","error_description":"AADSTS70008: The refresh token has expired due to inactivity.\r\nTrace ID: 1\r\nCorrelation ID: 2"}""");
        Assert.True(ranOut.SignInAgain);
        Assert.Equal("AADSTS70008: The refresh token has expired due to inactivity.", ranOut.Problem);

        var other = MicrosoftMail.Read("""{"error":"temporarily_unavailable"}""");
        Assert.False(other.SignInAgain);
        Assert.Equal("temporarily_unavailable", other.Problem);

        Assert.NotNull(MicrosoftMail.Read("<html>busy</html>").Problem);
        Assert.NotNull(MicrosoftMail.Read("""{"expires_in":10}""").Problem);
        Assert.NotNull(MicrosoftMail.Read(null).Problem);
        Assert.NotNull(MicrosoftMail.Read("[]").Problem);
    }

    [Fact]
    public async Task A_password_is_used_as_it_is_and_a_saved_sign_in_becomes_an_access_token()
    {
        var secrets = new MemorySecretStore();
        using var microsoft = new FakeMicrosoft();
        var clock = new Clock(Now);
        using var tokens = new MailTokens(secrets, microsoft, clock, App);

        Assert.Equal("karoo", await tokens.ForSignInAsync(Box with { SignInWith = null }, "karoo", Cancel));
        Assert.Empty(microsoft.Asked);

        secrets.Write(MailService.SecretName(Box), "refresh1");
        Assert.Equal("access1", await tokens.ForSignInAsync(Box, "refresh1", Cancel));
        Assert.Equal(("refresh_token", "refresh1", App), (microsoft.Asked[0]["grant_type"], microsoft.Asked[0]["refresh_token"], microsoft.Asked[0]["client_id"]));
        // Microsoft sent a newer token to stay signed in with: it is kept where the first one was.
        Assert.Equal("refresh2", secrets.Read(MailService.SecretName(Box)));

        // The access token is used until shortly before it runs out, then a new one is asked for.
        clock.Now = Now.AddMinutes(50);
        Assert.Equal("access1", await tokens.ForSignInAsync(Box, "refresh2", Cancel));
        Assert.Single(microsoft.Asked);
        clock.Now = Now.AddMinutes(56);
        Assert.Equal("access2", await tokens.ForSignInAsync(Box, "refresh2", Cancel));
        Assert.Equal("refresh2", microsoft.Asked[1]["refresh_token"]);
        // Not saved again so soon: each save also goes on to the person's phones.
        Assert.Equal("refresh2", secrets.Read(MailService.SecretName(Box)));
        clock.Now = Now.AddHours(22);
        Assert.Equal("access3", await tokens.ForSignInAsync(Box, "refresh2", Cancel));
        Assert.Equal("refresh4", secrets.Read(MailService.SecretName(Box)));

        // Turned down by the mail server: the next sign-in asks Microsoft again.
        tokens.Forget(Box);
        Assert.Equal("access4", await tokens.ForSignInAsync(Box, "refresh4", Cancel));
    }

    [Fact]
    public async Task A_phone_keeps_the_sign_in_its_pc_sent()
    {
        var secrets = new MemorySecretStore();
        secrets.Write(MailService.SecretName(Box), "refresh1");
        using var microsoft = new FakeMicrosoft();
        using var tokens = new MailTokens(secrets, microsoft, new Clock(Now), App) { KeepsNewer = false };
        Assert.Equal("access1", await tokens.ForSignInAsync(Box, "refresh1", Cancel));
        Assert.Equal("refresh1", secrets.Read(MailService.SecretName(Box)));
    }

    [Fact]
    public async Task A_sign_in_that_ran_out_says_to_sign_in_again()
    {
        var secrets = new MemorySecretStore();
        using var microsoft = new FakeMicrosoft { Answer = """{"error":"invalid_grant","error_description":"AADSTS70008: expired"}""" };
        using var tokens = new MailTokens(secrets, microsoft, new Clock(Now), App);
        var ranOut = await Assert.ThrowsAsync<MailException>(() => tokens.ForSignInAsync(Box, "refresh1", Cancel));
        Assert.Equal("Microsoft wants thandi@outlook.com signed in again. Open Settings, Mail, pick the mailbox and click Sign in with Microsoft.", ranOut.Message);

        microsoft.Answer = """{"error":"temporarily_unavailable"}""";
        Assert.Contains("temporarily_unavailable", (await Assert.ThrowsAsync<MailException>(() => tokens.ForSignInAsync(Box, "refresh1", Cancel))).Message, StringComparison.Ordinal);

        microsoft.Down = true;
        Assert.StartsWith("Couldn't reach Microsoft", (await Assert.ThrowsAsync<MailException>(() => tokens.ForSignInAsync(Box, "refresh1", Cancel))).Message, StringComparison.Ordinal);

        // A copy of Ignis without the registration says so, and asks Microsoft nothing.
        using var none = new MailTokens(secrets, microsoft, new Clock(Now), "");
        var asked = microsoft.Asked.Count;
        await Assert.ThrowsAsync<MailException>(() => none.ForSignInAsync(Box, "refresh1", Cancel));
        Assert.Equal(asked, microsoft.Asked.Count);
    }

    [Fact]
    public async Task Mail_is_read_and_sent_with_the_token_never_the_saved_sign_in()
    {
        using var store = new LocalStore(Path.Combine(folder, "test.db"), new Vault(RandomNumberGenerator.GetBytes(32)));
        await using var imap = new FakeImapServer("INBOX", "INBOX.Sent") { TakesToken = token => token.StartsWith("access", StringComparison.Ordinal) };
        await using var smtp = new FakeSmtpServer { TakesToken = token => token.StartsWith("access", StringComparison.Ordinal) };
        var account = Box with { ImapPort = imap.Port, SmtpPort = smtp.Port };
        using var microsoft = new FakeMicrosoft();

        // The check before saving is given the access token the sign-in page led to.
        var check = await MailService.CheckAsync(account, "access0", Cancel);
        Assert.Null(check.Problem);
        Assert.Equal(account, check.Account);
        Assert.True((await MailService.CheckAsync(account, "refresh1", Cancel)).Refused);

        store.SaveMailAccount(account);
        var secrets = new MemorySecretStore();
        secrets.Write(MailService.SecretName(account), "refresh1");
        using var tokens = new MailTokens(secrets, microsoft, new Clock(Now), App);
        await using var mail = new MailService(store, secrets, tokens);
        await mail.SyncAccountAsync(account, Cancel);
        Assert.Contains(store.ListMailFolders(account.Id), f => f.Path == "INBOX.Sent");

        var note = new OutgoingMail { AccountId = "a", To = [new MailPerson(null, "sipho@karoo.co.za")], Subject = "Site", Body = "Done" };
        Assert.Null(await mail.SendAsync(account, MailComposer.Build(note, account), cancel: Cancel));
        Assert.Single(smtp.Sent);

        Assert.Equal("access1", imap.Tokens[^1]);
        Assert.Equal("access1", smtp.Tokens[^1]);
        Assert.Equal("thandi@outlook.com", imap.SignIns[^1]);
        Assert.Equal("thandi@outlook.com", smtp.SignIns[^1]);
        Assert.DoesNotContain(imap.Tokens.Concat(smtp.Tokens).Skip(2), t => t.StartsWith("refresh", StringComparison.Ordinal));
        // Microsoft was asked once for both servers.
        Assert.Single(microsoft.Asked);
    }

    [Fact]
    public async Task A_token_the_mail_server_turns_down_isnt_called_a_wrong_password()
    {
        using var store = new LocalStore(Path.Combine(folder, "test.db"), new Vault(RandomNumberGenerator.GetBytes(32)));
        await using var imap = new FakeImapServer("INBOX") { TakesToken = _ => false };
        var account = Box with { ImapPort = imap.Port };
        store.SaveMailAccount(account);
        var secrets = new MemorySecretStore();
        secrets.Write(MailService.SecretName(account), "refresh1");
        using var microsoft = new FakeMicrosoft();
        using var tokens = new MailTokens(secrets, microsoft, new Clock(Now), App);
        await using var mail = new MailService(store, secrets, tokens);

        var said = await Assert.ThrowsAsync<MailException>(() => mail.SyncAccountAsync(account, Cancel));
        Assert.StartsWith("Microsoft's mail server didn't let thandi@outlook.com in.", said.Message, StringComparison.Ordinal);
        // The token is dropped, so the next try asks Microsoft for another.
        await Assert.ThrowsAsync<MailException>(() => mail.SyncAccountAsync(account, Cancel));
        Assert.Equal(2, microsoft.Asked.Count);
    }

    [Fact]
    public async Task Signing_in_swaps_the_code_from_microsofts_page_for_tokens()
    {
        using var microsoft = new FakeMicrosoft();
        using var http = new HttpClient(microsoft);
        using var browser = new HttpClient(new SocketsHttpHandler { UseProxy = false });
        var signIn = new MicrosoftMailSignIn(http, App);
        Uri? opened = null;

        // The person's browser, which goes its own way once opened: Microsoft's page sends it back to this PC with the code.
        Task? visit = null;
        Task Browser(Uri page)
        {
            opened = page;
            visit = Task.Run(async () =>
            {
                var asked = HttpUtility.ParseQueryString(page.Query);
                // Another page on this PC that knows the address but not this sign-in's state gets nowhere.
                using var stranger = await browser.GetAsync(new Uri($"{asked["redirect_uri"]}/?code=theirs&state=guess"), Cancel);
                Assert.Equal(HttpStatusCode.BadRequest, stranger.StatusCode);
                using var back = await browser.GetAsync(new Uri($"{asked["redirect_uri"]}/?code=code1&state={asked["state"]}"), Cancel);
                Assert.Contains("Signed in to Microsoft", await back.Content.ReadAsStringAsync(Cancel), StringComparison.Ordinal);
            }, Cancel);
            return Task.CompletedTask;
        }

        var tokens = await signIn.SignInAsync("thandi@outlook.com", Browser, Cancel);
        await visit!;
        Assert.Null(tokens.Problem);
        Assert.Equal(("access1", "refresh2"), (tokens.Access, tokens.Refresh));
        var sent = Assert.Single(microsoft.Asked);
        Assert.Equal(("authorization_code", "code1", App), (sent["grant_type"], sent["code"], sent["client_id"]));
        var page = HttpUtility.ParseQueryString(opened!.Query);
        Assert.Equal(page["redirect_uri"], sent["redirect_uri"]);
        Assert.Matches("^http://localhost:[0-9]+$", sent["redirect_uri"]);
        Assert.Equal("thandi@outlook.com", page["login_hint"]);
        // The code only works with the secret this sign-in made up, which never left the PC until now.
        Assert.Equal(page["code_challenge"], Webignite.Xero.Auth.Pkce.Challenge(sent["code_verifier"]));
    }

    [Fact]
    public async Task A_sign_in_cancelled_or_turned_down_says_why_and_keeps_nothing()
    {
        using var microsoft = new FakeMicrosoft();
        using var http = new HttpClient(microsoft);
        using var browser = new HttpClient(new SocketsHttpHandler { UseProxy = false });
        var signIn = new MicrosoftMailSignIn(http, App);

        // The browser goes its own way once opened, and comes back to this PC with Microsoft's answer.
        var visits = new List<Task>();
        Func<Uri, Task> Answers(string answer) => page =>
        {
            var asked = HttpUtility.ParseQueryString(page.Query);
            visits.Add(Task.Run(async () => (await browser.GetAsync(new Uri($"{asked["redirect_uri"]}/?{answer}&state={asked["state"]}"), Cancel)).Dispose(), Cancel));
            return Task.CompletedTask;
        };
        var SaysNo = Answers("error=access_denied");
        var SaysYes = Answers("code=code1");

        Assert.Equal("Sign-in was cancelled in Microsoft.", (await signIn.SignInAsync("thandi@outlook.com", SaysNo, Cancel)).Problem);
        Assert.Empty(microsoft.Asked);

        // Signed in, but without leave to stay signed in: the mailbox would stop within the hour, so it isn't added.
        microsoft.Answer = """{"expires_in":3599,"access_token":"access1"}""";
        Assert.Contains("stay signed in", (await signIn.SignInAsync("thandi@outlook.com", SaysYes, Cancel)).Problem, StringComparison.Ordinal);
        microsoft.Answer = """{"error":"invalid_client","error_description":"AADSTS700016: Application not found."}""";
        Assert.Equal("AADSTS700016: Application not found.", (await signIn.SignInAsync("thandi@outlook.com", SaysYes, Cancel)).Problem);

        await Task.WhenAll(visits);

        // The person never finishes: the wait ends when told to.
        using var stop = new CancellationTokenSource();
        var waiting = signIn.SignInAsync("thandi@outlook.com", _ => Task.CompletedTask, stop.Token);
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);

        // Without the registration nothing opens.
        var opened = false;
        var none = await new MicrosoftMailSignIn(http, "").SignInAsync("thandi@outlook.com", _ => { opened = true; return Task.CompletedTask; }, Cancel);
        Assert.NotNull(none.Problem);
        Assert.False(opened);
    }

    [Fact]
    public void The_sign_in_goes_to_the_phone_with_the_mailbox()
    {
        var key = PersonalLock.NewKey();
        var copy = MyMailboxes.Make("me", [(Box, "refresh1")], key);
        var fromPc = Assert.Single(MyMailboxes.Open(copy, key)!);
        Assert.Equal((MicrosoftMail.Name, "refresh1"), (fromPc.SignInWith, fromPc.Password));
        var onPhone = MyMailboxes.ToAccount(fromPc, "phone1", Now);
        Assert.True(MailAccounts.UsesToken(onPhone));

        // A mailbox that had a password and now signs in with Microsoft is changed on the phone too.
        var changes = MyMailboxes.Plan([onPhone with { SignInWith = null }], _ => "refresh1", [fromPc], [Box.Address]);
        Assert.Equal(MicrosoftMail.Name, Assert.Single(changes.Change).Account.SignInWith);

        // By QR code too, where the token is short enough to fit in one.
        var made = MailboxTransfer.Make(Box, "refresh1", Now);
        var (mailbox, problem) = MailboxTransfer.Open(made.Payload, made.Code, Now, () => "phone2");
        Assert.Null(problem);
        Assert.Equal(MicrosoftMail.Name, mailbox!.Account.SignInWith);
        Assert.Throws<InvalidOperationException>(() => MailboxTransfer.Make(Box, new string('t', 1600), Now));
    }

    [Fact]
    public void Microsofts_mailboxes_say_how_they_sign_in()
    {
        var outlook = MailProviders.ForAddress("thandi@outlook.com");
        Assert.Equal(MailSignIn.OwnWindow, outlook!.SignIn);
        Assert.Contains("can't be added", MailProviders.HelpFor(outlook, "thandi@outlook.com", ownSignIn: false), StringComparison.Ordinal);
        Assert.Equal(MailProviders.MicrosoftSignInHelp, MailProviders.HelpFor(outlook, "thandi@outlook.com", ownSignIn: true));
        // The other services say the same either way.
        var apple = MailProviders.ForAddress("thandi@icloud.com");
        Assert.Equal(MailProviders.HelpFor(apple, "thandi@icloud.com", ownSignIn: false), MailProviders.HelpFor(apple, "thandi@icloud.com", ownSignIn: true));
        // A connection made as one kind of sign-in isn't kept for the other.
        Assert.False(MailAccounts.SameSignIn(Box, Box with { SignInWith = null }));
    }

    private sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    /// <summary>Microsoft's token address: each answer has the next access token and the next token to stay signed in with.</summary>
    private sealed class FakeMicrosoft : HttpMessageHandler
    {
        private int answers;

        /// <summary>What was sent each time, as the form's fields.</summary>
        public List<Dictionary<string, string>> Asked { get; } = [];

        /// <summary>Said every time in place of new tokens, when set.</summary>
        public string? Answer { get; set; }

        public bool Down { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal(MicrosoftMail.TokenAddress, request.RequestUri);
            Assert.Equal(HttpMethod.Post, request.Method);
            var form = HttpUtility.ParseQueryString(await request.Content!.ReadAsStringAsync(cancellationToken));
            Asked.Add(form.AllKeys.ToDictionary(k => k!, k => form[k]!));
            if (Down)
                throw new HttpRequestException("No route to host");
            answers++;
            var failed = Answer?.Contains("\"error\"", StringComparison.Ordinal) == true;
            return new HttpResponseMessage(failed ? HttpStatusCode.BadRequest : HttpStatusCode.OK)
            {
                Content = new StringContent(Answer ?? $$"""{"token_type":"Bearer","expires_in":3600,"access_token":"access{{answers}}","refresh_token":"refresh{{answers + 1}}"}"""),
            };
        }
    }
}
