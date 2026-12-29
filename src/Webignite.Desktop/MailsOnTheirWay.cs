using Webignite.Core.Mail;
using Webignite.Data;
using Webignite.Mail;

namespace Webignite.Desktop;

/// <summary>
/// Keeps a copy of a mail on this PC from Send until it has gone or is back in the editor (<see cref="MailOnItsWay"/>),
/// so one still waiting out the Undo seconds isn't lost when the app or the PC stops. A copy left from before is put in
/// Drafts at the next mail check, and never sent on its own: it may have gone.
/// </summary>
public sealed class MailsOnTheirWay(AppServices services)
{
    // The ones from this run of the app; any other copy was left behind by one that stopped.
    private readonly HashSet<string> now = new(StringComparer.Ordinal);

    private IReadOnlyList<MailOnItsWay> Kept
    {
        get => services.Store.GetSetting<List<MailOnItsWay>>(MailOnItsWay.SettingName) ?? [];
        set => services.Store.SetSetting(MailOnItsWay.SettingName, value.ToList());
    }

    /// <summary>Done once the copies asked for are kept, for tests.</summary>
    public Task Keeping { get; private set; } = Task.CompletedTask;

    /// <summary>Keeps a copy of a mail about to go. Returns its id, for <see cref="Ended"/>.</summary>
    public string Keep(MailAccount from, OutgoingMail mail, byte[]? source)
    {
        var id = ScheduledSend.NewId();
        if (services.IsDemo)
            return id;
        now.Add(id);
        Keeping = KeepAsync(id, from, mail, source);
        Keeping.Forget("Keeping a mail until it has gone");
        return id;
    }

    private async Task KeepAsync(string id, MailAccount from, OutgoingMail mail, byte[]? source)
    {
        var mime = await Task.Run(() => MailComposer.ToBytes(MailComposer.Build(mail, from, source)));
        // Gone, or taken back, while it was being put together.
        if (now.Contains(id))
            Kept = [.. Kept, new MailOnItsWay { Id = id, AccountId = from.Id, To = Recipients.Short([.. mail.To, .. mail.Cc, .. mail.Bcc]), Subject = mail.Subject, Mime = mime }];
    }

    /// <summary>The mail has gone, or is back in the editor.</summary>
    public void Ended(string? id)
    {
        if (id is null || !now.Remove(id))
            return;
        if (Kept is var kept && kept.Any(k => k.Id == id))
            Kept = [.. kept.Where(k => k.Id != id)];
    }

    /// <summary>Puts what an earlier run left behind in Drafts, and says so. A mailbox that can't be reached is tried at the next check.</summary>
    public async Task PutInDraftsAsync(IReadOnlyList<MailAccount> accounts)
    {
        foreach (var left in Kept.Where(k => !now.Contains(k.Id)).ToList())
        {
            // From a mailbox removed since: Drafts of the everyday one. With no mailbox at all it stays kept here.
            var own = accounts.FirstOrDefault(a => a.Id == left.AccountId);
            if ((own ?? MailAccounts.ForEveryday(accounts)) is not { } account)
                continue;
            try
            {
                await services.Mail.SaveDraftAsync(account, MailReader.Parse(left.Mime));
            }
            catch (MailException e)
            {
                AppLog.Write("Putting a mail that didn't go in Drafts", e);
                continue;
            }
            services.ShowNote?.Invoke("Ignis closed before a mail had gone",
                $"\"{left.Subject}\" to {left.To} is in Drafts in {account.Address}{(own is null ? ", as the mailbox it was going from has been removed" : "")}. Look in Sent before you send it again.", null);
            Kept = [.. Kept.Where(k => k.Id != left.Id)];
        }
    }
}
