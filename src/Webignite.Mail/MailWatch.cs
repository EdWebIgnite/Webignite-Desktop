using MailKit;
using MailKit.Net.Imap;
using MailKit.Security;
using Webignite.Core.Mail;
using Webignite.Data;

namespace Webignite.Mail;

/// <summary>
/// Watches each mailbox's inbox on a connection of its own (IMAP IDLE), so new mail shows within seconds rather than
/// at the next check. It only listens: when the server says the inbox changed, <see cref="NewMail"/> is told, and the
/// app runs its usual check. A server without IDLE, or a mailbox without a saved password, isn't watched.
/// </summary>
public sealed class MailWatch(ISecretStore secrets, MailTokens? tokens = null) : IAsyncDisposable
{
    // Its own, unless one is shared with it: then whoever shares it puts it away.
    private readonly MailTokens? ownTokens = tokens is null ? new MailTokens(secrets) : null;
    private MailTokens Tokens => tokens ?? ownTokens!;

    private readonly Dictionary<string, (CancellationTokenSource Stop, Task Running, MailAccount Account, string Password)> watching = [];
    private readonly Lock gate = new();

    /// <summary>A mailbox's inbox has new mail (or mail went away); told on a background thread, with the mailbox's id.</summary>
    public Action<string>? NewMail { get; set; }

    /// <summary>
    /// Asked as the watch on an inbox starts, with the number the server gives its next mail: whether mail landed that
    /// nobody has fetched, in the moment between the last look and the watch. Then <see cref="NewMail"/> is told at once.
    /// </summary>
    public Func<string, uint, bool>? Missed { get; set; }

    /// <summary>
    /// Watches exactly these mailboxes: new ones start, ones no longer there stop, and one whose server, sign-in or
    /// password changed starts again with the new ones.
    /// </summary>
    public void Keep(IReadOnlyList<MailAccount> accounts)
    {
        lock (gate)
        {
            // A token's mailbox is watched the same whichever token is saved: a newer one is saved now and then.
            var wanted = accounts.Select(a => (Account: a, Password: secrets.Read(MailService.SecretName(a)) ?? "")).Where(w => w.Password.Length > 0)
                .Select(w => (w.Account, Password: MailAccounts.UsesToken(w.Account) ? "token" : w.Password)).ToDictionary(w => w.Account.Id);
            foreach (var id in watching.Where(w => !wanted.TryGetValue(w.Key, out var now) || !MailAccounts.SameSignIn(w.Value.Account, now.Account) || w.Value.Password != now.Password)
                .Select(w => w.Key).ToList())
            {
                watching[id].Stop.Cancel();
                watching.Remove(id);
            }
            foreach (var (id, (account, password)) in wanted)
            {
                if (watching.ContainsKey(id))
                    continue;
                var stop = new CancellationTokenSource();
                watching[id] = (stop, Task.Run(() => Watch(account, stop.Token)), account, password);
            }
        }
    }

    private async Task Watch(MailAccount account, CancellationToken stop)
    {
        var failures = 0;
        var refusals = 0;
        while (!stop.IsCancellationRequested)
        {
            try
            {
                if (secrets.Read(MailService.SecretName(account)) is not { Length: > 0 } password)
                    return;
                using var client = MailTls.Checked(new ImapClient { Timeout = 60_000 });
                await client.ConnectAsync(account.ImapHost, account.ImapPort, MailTls.Security(account.ImapHost, account.ImapPort), stop);
                await client.SignInAsync(account, account.SignInName, await Tokens.ForSignInAsync(account, password, stop), stop);
                if (!client.Capabilities.HasFlag(ImapCapabilities.Idle))
                {
                    await client.DisconnectAsync(true, stop);
                    return; // the check every few minutes covers this server
                }
                var inbox = client.Inbox;
                await inbox.OpenAsync(FolderAccess.ReadOnly, stop);
                failures = 0;
                var changed = false;
                CancellationTokenSource? waiting = null;
                inbox.CountChanged += (_, _) =>
                {
                    changed = true;
                    waiting?.Cancel(); // ends this wait at once, so the app hears straight away
                };
                if (inbox.UidNext is { } next && Missed?.Invoke(account.Id, next.Id) == true)
                    NewMail?.Invoke(account.Id);
                while (!stop.IsCancellationRequested)
                {
                    using (waiting = CancellationTokenSource.CreateLinkedTokenSource(stop))
                    {
                        waiting.CancelAfter(MailWatchRules.WaitFor);
                        await client.IdleAsync(waiting.Token, stop);
                    }
                    waiting = null;
                    if (changed)
                    {
                        changed = false;
                        NewMail?.Invoke(account.Id);
                    }
                }
                await client.DisconnectAsync(true, CancellationToken.None);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                return;
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                // A token the server turned down is asked for anew on the next try.
                if (e is MailKit.Security.AuthenticationException && MailAccounts.UsesToken(account))
                    Tokens.Forget(account);
                // A refused password isn't tried over and over: some hosts block the PC for that.
                refusals = e is MailKit.Security.AuthenticationException ? refusals + 1 : 0;
                // Logged the first time only: while the internet is down it would fail every few minutes.
                if (failures++ == 0)
                    AppLog.Write($"Watching {account.Address} for new mail", e);
                try
                {
                    await Task.Delay(refusals > 0 ? RefusedSignIn.WaitAfter(refusals) : MailWatchRules.RetryAfter(failures), stop);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        List<Task> running;
        lock (gate)
        {
            foreach (var watch in watching.Values)
                watch.Stop.Cancel();
            running = [.. watching.Values.Select(w => w.Running)];
            watching.Clear();
        }
        await Task.WhenAny(Task.WhenAll(running), Task.Delay(TimeSpan.FromSeconds(3)));
        ownTokens?.Dispose();
    }
}
