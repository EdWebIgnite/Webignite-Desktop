using System.Collections.Concurrent;
using MailKit;
using MailKit.Security;
using Webignite.Core.Mail;
using Webignite.Data;

namespace Webignite.Mail;

/// <summary>
/// What a mailbox signs in to its servers with: the saved password as it is or, for one that uses its service's own
/// sign-in (<see cref="MicrosoftMail"/>), a short-lived access token got with the saved refresh token. An access token
/// is kept in memory until shortly before it runs out. Microsoft sends a newer refresh token with each one; it is
/// saved in the password's place about once a day, so the sign-in doesn't run out while the mailbox is in use.
/// </summary>
public sealed class MailTokens(ISecretStore secrets, HttpMessageHandler? handler = null, TimeProvider? clock = null, string? clientId = null) : IDisposable
{
    private readonly TimeProvider clock = clock ?? TimeProvider.System;
    private readonly string clientId = clientId ?? MicrosoftMail.ClientId;

    // One question to Microsoft at a time for a mailbox; the others don't wait for its answer.
    private readonly ConcurrentDictionary<string, SemaphoreSlim> gates = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, (string Access, DateTimeOffset Until, string From)> known = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, DateTimeOffset> kept = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lazy<HttpClient> http = new(() =>
        handler is null ? new HttpClient { Timeout = TimeSpan.FromSeconds(30) } : new HttpClient(handler, disposeHandler: false) { Timeout = TimeSpan.FromSeconds(30) });

    /// <summary>
    /// Whether a newer refresh token is saved over the one there is. Off on a phone, which keeps the one its PC sends:
    /// the PC keeps that fresh, and a token of the phone's own would look like a changed password at every sync.
    /// </summary>
    public bool KeepsNewer { get; init; } = true;

    /// <summary>What to sign in with: <paramref name="saved"/> itself for a password, an access token otherwise.</summary>
    public async Task<string> ForSignInAsync(MailAccount account, string saved, CancellationToken cancel = default)
    {
        if (!MailAccounts.UsesToken(account))
            return saved;
        var gate = gates.GetOrAdd(account.Address, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancel);
        try
        {
            var now = clock.GetUtcNow();
            if (known.TryGetValue(account.Address, out var have) && have.From == saved && now < have.Until - TimeSpan.FromMinutes(5))
                return have.Access;
            var tokens = await AskAsync(account, saved, cancel);
            if (tokens.Problem is { } problem)
                throw new MailException(tokens.SignInAgain ? SignInAgain(account) : $"Microsoft wouldn't sign {account.Address} in: {problem}");
            var from = saved;
            // The first of a run, then about daily: each save is also sent on to the person's phones.
            if (KeepsNewer && tokens.Refresh is { } newer && newer != saved && (!kept.TryGetValue(account.Address, out var last) || now - last > TimeSpan.FromHours(20)))
            {
                secrets.Write(MailService.SecretName(account), newer);
                kept[account.Address] = now;
                from = newer;
            }
            known[account.Address] = (tokens.Access, now + tokens.Lasts, from);
            return tokens.Access;
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Forgets a mailbox's access token, after its server turned it down: the next sign-in gets a new one.</summary>
    public void Forget(MailAccount account) => known.TryRemove(account.Address, out _);

    private async Task<MicrosoftTokens> AskAsync(MailAccount account, string refreshToken, CancellationToken cancel)
    {
        if (clientId.Length == 0)
            throw new MailException("This copy of Ignis can't sign in to Microsoft's mail yet.");
        try
        {
            using var content = new FormUrlEncodedContent(MicrosoftMail.ForRefresh(clientId, refreshToken));
            using var response = await http.Value.PostAsync(MicrosoftMail.TokenAddress, content, cancel);
            return MicrosoftMail.Read(await response.Content.ReadAsStringAsync(cancel));
        }
        catch (Exception e) when (e is HttpRequestException or IOException || (e is OperationCanceledException && !cancel.IsCancellationRequested))
        {
            throw new MailException($"Couldn't reach Microsoft to sign {account.Address} in. Check the internet connection.", e);
        }
    }

    /// <summary>Said when only signing in again on Microsoft's page will help.</summary>
    public static string SignInAgain(MailAccount account) =>
        $"Microsoft wants {account.Address} signed in again. Open Settings, Mail, pick the mailbox and click Sign in with Microsoft.";

    public void Dispose()
    {
        if (http.IsValueCreated)
            http.Value.Dispose();
        foreach (var gate in gates.Values)
            gate.Dispose();
    }
}

/// <summary>Signing in to a mail server with a password, or with a token where the mailbox uses one.</summary>
public static class MailSignIns
{
    public static Task SignInAsync(this IMailService client, MailAccount account, string name, string secret, CancellationToken cancel) =>
        MailAccounts.UsesToken(account)
            ? client.AuthenticateAsync(new SaslMechanismOAuth2(name, secret), cancel)
            : client.AuthenticateAsync(name, secret, cancel);
}
