using System.Net.Http.Json;
using System.Text.Json;
using Webignite.Core.Accounts;
using Webignite.Core.Phone;
using Webignite.Core.Sync;
using Webignite.Data;

namespace Webignite.Services;

/// <summary>Where the sync server is and who's signed in on this PC (never the password or tokens: those are in Windows' vault).</summary>
public sealed record AccountSettings(string ServerAddress = "", string Email = "");

/// <summary>
/// Signing in to the Webignite sync server from this PC. The password never leaves the PC: it's stretched here
/// into a sign-in key (sent) and an encryption key (kept, for the workspace key in the next step). The refresh
/// token is kept in Windows Credential Manager, so the PC stays signed in; the access token only in memory.
/// </summary>
public sealed class AccountClient(LocalStore store, ISecretStore secrets, HttpMessageHandler? handler = null, string? licencePublicKey = null) : IDisposable
{
    private const string SettingName = "account";
    private const string RefreshName = "webignite-sync-refresh";
    private const string WorkspaceKeyName = "webignite-workspace-key";
    private const string PersonalKeyName = "webignite-personal-key";
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    // Each request has its own wait (Wait, PullWait), so the client itself sets none.
    private readonly HttpClient http = handler is null ? new HttpClient { Timeout = Timeout.InfiniteTimeSpan } : new HttpClient(handler, disposeHandler: false);

    /// <summary>
    /// How long the server's answer is waited for before it counts as not reached. What it is sent gets time to go up on a
    /// slow line on top of that (<see cref="PushAsync"/>), and an answer that is coming in is waited for as long as it comes.
    /// </summary>
    public TimeSpan Wait { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// How long a pull's answer is waited for: <see cref="Wait"/> unless set. The phone sets it longer, as a page of
    /// records can be megabytes and a cell line that is merely slow isn't a server that can't be reached: timing out
    /// would have it ask for the same page again for ever.
    /// </summary>
    public TimeSpan? PullWait { get; init; }

    /// <summary>
    /// How many records a pull asks for at a time; 0 for as many as the server gives (<see cref="SyncLimits.RecordsPerPull"/>).
    /// The phone asks for fewer, so each page is small enough to arrive whole on a poor line.
    /// </summary>
    public int PullAtMost { get; init; }
    private string? accessToken;
    private string? lastFailure;
    private DateTimeOffset accessExpires;

    /// <summary>The encryption key made from the password at the last sign-in on this run; null until then.</summary>
    public byte[]? EncryptionKey { get; private set; }

    public AccountInfo? Account { get; private set; }

    /// <summary>
    /// The workspace key, which locks everything synced, once this PC has it (from signing in, signing up or joining).
    /// Kept in Windows Credential Manager so it survives a restart, never sent anywhere unlocked.
    /// </summary>
    public byte[]? WorkspaceKey => secrets.Read(WorkspaceKeyName) is { Length: > 0 } text ? Convert.FromBase64String(text) : null;

    public bool HasWorkspaceKey => secrets.Read(WorkspaceKeyName) is { Length: > 0 };

    /// <summary>A new account: who it is, and the recovery key to show once (to print or write down).</summary>
    public sealed record SignedUp(AccountInfo Account, string RecoveryKey);

    private void KeepWorkspaceKey(byte[] key) => secrets.Write(WorkspaceKeyName, Convert.ToBase64String(key));

    /// <summary>
    /// The key for what is this person's alone (<see cref="PersonalLock"/>): made on the PC the first time a phone is
    /// signed in from it, and handed to the phone in the QR code. Null until then, and on a phone signed in before it.
    /// It stays when the PC signs out, so a phone signed in from it keeps reading what it sends.
    /// </summary>
    public byte[]? PersonalKey => secrets.Read(PersonalKeyName) is { Length: > 0 } text ? Convert.FromBase64String(text) : null;

    private byte[] MakePersonalKey()
    {
        if (PersonalKey is { } kept)
            return kept;
        var key = PersonalLock.NewKey();
        secrets.Write(PersonalKeyName, Convert.ToBase64String(key));
        return key;
    }

    /// <summary>On the phone, as it signs out: the personal key goes with the rest.</summary>
    public void ForgetPersonalKey() => secrets.Delete(PersonalKeyName);

    public sealed record Reply<T>(T? Value, string? Problem = null, string? Need = null, int Status = 0)
    {
        public bool Worked => Problem is null;

        /// <summary>The server couldn't be reached (no internet, or it's off), so trying again later may work.</summary>
        public bool Unreachable => Problem == CouldNotReach;
    }

    public const string CouldNotReach = "Couldn't reach the sync server. Check the address and your internet connection.";

    public AccountSettings Settings
    {
        get => store.GetSetting<AccountSettings>(SettingName) ?? new AccountSettings();
        private set => store.SetSetting(SettingName, value);
    }

    /// <summary>Whether this PC has a sign-in kept (it may still need refreshing).</summary>
    public bool IsSignedIn => secrets.Read(RefreshName) is { Length: > 0 };

    /// <summary>Checks and keeps the server's address. Only HTTPS, except a server on this PC for testing.</summary>
    public string? UseServer(string address)
    {
        if (SyncAddress.Problem(address) is { } problem)
            return problem;
        Settings = Settings with { ServerAddress = SyncAddress.Normal(address) };
        return null;
    }

    /// <summary>How far the server's clock is ahead of this PC's (minus when behind), from its last answer; nought until then.</summary>
    public TimeSpan ServerAhead { get; private set; }

    private Uri Endpoint(string path) => new(new Uri(Settings.ServerAddress.TrimEnd('/') + "/"), path.TrimStart('/'));

    private static string DeviceName => Environment.MachineName;

    private async Task<Reply<T>> Send<T>(HttpMethod method, string path, object? body, bool signedIn, CancellationToken cancel, int tries = 0, TimeSpan? wait = null)
    {
        if (SyncAddress.Problem(Settings.ServerAddress) is { } addressProblem)
            return new Reply<T>(default, addressProblem);
        // Why the sign-in couldn't be renewed, as it is: a server that can't be reached isn't a reason to sign in again.
        if (signedIn && await EnsureAccess(cancel) is { } noAccess)
            return new Reply<T>(default, noAccess);
        var used = accessToken;
        try
        {
            using var request = new HttpRequestMessage(method, Endpoint(path));
            if (body is not null)
                request.Content = JsonContent.Create(body, body.GetType(), options: Json);
            if (signedIn)
                request.Headers.Authorization = new("Bearer", used);
            using var timed = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            timed.CancelAfter(wait ?? Wait);
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timed.Token);
            if (response.Headers.Date is { } serverTime)
                ServerAhead = serverTime - DateTimeOffset.UtcNow;
            // The access token was replaced meanwhile (the kept sign-in was refreshed elsewhere): refresh and try again. More
            // than once, as two clients in one app may take turns; a sign-in that is over stops at the refresh.
            if (signedIn && tries < TriesAtMost && response.StatusCode == System.Net.HttpStatusCode.Unauthorized)
            {
                // Another request here may have renewed it already: throwing that one away too would have them renew in turns.
                if (accessToken == used)
                    accessToken = null;
                return await Send<T>(method, path, body, signedIn, cancel, tries + 1, wait);
            }
            var text = await ReadAsync(response.Content, timed, wait ?? Wait);
            lastFailure = null;
            if (response.IsSuccessStatusCode)
                return new Reply<T>(text.Length == 0 ? default : JsonSerializer.Deserialize<T>(text, Json));
            var problem = text.Length > 0 && text.TrimStart().StartsWith('{') ? JsonSerializer.Deserialize<Problem>(text, Json) : null;
            return new Reply<T>(default, problem?.Message ?? $"The server said no ({(int)response.StatusCode}).", problem?.Need, (int)response.StatusCode);
        }
        // A timeout is a server that didn't answer; a cancel asked for by the caller goes back to them as one. An
        // IOException is a line that went down part way through the answer.
        catch (Exception e) when (e is HttpRequestException or IOException or OperationCanceledException or JsonException && !cancel.IsCancellationRequested)
        {
            // Sync tries every minute; while the internet is down the same failure is logged once, not every time.
            if (e.Message != lastFailure)
                AppLog.Write("Talking to the sync server", e);
            lastFailure = e.Message;
            return new Reply<T>(default, CouldNotReach);
        }
    }

    // The wait starts again with each piece that comes: a line that is slow isn't a server that can't be reached, and timing
    // out would only have it ask for the same megabytes again, for ever.
    private static async Task<string> ReadAsync(HttpContent content, CancellationTokenSource timed, TimeSpan wait)
    {
        await using var stream = await content.ReadAsStreamAsync(timed.Token);
        using var all = new MemoryStream();
        var piece = new byte[64 * 1024];
        while (await stream.ReadAsync(piece, timed.Token) is > 0 and var read)
        {
            all.Write(piece, 0, read);
            timed.CancelAfter(wait);
        }
        return System.Text.Encoding.UTF8.GetString(all.GetBuffer(), 0, (int)all.Length);
    }

    private const int TriesAtMost = 5;
    private const string SignInAgain = "Sign in again.";

    // One at a time, across the whole app. The server hands out a new kept sign-in with each renewal and takes an old
    // one coming back as stolen, signing the device out. Two requests renewing at once (a sync and the licence check,
    // say) would send the same one twice and do just that; so would two AccountClients in one app, as on the phone,
    // where the look for new mail in the background has its own while Ignis opens (after an update, both start
    // fresh). The one that waits then reads the kept sign-in the other just saved.
    private static readonly SemaphoreSlim renewing = new(1, 1);

    /// <summary>
    /// A fresh access token from the kept sign-in when the one in memory has (nearly) run out. Null when there is one
    /// to use; otherwise what went wrong, in the server's or the network's own words. Only the server saying the
    /// sign-in is no longer good forgets it; a server that can't be reached leaves it for the next try.
    /// </summary>
    private async Task<string?> EnsureAccess(CancellationToken cancel)
    {
        if (accessToken is not null && accessExpires > DateTimeOffset.UtcNow.AddMinutes(1))
            return null;
        await renewing.WaitAsync(cancel);
        try
        {
            // Renewed while this one waited its turn.
            if (accessToken is not null && accessExpires > DateTimeOffset.UtcNow.AddMinutes(1))
                return null;
            if (secrets.Read(RefreshName) is not { Length: > 0 } refresh)
                return SignInAgain;
            var reply = await Send<SessionInfo>(HttpMethod.Post, "api/sessions/refresh", new RefreshRequest(refresh), signedIn: false, cancel);
            if (reply.Value is not { } session)
            {
                if (reply.Problem == SignInAgain)
                    Forget();
                return reply.Problem ?? SignInAgain;
            }
            Keep(session);
            return null;
        }
        finally
        {
            renewing.Release();
        }
    }

    private void Keep(SessionInfo session)
    {
        accessToken = session.AccessToken;
        accessExpires = session.AccessExpires;
        Account = session.Account;
        secrets.Write(RefreshName, session.RefreshToken);
        Settings = Settings with { Email = session.Account.Email };
    }

    private void Forget()
    {
        accessToken = null;
        Account = null;
        EncryptionKey = null;
        secrets.Delete(RefreshName);
        secrets.Delete(WorkspaceKeyName);
    }

    /// <summary>
    /// A new account, with its own new workspace (and a new workspace key) or joining one with an invite code (whose
    /// secret half unlocks the workspace's key). Either way the key is locked with the new password and with a new
    /// recovery key, which comes back to be shown once.
    /// </summary>
    public async Task<Reply<SignedUp>> SignUpAsync(string email, string password, string? workspaceName, string? inviteCode, CancellationToken cancel = default)
    {
        if (AccountRules.EmailProblem(email) is { } emailProblem)
            return new Reply<SignedUp>(default, emailProblem);
        if (AccountRules.PasswordProblem(password, email) is { } passwordProblem)
            return new Reply<SignedUp>(default, passwordProblem);
        byte[] workspaceKey;
        string? serverPart = null, inviteCheck = null;
        if (!string.IsNullOrWhiteSpace(inviteCode))
        {
            if (WorkspaceKeys.ReadInviteCode(inviteCode) is not { } code)
                return new Reply<SignedUp>(default, "That invite code isn't complete. Copy the whole code you were given.");
            var opened = await Send<InviteOpened>(HttpMethod.Post, "api/invites/open", new OpenInviteRequest(code.ServerPart), signedIn: false, cancel);
            if (opened.Value is not { } invite)
                return new Reply<SignedUp>(default, opened.Problem);
            if (WorkspaceKeys.Unwrap(invite.WrappedKey, WorkspaceKeys.FromInviteSecret(code.Secret), WorkspaceKeys.ForInvite) is not { } key)
                return new Reply<SignedUp>(default, "That invite code isn't right. Copy the whole code you were given.");
            (workspaceKey, serverPart, inviteCheck) = (key, code.ServerPart, WorkspaceKeys.InviteCheck(code.Secret));
        }
        else
            workspaceKey = WorkspaceKeys.NewKey();
        var salt = AccountKeys.NewSalt();
        var keys = await Task.Run(() => AccountKeys.Derive(password, salt, AccountKeys.Rounds), cancel);
        var recoveryKey = WorkspaceKeys.NewRecoveryKey();
        var (recoveryLock, recoveryCheck) = WorkspaceKeys.FromRecoveryKey(WorkspaceKeys.ReadRecoveryKey(recoveryKey)!);
        var reply = await Send<SessionInfo>(HttpMethod.Post, "api/accounts",
            new SignUpRequest(AccountRules.Normal(email), Convert.ToBase64String(salt), AccountKeys.Rounds, keys.SignInKey,
                serverPart is null ? workspaceName : null, serverPart, DeviceName,
                WorkspaceKeys.Wrap(workspaceKey, keys.EncryptionKey, WorkspaceKeys.ForMember),
                WorkspaceKeys.Wrap(workspaceKey, recoveryLock, WorkspaceKeys.ForRecovery), recoveryCheck, inviteCheck),
            signedIn: false, cancel);
        if (reply.Value is not { } session)
            return new Reply<SignedUp>(default, reply.Problem, reply.Need);
        Keep(session);
        EncryptionKey = keys.EncryptionKey;
        KeepWorkspaceKey(workspaceKey);
        return new Reply<SignedUp>(new SignedUp(session.Account, recoveryKey));
    }

    /// <summary>Signs this PC in; with two-factor on, the first try answers that it needs a code.</summary>
    public async Task<Reply<AccountInfo>> SignInAsync(string email, string password, string? code = null, CancellationToken cancel = default)
    {
        if (AccountRules.EmailProblem(email) is { } emailProblem)
            return new Reply<AccountInfo>(default, emailProblem);
        var kdf = await Send<KdfInfo>(HttpMethod.Post, "api/kdf", new { email = AccountRules.Normal(email) }, signedIn: false, cancel);
        if (kdf.Value is not { } info)
            return new Reply<AccountInfo>(default, kdf.Problem);
        if (info.Rounds < AccountKeys.FewestRounds)
            return new Reply<AccountInfo>(default, "The sync server asked for weaker password protection than Ignis allows, so it wasn't trusted.");
        var keys = await Task.Run(() => AccountKeys.Derive(password, Convert.FromBase64String(info.Salt), info.Rounds), cancel);
        var reply = await Send<SessionInfo>(HttpMethod.Post, "api/sessions",
            new SignInRequest(AccountRules.Normal(email), keys.SignInKey, string.IsNullOrWhiteSpace(code) ? null : code, DeviceName), signedIn: false, cancel);
        if (reply.Value is not { } session)
            return new Reply<AccountInfo>(default, reply.Problem, reply.Need);
        // The workspace key, unlocked with this password. If it doesn't open, the server handed over something else.
        if (WorkspaceKeys.Unwrap(session.WrappedKey, keys.EncryptionKey, WorkspaceKeys.ForMember) is not { } workspaceKey)
        {
            await LeaveAsync(session, cancel);
            return new Reply<AccountInfo>(default, "The password is right, but the workspace key wouldn't open with it, so this PC isn't signed in. Nothing was changed.");
        }
        Keep(session);
        EncryptionKey = keys.EncryptionKey;
        KeepWorkspaceKey(workspaceKey);
        return new Reply<AccountInfo>(session.Account);
    }

    // Signed in, but the workspace key didn't come with it: don't stay signed in half way on the server.
    private async Task LeaveAsync(SessionInfo session, CancellationToken cancel)
    {
        accessToken = session.AccessToken;
        accessExpires = session.AccessExpires;
        await Send<object>(HttpMethod.Delete, "api/sessions/current", null, signedIn: true, cancel);
        accessToken = null;
    }

    /// <summary>
    /// A QR code that signs a phone in as this account, with no password on the phone (<see cref="PhoneSignIn"/>):
    /// the server keeps a one-time code with the workspace key locked with a new key, and the QR carries both,
    /// locked with the 8 letters to show beside it.
    /// </summary>
    public async Task<Reply<PhoneSignInCode>> PairPhoneAsync(CancellationToken cancel = default)
    {
        if (!IsSignedIn)
            return new Reply<PhoneSignInCode>(default, "Sign this PC in first.");
        if (WorkspaceKey is not { } workspaceKey)
            return new Reply<PhoneSignInCode>(default, "This PC doesn't have the workspace key. Sign out and sign in again with your password first.");
        var transferKey = WorkspaceKeys.NewKey();
        var reply = await Send<PairInfo>(HttpMethod.Post, "api/sessions/pair",
            new PairRequest(WorkspaceKeys.Wrap(workspaceKey, transferKey, WorkspaceKeys.ForPhone)), signedIn: true, cancel);
        if (reply.Value is not { } pairing)
            return new Reply<PhoneSignInCode>(default, reply.Status == 404
                ? "The sync server needs updating before it can sign a phone in." : reply.Problem);
        var email = Account?.Email ?? Settings.Email ?? "";
        return new Reply<PhoneSignInCode>(PhoneSignIn.Make(
            new PhoneSignInHandover(Settings.ServerAddress, email, pairing.Token, transferKey, MakePersonalKey()), pairing.Expires));
    }

    /// <summary>
    /// Signs the phone in with what the PC's QR code held: the server takes the one-time code and starts a session
    /// for this device, and the workspace key it kept is unlocked here with the key from the QR.
    /// </summary>
    public async Task<Reply<AccountInfo>> SignInFromPcAsync(PhoneSignInHandover handover, string deviceName, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(handover);
        if (UseServer(handover.ServerAddress) is { } problem)
            return new Reply<AccountInfo>(default, problem);
        var reply = await Send<SessionInfo>(HttpMethod.Post, "api/sessions/pair/redeem",
            new RedeemPairRequest(handover.Token, deviceName), signedIn: false, cancel);
        if (reply.Value is not { } session)
            return new Reply<AccountInfo>(default, reply.Status == 404
                ? "The sync server needs updating before it can sign a phone in." : reply.Problem, reply.Need, reply.Status);
        if (WorkspaceKeys.Unwrap(session.WrappedKey, handover.TransferKey, WorkspaceKeys.ForPhone) is not { } workspaceKey)
        {
            await LeaveAsync(session, cancel);
            return new Reply<AccountInfo>(default, "The workspace key didn't come through. On the PC, pick Put Ignis on a phone again.");
        }
        Keep(session);
        KeepWorkspaceKey(workspaceKey);
        if (handover.PersonalKey is { } personal)
            secrets.Write(PersonalKeyName, Convert.ToBase64String(personal));
        return new Reply<AccountInfo>(session.Account);
    }

    /// <summary>
    /// A forgotten password replaced with the recovery key: the workspace key is unlocked with it here, locked again
    /// with the new password, and every other PC is signed out. Nothing synced is lost. With two-factor on, the
    /// server answers that it needs a code first. A new recovery key replaces the old one and comes back to be shown once.
    /// </summary>
    public async Task<Reply<SignedUp>> RecoverAsync(string email, string recoveryKey, string newPassword, string? code = null, CancellationToken cancel = default)
    {
        if (AccountRules.EmailProblem(email) is { } emailProblem)
            return new Reply<SignedUp>(default, emailProblem);
        if (WorkspaceKeys.ReadRecoveryKey(recoveryKey) is not { } recovery)
            return new Reply<SignedUp>(default, "That isn't a whole recovery key. It's 52 letters and digits in groups of four.");
        if (AccountRules.PasswordProblem(newPassword, email) is { } passwordProblem)
            return new Reply<SignedUp>(default, passwordProblem);
        var (recoveryLock, check) = WorkspaceKeys.FromRecoveryKey(recovery);
        var locked = await Send<RecoveryLocked>(HttpMethod.Post, "api/recovery/key", new RecoveryRequest(AccountRules.Normal(email), check), signedIn: false, cancel);
        if (locked.Value is not { } wrapped)
            return new Reply<SignedUp>(default, locked.Problem);
        if (WorkspaceKeys.Unwrap(wrapped.WrappedKey, recoveryLock, WorkspaceKeys.ForRecovery) is not { } workspaceKey)
            return new Reply<SignedUp>(default, "That recovery key doesn't open this account's workspace key.");
        var salt = AccountKeys.NewSalt();
        var keys = await Task.Run(() => AccountKeys.Derive(newPassword, salt, AccountKeys.Rounds), cancel);
        var newRecoveryKey = WorkspaceKeys.NewRecoveryKey();
        var (newLock, newCheck) = WorkspaceKeys.FromRecoveryKey(WorkspaceKeys.ReadRecoveryKey(newRecoveryKey)!);
        var reply = await Send<SessionInfo>(HttpMethod.Post, "api/recovery/reset",
            new ResetRequest(AccountRules.Normal(email), check, Convert.ToBase64String(salt), AccountKeys.Rounds, keys.SignInKey,
                WorkspaceKeys.Wrap(workspaceKey, keys.EncryptionKey, WorkspaceKeys.ForMember), DeviceName,
                WorkspaceKeys.Wrap(workspaceKey, newLock, WorkspaceKeys.ForRecovery), newCheck, string.IsNullOrWhiteSpace(code) ? null : code.Trim()),
            signedIn: false, cancel);
        if (reply.Value is not { } session)
            return new Reply<SignedUp>(default, reply.Problem, reply.Need);
        Keep(session);
        EncryptionKey = keys.EncryptionKey;
        KeepWorkspaceKey(workspaceKey);
        return new Reply<SignedUp>(new SignedUp(session.Account, newRecoveryKey));
    }

    /// <summary>The account as the server has it now (workspace, members, two-factor).</summary>
    public async Task<Reply<AccountInfo>> RefreshAccountAsync(CancellationToken cancel = default)
    {
        var reply = await Send<AccountInfo>(HttpMethod.Get, "api/account", null, signedIn: true, cancel);
        if (reply.Value is { } account)
            Account = account;
        return reply;
    }

    public async Task SignOutAsync(CancellationToken cancel = default)
    {
        if (IsSignedIn)
            await Send<object>(HttpMethod.Delete, "api/sessions/current", null, signedIn: true, cancel);
        Forget();
    }

    /// <summary>
    /// Signs out here at once, which needs no connection, and tells the server after: the task handed back is that
    /// telling, for whoever wants to wait for it. A server that can't be reached is left be, as its copy of the sign-in
    /// can't be used without what was just forgotten here and runs out by itself. For the phone, where a line that
    /// hangs would otherwise leave Sign out looking as if it did nothing.
    /// </summary>
    public Task SignOutHereFirstAsync(CancellationToken cancel = default)
    {
        var token = accessToken is not null && accessExpires > DateTimeOffset.UtcNow.AddMinutes(1) ? accessToken : null;
        var refresh = secrets.Read(RefreshName);
        Forget();
        return TellSignedOutAsync(token, refresh, cancel);
    }

    // With what was held a moment ago, as none of it is kept any more: nothing this is answered is kept either.
    private async Task TellSignedOutAsync(string? token, string? refresh, CancellationToken cancel)
    {
        if (SyncAddress.Problem(Settings.ServerAddress) is not null)
            return;
        using var timed = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timed.CancelAfter(Wait + Wait);
        try
        {
            if (token is null && refresh is { Length: > 0 })
            {
                using var asked = new HttpRequestMessage(HttpMethod.Post, Endpoint("api/sessions/refresh")) { Content = JsonContent.Create(new RefreshRequest(refresh), options: Json) };
                using var answered = await http.SendAsync(asked, timed.Token);
                if (answered.IsSuccessStatusCode)
                    token = (await answered.Content.ReadFromJsonAsync<SessionInfo>(Json, timed.Token))?.AccessToken;
            }
            if (token is null)
                return;
            using var request = new HttpRequestMessage(HttpMethod.Delete, Endpoint("api/sessions/current"));
            request.Headers.Authorization = new("Bearer", token);
            using var response = await http.SendAsync(request, timed.Token);
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException or ObjectDisposedException && !cancel.IsCancellationRequested)
        {
            AppLog.Write("Telling the sync server about signing out", e);
        }
    }

    /// <summary>Signs out every other PC on this account; this one stays signed in.</summary>
    public async Task<Reply<bool>> SignOutOtherPcsAsync(CancellationToken cancel = default)
    {
        var reply = await Send<object>(HttpMethod.Post, "api/sessions/others/sign-out", new { }, signedIn: true, cancel);
        return new Reply<bool>(reply.Worked, reply.Problem);
    }

    /// <summary>
    /// A new password while signed in: the current one proves it's you, the workspace key is locked again with the
    /// new one here (the server never sees either), and every other PC is signed out. The recovery key stays.
    /// </summary>
    public async Task<Reply<bool>> ChangePasswordAsync(string currentPassword, string newPassword, CancellationToken cancel = default)
    {
        // Started without internet, the account hasn't been read yet, though this PC is signed in.
        if (Account is null && IsSignedIn && await RefreshAccountAsync(cancel) is { Worked: false } unread)
            return new Reply<bool>(false, unread.Problem);
        if (Account is not { } account)
            return new Reply<bool>(false, "Sign in first.");
        if (WorkspaceKey is not { } workspaceKey)
            return new Reply<bool>(false, "This PC doesn't have the workspace key. Sign out and sign in again with your password first.");
        if (AccountRules.PasswordProblem(newPassword, account.Email) is { } problem)
            return new Reply<bool>(false, problem);
        var kdf = await Send<KdfInfo>(HttpMethod.Post, "api/kdf", new { email = account.Email }, signedIn: false, cancel);
        if (kdf.Value is not { } info)
            return new Reply<bool>(false, kdf.Problem);
        if (info.Rounds < AccountKeys.FewestRounds)
            return new Reply<bool>(false, "The sync server asked for weaker password protection than Ignis allows, so it wasn't trusted.");
        var current = await Task.Run(() => AccountKeys.Derive(currentPassword, Convert.FromBase64String(info.Salt), info.Rounds), cancel);
        var salt = AccountKeys.NewSalt();
        var keys = await Task.Run(() => AccountKeys.Derive(newPassword, salt, AccountKeys.Rounds), cancel);
        var reply = await Send<object>(HttpMethod.Post, "api/account/password",
            new ChangePasswordRequest(current.SignInKey, Convert.ToBase64String(salt), AccountKeys.Rounds, keys.SignInKey,
                WorkspaceKeys.Wrap(workspaceKey, keys.EncryptionKey, WorkspaceKeys.ForMember)),
            signedIn: true, cancel);
        if (!reply.Worked)
            return new Reply<bool>(false, reply.Problem);
        EncryptionKey = keys.EncryptionKey;
        return new Reply<bool>(true);
    }

    /// <summary>
    /// The owner takes someone out of the workspace: they can't sign in or sync any more, and any invite still open
    /// is cancelled. What they synced before stays on their PC.
    /// </summary>
    public async Task<Reply<AccountInfo>> RemoveMemberAsync(string email, CancellationToken cancel = default)
    {
        var reply = await Send<AccountInfo>(HttpMethod.Post, "api/workspace/members/remove", new RemoveMemberRequest(email), signedIn: true, cancel);
        if (reply.Value is { } account)
            Account = account;
        return reply;
    }

    public Task<Reply<TwoFactorSetup>> StartTwoFactorAsync(CancellationToken cancel = default) =>
        Send<TwoFactorSetup>(HttpMethod.Post, "api/two-factor", new { }, signedIn: true, cancel);

    public async Task<Reply<RecoveryCodes>> ConfirmTwoFactorAsync(string code, CancellationToken cancel = default)
    {
        var reply = await Send<RecoveryCodes>(HttpMethod.Post, "api/two-factor/confirm", new CodeRequest(code), signedIn: true, cancel);
        if (reply.Worked)
            await RefreshAccountAsync(cancel);
        return reply;
    }

    public async Task<Reply<object>> StopTwoFactorAsync(string code, CancellationToken cancel = default)
    {
        var reply = await Send<object>(HttpMethod.Post, "api/two-factor/off", new CodeRequest(code), signedIn: true, cancel);
        if (reply.Worked)
            await RefreshAccountAsync(cancel);
        return reply;
    }

    /// <summary>
    /// An invite code for your partner: the server's half, then a secret half that unlocks the workspace key and is
    /// never sent to the server. Give the whole code to your partner.
    /// </summary>
    public async Task<Reply<InviteInfo>> InviteAsync(CancellationToken cancel = default)
    {
        if (WorkspaceKey is not { } workspaceKey)
            return new Reply<InviteInfo>(default, "Sign in again on this PC first, so it has the workspace key to share.");
        var secret = WorkspaceKeys.NewInviteSecret();
        var reply = await Send<InviteInfo>(HttpMethod.Post, "api/workspace/invites",
            new InviteRequest(WorkspaceKeys.Wrap(workspaceKey, WorkspaceKeys.FromInviteSecret(secret), WorkspaceKeys.ForInvite), WorkspaceKeys.InviteCheck(secret)),
            signedIn: true, cancel);
        return reply.Value is { } invite
            ? new Reply<InviteInfo>(invite with { Code = WorkspaceKeys.InviteCode(invite.Code, secret) })
            : reply;
    }

    private const string LicenceName = "licence";
    // A key handed in (tests) is always checked against; the app's own only while licences are switched on.
    private readonly string licenceKey = licencePublicKey ?? (LicenceKey.Checked ? LicenceKey.Public : "");

    /// <summary>Whether this copy of the app checks licences: they are switched on and it has the server's public key built in.</summary>
    public bool ChecksLicences => licenceKey.Length > 0;

    /// <summary>
    /// The licence kept on this PC, checked again each time it's read: signed by the server, for this workspace, and
    /// not from the future (a PC clock wound back doesn't stretch it). Null when there's none or it doesn't check out.
    /// </summary>
    public Licence? Licence => store.GetSetting<KeptLicence>(LicenceName) is { } kept && Licences.Read(kept.Token, licenceKey) is { } licence
        && Account is { } account && licence.WorkspaceId == account.Workspace.Id && !ClockWoundBack(licence)
            ? licence : null;

    private const string LatestSeenName = "licence-latest-seen";

    /// <summary>
    /// Whether this PC's clock is behind a time it has already seen: when the licence was issued, or the latest time
    /// it was read. Remembers the latest time each read, so winding the clock back doesn't bring back an older day.
    /// </summary>
    private bool ClockWoundBack(Licence licence)
    {
        var now = DateTimeOffset.UtcNow;
        var seen = store.GetSetting<DateTimeOffset?>(LatestSeenName) ?? DateTimeOffset.MinValue;
        if (now + TimeSpan.FromHours(1) < (licence.Issued > seen ? licence.Issued : seen))
            return true;
        if (now > seen)
            store.SetSetting<DateTimeOffset?>(LatestSeenName, now);
        return false;
    }

    /// <summary>
    /// Fetches the workspace's licence when the one kept is older than <paramref name="every"/> (or there's none),
    /// and keeps it only if it's signed by the server's key and for this workspace.
    /// </summary>
    public async Task<Reply<Licence>> RefreshLicenceAsync(TimeSpan every, DateTimeOffset now, CancellationToken cancel = default)
    {
        if (!ChecksLicences)
            return new Reply<Licence>(default, "Licences aren't set up in this copy of Ignis yet.");
        if (store.GetSetting<KeptLicence>(LicenceName) is { } kept && now - kept.Fetched < every && Licence is { } fresh)
            return new Reply<Licence>(fresh);
        var reply = await Send<LicenceReply>(HttpMethod.Get, "api/licence", null, signedIn: true, cancel);
        if (reply.Value is not { } signed)
            return new Reply<Licence>(Licence, reply.Problem);
        if (Licences.Read(signed.Token, licenceKey) is not { } licence || Account is not { } account || licence.WorkspaceId != account.Workspace.Id)
            return new Reply<Licence>(Licence, "The licence from the server didn't check out.");
        store.SetSetting(LicenceName, new KeptLicence(signed.Token, now));
        return new Reply<Licence>(licence);
    }

    /// <summary>Sends locked records to the workspace on the server.</summary>
    public Task<Reply<PushReply>> PushAsync(IReadOnlyList<SyncRecord> records, CancellationToken cancel = default) =>
        Send<PushReply>(HttpMethod.Post, "api/sync/push", new PushRequest(records), signedIn: true, cancel, wait: Wait + GoingUp(records));

    /// <summary>The slowest line a push is waited for, in bytes a second: a poor cell connection.</summary>
    private const int SlowestLine = 16_000;

    private static TimeSpan GoingUp(IReadOnlyList<SyncRecord> records) =>
        TimeSpan.FromSeconds(records.Sum(r => (double)r.Payload.Length) / SlowestLine);

    /// <summary>Locked records changed on the server since the cursor.</summary>
    public Task<Reply<PullReply>> PullAsync(long since, string? mark = null, CancellationToken cancel = default) =>
        Send<PullReply>(HttpMethod.Post, "api/sync/pull", new PullRequest(since, PullAtMost, mark), signedIn: true, cancel, wait: PullWait);

    /// <summary>When Ignis was last used on this PC; the server notes too that it's open now.</summary>
    public Task<Reply<object>> SendActivityAsync(DateTimeOffset? lastUsed, CancellationToken cancel = default) =>
        Send<object>(HttpMethod.Post, "api/activity", new ActivityRequest(lastUsed), signedIn: true, cancel);

    /// <summary>When each person in the workspace last used Ignis: only the workspace's owner is told.</summary>
    public Task<Reply<TeamActivity>> TeamActivityAsync(CancellationToken cancel = default) =>
        Send<TeamActivity>(HttpMethod.Get, "api/workspace/activity", null, signedIn: true, cancel);

    /// <summary>What the workspace takes on the sync server: only the workspace's owner is told.</summary>
    public Task<Reply<Webignite.Core.Sync.ServerSpace>> ServerSpaceAsync(CancellationToken cancel = default) =>
        Send<Webignite.Core.Sync.ServerSpace>(HttpMethod.Get, "api/workspace/space", null, signedIn: true, cancel);

    /// <summary>Takes parts of old files off the sync server (the owner only, a few hundred at a time).</summary>
    public Task<Reply<Webignite.Core.Sync.ClearReply>> ClearPartsAsync(Webignite.Core.Sync.ClearRequest request, CancellationToken cancel = default) =>
        Send<Webignite.Core.Sync.ClearReply>(HttpMethod.Post, "api/workspace/clear", request, signedIn: true, cancel);

    /// <summary>Asks the sync server to give the space freed by a clear back to its disk.</summary>
    public Task<Reply<object>> CompactServerAsync(CancellationToken cancel = default) =>
        Send<object>(HttpMethod.Post, "api/workspace/compact", new { }, signedIn: true, cancel);

    /// <summary>The next number in a list of the workspace's (<see cref="Webignite.Core.Documents.SharedNumbers"/>).</summary>
    public Task<Reply<NumberReply>> NextNumberAsync(NumberRequest request, CancellationToken cancel = default) =>
        Send<NumberReply>(HttpMethod.Post, "api/numbers/next", request, signedIn: true, cancel);

    public void Dispose()
    {
        http.Dispose();
        if (EncryptionKey is { } key)
            System.Security.Cryptography.CryptographicOperations.ZeroMemory(key);
    }
}
