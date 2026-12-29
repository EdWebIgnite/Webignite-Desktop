using System.Security.Cryptography;
using System.Text;
using Webignite.Core.Accounts;
using Webignite.Core.Phone;

namespace Webignite.Server;

/// <summary>
/// The server's own secret (from the environment, never from the repository): it seals two-factor secrets in the
/// database and makes believable password salts for emails that have no account, so the server doesn't give away
/// who has one.
/// </summary>
public sealed class ServerKeys(byte[] secret)
{
    private readonly byte[] sealKey = HKDF.Expand(HashAlgorithmName.SHA256, secret, 32, Encoding.UTF8.GetBytes("seal"));
    private readonly byte[] saltKey = HKDF.Expand(HashAlgorithmName.SHA256, secret, 32, Encoding.UTF8.GetBytes("salt"));

    public string Seal(string text)
    {
        var nonce = RandomNumberGenerator.GetBytes(12);
        var plain = Encoding.UTF8.GetBytes(text);
        var cipher = new byte[plain.Length];
        var tag = new byte[16];
        using (var aes = new AesGcm(sealKey, 16))
            aes.Encrypt(nonce, plain, cipher, tag);
        return Convert.ToBase64String([.. nonce, .. tag, .. cipher]);
    }

    public string Open(string sealedText)
    {
        var all = Convert.FromBase64String(sealedText);
        var plain = new byte[all.Length - 28];
        using (var aes = new AesGcm(sealKey, 16))
            aes.Decrypt(all.AsSpan(0, 12), all.AsSpan(28), all.AsSpan(12, 16), plain);
        return Encoding.UTF8.GetString(plain);
    }

    /// <summary>The same made-up salt for an unknown email every time, so asking twice gives nothing away.</summary>
    public string FakeSalt(string email) =>
        Convert.ToBase64String(HMACSHA256.HashData(saltKey, Encoding.UTF8.GetBytes(email))[..AccountKeys.SaltBytes]);
}

/// <summary>A result for the endpoints: a value, or an HTTP status with a problem in plain words.</summary>
public sealed record Result<T>(T? Value, int Status = 200, Problem? Problem = null);

/// <summary>Making a failed <see cref="Result{T}"/>.</summary>
public static class Outcome
{
    public static Result<T> Fail<T>(int status, string message, string? need = null) => new(default, status, new Problem(message, need));
}

/// <summary>
/// Accounts on the sync server. The server never sees a password: the app sends a sign-in key made from it (see
/// <see cref="AccountKeys"/>), which is stored only as a slow hash. Too many wrong tries lock the account for a
/// while; two-factor codes work once; each device's refresh token works once, and an old one used again signs
/// that device out, as someone else may have it.
/// </summary>
public sealed class AccountService(ServerStore store, ServerKeys keys, TimeProvider clock, int signUpsPerDay = 20)
{
    /// <summary>How long a device can keep refreshing before it has to sign in again with the password.</summary>
    public static readonly TimeSpan LongestSession = TimeSpan.FromDays(90);

    public static readonly TimeSpan AccessLife = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan RefreshLife = TimeSpan.FromDays(30);
    public static readonly TimeSpan InviteLife = TimeSpan.FromDays(7);
    public static readonly TimeSpan LockFor = TimeSpan.FromMinutes(15);

    /// <summary>Wrong tries from one address before that address is kept out of the account for <see cref="LockFor"/>.</summary>
    public const int TriesBeforeLock = 10;

    /// <summary>
    /// Wrong tries from everywhere together before the whole account is locked for a while: high, so someone guessing
    /// from one place can't lock the owner out, but a guess spread over many addresses still stops.
    /// </summary>
    public const int TriesBeforeLockEverywhere = 100;
    private const int KeyHashRounds = 100_000;

    private const string WrongDetails = "That email and password don't match an account.";

    private DateTimeOffset Now => clock.GetUtcNow();

    private static string NewId() => Guid.CreateVersion7().ToString("N");

    private static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private static string NewToken() => Base64Url(RandomNumberGenerator.GetBytes(32));

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] KeyHash(string signInKey, byte[] salt) =>
        Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(signInKey), salt, KeyHashRounds, HashAlgorithmName.SHA256, 32);

    private static bool Usable(string? signInKey) => signInKey is { Length: >= 40 and <= 100 };

    private static string Device(string? name) => string.IsNullOrWhiteSpace(name) ? "A PC" : name.Trim()[..Math.Min(name.Trim().Length, 80)];

    /// <summary>How to stretch the password for an email; made up (but always the same) for an email with no account.</summary>
    public KdfInfo Kdf(string email)
    {
        var normal = AccountRules.Normal(email);
        return store.AccountByEmail(normal) is { } account
            ? new KdfInfo(account.Salt, account.Rounds)
            : new KdfInfo(keys.FakeSalt(normal), AccountKeys.Rounds);
    }

    public Result<SessionInfo> SignUp(SignUpRequest request)
    {
        if (AccountRules.EmailProblem(request.Email) is { } emailProblem)
            return Outcome.Fail<SessionInfo>(400, emailProblem);
        if (!Usable(request.SignInKey) || request.Rounds < AccountKeys.FewestRounds || request.Rounds > 10_000_000
            || !IsSalt(request.Salt) || !Locked(request.WrappedKey) || !Locked(request.RecoveryWrappedKey) || !Usable(request.RecoveryCheck))
            return Outcome.Fail<SessionInfo>(400, "Something was missing from the sign-up. Update Webignite and try again.");
        var email = AccountRules.Normal(request.Email);
        string workspaceId, role;
        string? newName = null, inviteHash = null;
        if (request.InviteCode is { Length: > 0 } code)
        {
            inviteHash = Hash(InviteCodes.Normal(code));
            // The server's half alone isn't enough: the check made from the secret half has to match too.
            if (store.OpenInvite(inviteHash, Now) is not { } invited || invited.SecretCheck is not { } check
                || !Usable(request.InviteCheck) || !Same(Hash(request.InviteCheck!), check))
                return Outcome.Fail<SessionInfo>(400, "That invite code isn't right, or it has expired or been used. Ask for a new one.");
            (workspaceId, role) = (invited.WorkspaceId, AccountRoles.Member);
            if (store.Members(workspaceId).Count >= AccountRules.MostPeople)
                return Outcome.Fail<SessionInfo>(409, AccountRules.WorkspaceFull);
        }
        else
        {
            if (store.WorkspacesSince(Now.AddDays(-1)) >= signUpsPerDay)
                return Outcome.Fail<SessionInfo>(429, "This server isn't taking new accounts right now. Try again tomorrow.");
            newName = string.IsNullOrWhiteSpace(request.WorkspaceName) ? "My workspace" : request.WorkspaceName.Trim()[..Math.Min(request.WorkspaceName.Trim().Length, 100)];
            (workspaceId, role) = (NewId(), AccountRoles.Owner);
        }
        var keySalt = RandomNumberGenerator.GetBytes(16);
        var account = new ServerStore.Account(NewId(), email, request.Salt, request.Rounds, KeyHash(request.SignInKey, keySalt), keySalt,
            null, null, -1, 0, null, request.RecoveryWrappedKey, Hash(request.RecoveryCheck));
        if (!store.AddAccount(account, workspaceId, newName, role, inviteHash, request.WrappedKey, Now))
            return Outcome.Fail<SessionInfo>(409, inviteHash is null
                ? "There's already an account for that email. Sign in instead."
                : "There's already an account for that email, or the invite was used meanwhile.");
        return new Result<SessionInfo>(StartSession(account.Id, request.DeviceName));
    }

    // A locked key as the app sends it: Base64 of 12 + 16 + 32 bytes (a little room either way).
    private static bool Locked(string? text)
    {
        try
        {
            return text is { Length: < 200 } && Convert.FromBase64String(text).Length is >= 60 and <= 80;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static bool IsSalt(string text)
    {
        try
        {
            return Convert.FromBase64String(text).Length == AccountKeys.SaltBytes;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    public Result<SessionInfo> SignIn(SignInRequest request, string address = "unknown")
    {
        if (!Usable(request.SignInKey))
            return Outcome.Fail<SessionInfo>(401, WrongDetails);
        if (store.AccountByEmail(AccountRules.Normal(request.Email ?? "")) is not { } account)
        {
            // The same slow work as a real check, so how long the answer takes doesn't show who has an account.
            _ = KeyHash(request.SignInKey!, Encoding.UTF8.GetBytes(keys.FakeSalt(AccountRules.Normal(request.Email ?? ""))));
            return Outcome.Fail<SessionInfo>(401, WrongDetails);
        }
        if (LockedOut(account, address))
            return Outcome.Fail<SessionInfo>(429, TooManyTries);
        if (!CryptographicOperations.FixedTimeEquals(KeyHash(request.SignInKey, account.KeySalt), account.KeyHash))
            return Failed(account, address);
        long? step = null;
        if (account.Totp is { } sealedSecret)
        {
            if (string.IsNullOrWhiteSpace(request.Code))
                return Outcome.Fail<SessionInfo>(401, "Type the code from your authenticator app.", Needs.Code);
            step = Totp.Verify(keys.Open(sealedSecret), request.Code, Now, account.TotpLast);
            if (step is null && !store.UseRecoveryCode(account.Id, Hash(RecoveryCodeText.Normal(request.Code))))
                return Failed(account, address, "That code isn't right. Use the newest code from your authenticator app, or one of your recovery codes.", Needs.Code);
        }
        if (!store.SignInWorked(account.Id, step))
            return Failed(account, address, "That code was used already. Wait for the next one from your authenticator app.", Needs.Code);
        store.ClearFailuresFrom(account.Id, address);
        return new Result<SessionInfo>(StartSession(account.Id, request.DeviceName));
    }

    private const string TooManyTries = "Too many wrong tries. Wait a quarter of an hour and try again.";

    private bool LockedOut(ServerStore.Account account, string address) =>
        (account.LockedUntil is { } locked && locked > Now) || (store.LockedFrom(account.Id, address) is { } here && here > Now);

    private Result<SessionInfo> Failed(ServerStore.Account account, string address, string message = WrongDetails, string? need = null)
    {
        store.FailedFrom(account.Id, address, TriesBeforeLock, Now + LockFor);
        store.SignInFailed(account.Id, TriesBeforeLockEverywhere, Now + LockFor);
        return Outcome.Fail<SessionInfo>(401, message, need);
    }

    private static bool Same(string a, string b) => CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));

    private SessionInfo StartSession(string accountId, string? device)
    {
        var (access, refresh) = (NewToken(), NewToken());
        var session = new ServerStore.Session(NewId(), accountId, Device(device), Now + AccessLife, Now + RefreshLife);
        store.AddSession(session, Hash(access), Hash(refresh), Now);
        return new SessionInfo(access, refresh, session.AccessExpires, Info(accountId), store.MembershipOf(accountId)!.WrappedKey);
    }

    public Result<SessionInfo> Refresh(RefreshRequest request)
    {
        var hash = Hash(request.RefreshToken ?? "");
        // The answer to its last swap may never have arrived (the line dropped, the PC slept): while nothing from that
        // swap was used, the device may make it again.
        var again = store.SessionByUnansweredRefresh(hash);
        if ((again ?? store.SessionByRefresh(hash)) is not { } session)
        {
            // An old refresh token used again: someone may have copied it, so that device is signed out.
            if (store.SessionByOldRefresh(hash) is { } taken)
                store.RemoveSession(taken.Id);
            return Outcome.Fail<SessionInfo>(401, "Sign in again.");
        }
        if (session.RefreshExpires <= Now || (session.Created != default && session.Created + LongestSession <= Now))
        {
            store.RemoveSession(session.Id);
            return Outcome.Fail<SessionInfo>(401, "Sign in again.");
        }
        var (access, refresh) = (NewToken(), NewToken());
        if (!(again is null
                ? store.RotateSession(session.Id, hash, Hash(access), Now + AccessLife, Hash(refresh), Now + RefreshLife)
                : store.RotateSessionAgain(session.Id, hash, Hash(access), Now + AccessLife, Hash(refresh), Now + RefreshLife)))
            return Outcome.Fail<SessionInfo>(401, "Sign in again.");
        return new Result<SessionInfo>(new SessionInfo(access, refresh, Now + AccessLife, Info(session.AccountId), store.MembershipOf(session.AccountId)!.WrappedKey));
    }

    /// <summary>The device behind an access token, while it's still good.</summary>
    public ServerStore.Session? Authenticate(string? accessToken)
    {
        if (accessToken is not { Length: > 0 } || store.SessionByAccess(Hash(accessToken)) is not { } session || session.AccessExpires <= Now)
            return null;
        if (!session.Confirmed)
            store.ConfirmSession(session.Id);
        return session;
    }

    public void SignOut(ServerStore.Session session) => store.RemoveSession(session.Id);

    public AccountInfo Info(string accountId)
    {
        var account = store.AccountById(accountId)!;
        var membership = store.MembershipOf(accountId)!;
        return new AccountInfo(account.Id, account.Email, account.Totp is not null,
            new WorkspaceInfo(membership.WorkspaceId, membership.Name, membership.Role,
                [.. store.Members(membership.WorkspaceId).Select(m => new MemberInfo(m.Email, m.Role))]));
    }

    // Two-factor

    public Result<TwoFactorSetup> StartTwoFactor(string accountId)
    {
        var account = store.AccountById(accountId)!;
        if (account.Totp is not null)
            return Outcome.Fail<TwoFactorSetup>(409, "Two-factor is on already.");
        var secret = Totp.NewSecret();
        store.SetTotpPending(accountId, keys.Seal(secret));
        return new Result<TwoFactorSetup>(new TwoFactorSetup(secret, Totp.Uri(secret, account.Email)));
    }

    public Result<RecoveryCodes> ConfirmTwoFactor(string accountId, string code)
    {
        var account = store.AccountById(accountId)!;
        if (account.TotpPending is not { } pending)
            return Outcome.Fail<RecoveryCodes>(409, "Start setting up two-factor first.");
        var secret = keys.Open(pending);
        if (Totp.Verify(secret, code, Now) is not { } step)
            return Outcome.Fail<RecoveryCodes>(400, "That code isn't right. Check the time on your phone is set automatically, and use the newest code.");
        var codes = Enumerable.Range(0, 8).Select(_ => RecoveryCodeText.New()).ToList();
        store.SetTotp(accountId, keys.Seal(secret), step, codes.Select(c => Hash(RecoveryCodeText.Normal(c))));
        return new Result<RecoveryCodes>(new RecoveryCodes(codes));
    }

    /// <summary>Two-factor off, with a current code to prove it's you; every other device is signed out.</summary>
    public Result<bool> StopTwoFactor(ServerStore.Session session, string code, string address = "unknown")
    {
        var account = store.AccountById(session.AccountId)!;
        if (account.Totp is not { } sealedSecret)
            return new Result<bool>(true);
        if (store.LockedFrom(account.Id, address) is { } here && here > Now)
            return Outcome.Fail<bool>(429, TooManyTries);
        if (Totp.Verify(keys.Open(sealedSecret), code, Now, account.TotpLast) is null && !store.UseRecoveryCode(account.Id, Hash(RecoveryCodeText.Normal(code))))
        {
            store.FailedFrom(account.Id, address, TriesBeforeLock, Now + LockFor);
            return Outcome.Fail<bool>(400, "That code isn't right.");
        }
        store.ClearFailuresFrom(account.Id, address);
        store.SetTotp(account.Id, null, -1, []);
        store.RemoveSessionsOf(account.Id, keep: session.Id);
        return new Result<bool>(true);
    }

    /// <summary>Signs out every other device of this account; this one stays signed in.</summary>
    public void SignOutOthers(ServerStore.Session session) => store.RemoveSessionsOf(session.AccountId, keep: session.Id);

    /// <summary>
    /// A signed-in PC signing a phone in: a one-time code for the phone, which works once within
    /// <see cref="PhoneSignIn.Lasts"/>, kept with the workspace key locked with a key only the PC's QR code carries.
    /// The PC got past the password and two-factor already, so the phone needs neither.
    /// </summary>
    public Result<PairInfo> StartPairing(ServerStore.Session session, string? wrappedKey)
    {
        if (!Locked(wrappedKey))
            return Outcome.Fail<PairInfo>(400, "Something was missing. Update Ignis on the PC and try again.");
        var token = NewToken();
        var expires = Now + PhoneSignIn.Lasts;
        store.AddPairing(Hash(token), session.AccountId, wrappedKey!, expires, Now);
        return new Result<PairInfo>(new PairInfo(token, expires));
    }

    /// <summary>
    /// The phone using its one-time code: a new signed-in device, like a sign-in with the password. The session's
    /// wrapped key is the workspace key as the PC locked it for the phone.
    /// </summary>
    public Result<SessionInfo> RedeemPairing(RedeemPairRequest request)
    {
        if (request.Token is not { Length: > 0 and < 100 } token || store.TakePairing(Hash(token), Now) is not { } pairing
            || store.MembershipOf(pairing.AccountId) is null)
            return Outcome.Fail<SessionInfo>(401, "That QR code has been used or has run out. On the PC, pick Put Ignis on a phone again.");
        return new Result<SessionInfo>(StartSession(pairing.AccountId, request.DeviceName) with { WrappedKey = pairing.WrappedKey });
    }

    /// <summary>
    /// A new password while signed in, proved with the current one. Every other device is signed out; the recovery
    /// key and two-factor stay as they are.
    /// </summary>
    public Result<bool> ChangePassword(ServerStore.Session session, ChangePasswordRequest request, string address = "unknown")
    {
        var account = store.AccountById(session.AccountId)!;
        if (!Usable(request.CurrentSignInKey) || !Usable(request.SignInKey) || request.Rounds < AccountKeys.FewestRounds || request.Rounds > 10_000_000
            || !IsSalt(request.Salt) || !Locked(request.WrappedKey))
            return Outcome.Fail<bool>(400, "Something was missing. Update Webignite and try again.");
        if (store.LockedFrom(account.Id, address) is { } here && here > Now)
            return Outcome.Fail<bool>(429, TooManyTries);
        if (!CryptographicOperations.FixedTimeEquals(KeyHash(request.CurrentSignInKey, account.KeySalt), account.KeyHash))
        {
            store.FailedFrom(account.Id, address, TriesBeforeLock, Now + LockFor);
            return Outcome.Fail<bool>(401, "That isn't your current password.");
        }
        var keySalt = RandomNumberGenerator.GetBytes(16);
        store.ChangePassword(account.Id, request.Salt, request.Rounds, KeyHash(request.SignInKey, keySalt), keySalt, request.WrappedKey, session.Id);
        return new Result<bool>(true);
    }

    /// <summary>
    /// The owner takes someone out of the workspace: their account and devices go, so they can't sign in or sync any
    /// more, and any invite still open is cancelled.
    /// </summary>
    public Result<AccountInfo> RemoveMember(string accountId, string? email)
    {
        if (store.MembershipOf(accountId) is not { Role: AccountRoles.Owner } membership)
            return Outcome.Fail<AccountInfo>(403, "Only the workspace's owner can take people out of it.");
        var normal = AccountRules.Normal(email ?? "");
        if (store.AccountById(accountId)!.Email == normal)
            return Outcome.Fail<AccountInfo>(400, "You can't take yourself out of your own workspace.");
        if (!store.RemoveMember(membership.WorkspaceId, normal, Now))
            return Outcome.Fail<AccountInfo>(404, "There's nobody with that email in the workspace.");
        return new Result<AccountInfo>(Info(accountId));
    }

    // Invites

    /// <summary>An invite carrying the workspace key locked with the invite's secret half, which only the app knows.</summary>
    public Result<InviteInfo> Invite(string accountId, string? wrappedKey, string? secretCheck)
    {
        if (store.MembershipOf(accountId) is not { Role: AccountRoles.Owner } membership)
            return Outcome.Fail<InviteInfo>(403, "Only the workspace's owner can invite people.");
        if (!Locked(wrappedKey) || !Usable(secretCheck))
            return Outcome.Fail<InviteInfo>(400, "Something was missing from the invite. Update Webignite and try again.");
        if (store.Members(membership.WorkspaceId).Count >= AccountRules.MostPeople)
            return Outcome.Fail<InviteInfo>(409, AccountRules.WorkspaceFull);
        var code = InviteCodes.New();
        var expires = Now + InviteLife;
        store.AddInvite(Hash(InviteCodes.Normal(code)), membership.WorkspaceId, accountId, expires, wrappedKey!, Hash(secretCheck!));
        return new Result<InviteInfo>(new InviteInfo(code, expires));
    }

    /// <summary>What an invite brings before signing up: the workspace's name and its key, still locked.</summary>
    public Result<InviteOpened> OpenInvite(string? code) =>
        store.OpenInvite(Hash(InviteCodes.Normal(code ?? "")), Now) is { } invite
            ? new Result<InviteOpened>(new InviteOpened(invite.WorkspaceName, invite.WrappedKey))
            : Outcome.Fail<InviteOpened>(400, "That invite code isn't right, or it has expired or been used. Ask for a new one.");

    // Recovery: a forgotten password replaced with the recovery key, without losing anything synced.

    private const string WrongRecovery = "That email and recovery key don't match an account.";

    private ServerStore.Account? Recovering(string? email, string? check) =>
        Usable(check) && store.AccountByEmail(AccountRules.Normal(email ?? "")) is { } account
            && Same(Hash(check!), account.RecoveryHash)
            ? account : null;

    public Result<RecoveryLocked> RecoveryKey(RecoveryRequest request) =>
        Recovering(request.Email, request.Check) is { } account
            ? new Result<RecoveryLocked>(new RecoveryLocked(account.RecoveryWrapped))
            : Outcome.Fail<RecoveryLocked>(401, WrongRecovery);

    /// <summary>
    /// A new password: every device is signed out, and this one signed in. With two-factor on, a code from the phone
    /// (or a recovery code) is needed too, so the recovery key alone isn't enough. The recovery key is replaced, so an
    /// old copy of it stops working. Two-factor stays as it was.
    /// </summary>
    public Result<SessionInfo> Reset(ResetRequest request, string address = "unknown")
    {
        if (Recovering(request.Email, request.Check) is not { } account)
            return Outcome.Fail<SessionInfo>(401, WrongRecovery);
        if (!Usable(request.SignInKey) || request.Rounds < AccountKeys.FewestRounds || request.Rounds > 10_000_000 || !IsSalt(request.Salt) || !Locked(request.WrappedKey)
            || !Locked(request.NewRecoveryWrappedKey) || !Usable(request.NewRecoveryCheck))
            return Outcome.Fail<SessionInfo>(400, "Something was missing. Update Webignite and try again.");
        if (account.Totp is { } sealedSecret)
        {
            if (LockedOut(account, address))
                return Outcome.Fail<SessionInfo>(429, TooManyTries);
            if (string.IsNullOrWhiteSpace(request.Code))
                return Outcome.Fail<SessionInfo>(401, "Two-factor is on: type the code from your authenticator app, or one of your recovery codes.", Needs.Code);
            var step = Totp.Verify(keys.Open(sealedSecret), request.Code, Now, account.TotpLast);
            if (step is null && !store.UseRecoveryCode(account.Id, Hash(RecoveryCodeText.Normal(request.Code))))
                return Failed(account, address, "That code isn't right. Use the newest code from your authenticator app, or one of your recovery codes.", Needs.Code);
            if (step is not null && !store.SignInWorked(account.Id, step))
                return Failed(account, address, "That code was used already. Wait for the next one from your authenticator app.", Needs.Code);
        }
        var keySalt = RandomNumberGenerator.GetBytes(16);
        store.ResetPassword(account.Id, request.Salt, request.Rounds, KeyHash(request.SignInKey, keySalt), keySalt, request.WrappedKey,
            request.NewRecoveryWrappedKey!, Hash(request.NewRecoveryCheck!));
        store.ClearFailuresFrom(account.Id, address);
        return new Result<SessionInfo>(StartSession(account.Id, request.DeviceName));
    }
}

/// <summary>Invite codes: 12 letters and digits in groups of four, easy to read out (no 0/O or 1/I).</summary>
public static class InviteCodes
{
    private const string Letters = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    public static string New()
    {
        var chars = Enumerable.Range(0, 12).Select(_ => Letters[RandomNumberGenerator.GetInt32(Letters.Length)]).ToArray();
        return $"{new string(chars, 0, 4)}-{new string(chars, 4, 4)}-{new string(chars, 8, 4)}";
    }

    public static string Normal(string code) => new([.. code.ToUpperInvariant().Where(char.IsLetterOrDigit)]);
}

/// <summary>Two-factor recovery codes: 10 characters in two groups, each usable once.</summary>
public static class RecoveryCodeText
{
    private const string Letters = "abcdefghjkmnpqrstuvwxyz23456789";

    public static string New()
    {
        var chars = Enumerable.Range(0, 10).Select(_ => Letters[RandomNumberGenerator.GetInt32(Letters.Length)]).ToArray();
        return $"{new string(chars, 0, 5)}-{new string(chars, 5, 5)}";
    }

    public static string Normal(string? code) => new([.. (code ?? "").ToLowerInvariant().Where(char.IsLetterOrDigit)]);
}
