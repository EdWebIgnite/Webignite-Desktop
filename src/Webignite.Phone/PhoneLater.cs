using Webignite.Core.Mail;
using Webignite.Core.Phone;
using Webignite.Mail;
using Webignite.Phone.ViewModels;

namespace Webignite.Phone;

/// <summary>Something to say about mail set for later: that it went, or why it didn't.</summary>
public sealed record LaterNote(string Title, string Text, MailTarget? Opens = null)
{
    /// <summary>A mail that didn't go, or may not have: with Ignis open, it stays on the screen until it is read.</summary>
    public bool IsProblem { get; init; }

    /// <summary>One that didn't go yet and is tried again by itself: said in passing, as it would be wrong once it has gone.</summary>
    public bool GoesLater { get; init; }
}

/// <summary>
/// Mail put away until later and mail set to go later, by the PC's rules (<see cref="Snooze"/>, <see cref="SendLater"/>)
/// with the phone's own lists: what was set on the phone is done by the phone. Android wakes Ignis for it, open or not,
/// and every look for new mail catches up on what is due. Snoozed mail waits in the mailbox's Snoozed folder, mail to
/// go in Drafts, so neither is lost with the phone.
/// </summary>
public static class PhoneLater
{
    private const string SnoozeName = "phone-snooze", SendName = "phone-send-later", GoingName = "phone-send-later-going";

    private static readonly Lock Writing = new();
    private static readonly SemaphoreSlim Running = new(1, 1);

    public static SnoozeSettings Snoozes(PhoneServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services.Store.GetSetting<SnoozeSettings>(SnoozeName) ?? new();
    }

    public static IReadOnlyList<ScheduledSend> Sends(PhoneServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services.Store.GetSetting<SendLaterSettings>(SendName)?.Scheduled ?? [];
    }

    private static void Change(PhoneServices services, Func<SnoozeSettings, SnoozeSettings> change)
    {
        lock (Writing)
            services.Store.SetSetting(SnoozeName, change(Snoozes(services)));
    }

    private static void ChangeSends(PhoneServices services, Func<IReadOnlyList<ScheduledSend>, IEnumerable<ScheduledSend>> change)
    {
        lock (Writing)
            services.Store.SetSetting(SendName, new SendLaterSettings { Scheduled = [.. change(Sends(services))] });
    }

    /// <summary>Moves mail from one mailbox to its Snoozed folder, made the first time, and remembers when it comes back.</summary>
    public static async Task<IReadOnlyList<MailMoved>> SnoozeAsync(PhoneServices services, MailService service, MailAccount account,
        IReadOnlyList<MailSummary> mail, DateTimeOffset until)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(service);
        var folder = services.Store.ListMailFolders(account.Id).FirstOrDefault(Snooze.IsSnoozeFolder)
            ?? await service.CreateFolderAsync(account, null, Snooze.FolderName);
        // Remembered before it is moved: a snooze whose mail never went is dropped when its time comes, but a mail
        // moved and not remembered would stay away for good.
        // Snoozed before and put back with Undo, its earlier time no longer counts: it would bring the mail back too soon.
        var again = mail.Select(m => m.MessageId!.Trim()).ToHashSet(StringComparer.Ordinal);
        Change(services, now => now with
        {
            Snoozed = [.. now.Snoozed.Where(s => s.AccountId != account.Id || !again.Contains(s.MessageId)), .. mail.Select(m => new SnoozedMail
            {
                AccountId = account.Id, MessageId = m.MessageId!.Trim(), BackTo = m.Folder, Until = until, Subject = m.Subject,
            })],
        });
        var moved = await service.MoveAsync(account, mail, folder.Path);
        services.Phone.LookAgainAt(until);
        return moved;
    }

    /// <summary>Sets a draft to go at a time.</summary>
    public static void SendAt(PhoneServices services, ScheduledSend send)
    {
        ArgumentNullException.ThrowIfNull(send);
        ChangeSends(services, now => [.. now.Where(s => s.AccountId != send.AccountId || s.DraftUid != send.DraftUid), send]);
        services.Phone.LookAgainAt(send.SendAt);
    }

    /// <summary>The draft is being written on again, or thrown away: it no longer goes by itself. True when it was set to.</summary>
    public static bool DontSend(PhoneServices services, string accountId, uint draftUid)
    {
        if (SendLater.For(Sends(services), accountId, draftUid) is not { } send)
            return false;
        ChangeSends(services, now => now.Where(s => s.Id != send.Id));
        return true;
    }

    /// <summary>Sends and brings back whatever is due, one run at a time, and hands back what to tell the person.</summary>
    public static async Task<IReadOnlyList<LaterNote>> RunDueAsync(PhoneServices services, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(services);
        await Running.WaitAsync(cancel);
        try
        {
            var notes = new List<LaterNote>();
            SayStopped(services, notes);
            foreach (var send in SendLater.Due(Sends(services), services.Now))
                await SendOneAsync(services, send, notes, cancel);
            await WakeAsync(services, notes, cancel);
            return notes;
        }
        finally
        {
            Running.Release();
        }
    }

    // Android stopped Ignis while a mail was going. It may have gone, so it's never sent again by itself.
    private static void SayStopped(PhoneServices services, List<LaterNote> notes)
    {
        if (services.Store.GetSetting<ScheduledSend>(GoingName) is not { Id.Length: > 0 } send)
            return;
        services.Store.SetSetting<ScheduledSend?>(GoingName, null);
        notes.Add(new("A mail set for later may not have gone", $"\"{send.Subject}\" to {send.To}: Ignis was stopped while it was going. If it isn't in Sent, it's still in Drafts.") { IsProblem = true });
    }

    private static async Task SendOneAsync(PhoneServices services, ScheduledSend send, List<LaterNote> notes, CancellationToken cancel)
    {
        var account = services.Store.ListMailAccounts().FirstOrDefault(a => a.Id == send.AccountId);
        var drafts = account is null ? null : services.Store.ListMailFolders(account.Id).FirstOrDefault(f => f.Role == FolderRole.Drafts);
        void Off() => ChangeSends(services, now => now.Where(s => s.Id != send.Id));
        void Gone()
        {
            Off();
            notes.Add(new("A mail set for later wasn't sent", account is null ? $"\"{send.Subject}\" to {send.To}: its mailbox isn't on this phone any more." : $"\"{send.Subject}\" was no longer in Drafts.") { IsProblem = true });
        }
        if (account is null || drafts is null)
        {
            Gone();
            return;
        }
        try
        {
            // Changed, sent or deleted on the PC since: Drafts is read first, so an old copy is never sent.
            await services.MailAsync(mail => mail.SyncFolderAsync(account, drafts.Path, cancel: cancel));
            if (!services.Store.KnownMailUids(account.Id, drafts.Path).Contains(send.DraftUid))
            {
                Gone();
                return;
            }
            var mime = await services.ReadMailAsync(account, drafts.Path, send.DraftUid, cancel);
            var message = await Task.Run(() => MailReader.Parse(mime), cancel);
            if (!SendLater.IsSame(send, message.MessageId))
            {
                Gone();
                return;
            }
            message.Date = services.Now;
            services.Store.SetSetting(GoingName, send);
            // Off the list before it goes, so nothing that happens from here on can send it twice.
            Off();
            await services.MailAsync(mail => mail.SendAsync(account, message, draftUid: send.DraftUid, cancel: cancel));
            services.Store.SetSetting<ScheduledSend?>(GoingName, null);
            notes.Add(new("Sent to " + send.To, $"\"{send.Subject}\" went as set."));
        }
        catch (MailMayHaveGoneException e)
        {
            services.Store.SetSetting<ScheduledSend?>(GoingName, null);
            notes.Add(new("A mail set for later may not have gone", $"\"{send.Subject}\" to {send.To}: {e.Message} It is still in Drafts.") { IsProblem = true });
        }
        catch (MailException e)
        {
            // It didn't go (no signal, a refused address): back on the list for the next look, and said once.
            services.Store.SetSetting<ScheduledSend?>(GoingName, null);
            var first = Sends(services).All(s => s.Id != send.Id) || !Told.Contains(send.Id);
            ChangeSends(services, now => now.Any(s => s.Id == send.Id) ? now : [.. now, send]);
            if (first && Told.Add(send.Id))
                notes.Add(new("A mail set for later hasn't gone yet", $"\"{send.Subject}\" to {send.To}: {e.Message} It will be tried again.") { GoesLater = true });
        }
    }

    private static readonly HashSet<string> Told = [];

    // Back to the folder it came from, unread, so it is told about and shows like mail that has just come.
    private static async Task WakeAsync(PhoneServices services, List<LaterNote> notes, CancellationToken cancel)
    {
        var due = Snooze.Due(Snoozes(services).Snoozed, services.Now);
        var done = new HashSet<SnoozedMail>();
        var woken = new List<WokenMail>();
        foreach (var group in due.GroupBy(s => s.AccountId))
        {
            var account = services.Store.ListMailAccounts().FirstOrDefault(a => a.Id == group.Key);
            var folders = account is null ? [] : services.Store.ListMailFolders(account.Id);
            if (account is null || folders.FirstOrDefault(Snooze.IsSnoozeFolder) is not { } folder)
            {
                done.UnionWith(group);
                continue;
            }
            try
            {
                await services.MailAsync(mail => mail.SyncFolderAsync(account, folder.Path, cancel: cancel));
                var waiting = services.Store.ListMailSummaries(account.Id, folder.Path, 5000);
                foreach (var back in group.GroupBy(s => Snooze.GoesTo(s, folders)?.Path ?? s.BackTo))
                {
                    var found = back.Select(s => (Snooze: s, Mail: Snooze.Find(s, waiting))).ToList();
                    // Brought back from the PC or another mail app meanwhile.
                    done.UnionWith(found.Where(f => f.Mail is null).Select(f => f.Snooze));
                    List<MailSummary> mail = [.. found.Select(f => f.Mail).OfType<MailSummary>()];
                    if (mail.Count == 0)
                        continue;
                    await services.MailAsync(async service =>
                    {
                        var unread = await service.MarkAsync(account, mail, MailMark.Read, false, cancel);
                        await service.MoveAsync(account, unread, back.Key, cancel);
                    });
                    done.UnionWith(found.Where(f => f.Mail is not null).Select(f => f.Snooze));
                    woken.AddRange(mail.Select(m => new WokenMail(account.Id, m.MessageId!.Trim(), services.Now)));
                    if (services.Store.ListMailFolders(account.Id).FirstOrDefault(f => f.Path == back.Key)?.Role != FolderRole.Inbox)
                        notes.AddRange(mail.Select(m => new LaterNote("Back from snooze", m.Subject, new MailTarget(account.Id, back.Key, null))));
                }
            }
            catch (MailException e)
            {
                // Tried again at the next look.
                PhoneBackground.Note("Bringing back snoozed mail in " + account.Address, e);
            }
        }
        if (done.Count > 0 || woken.Count > 0)
            Change(services, now => new SnoozeSettings
            {
                Snoozed = [.. now.Snoozed.Where(s => !done.Contains(s))],
                Woken = [.. Snooze.Tidy(now.Woken, services.Now), .. woken],
            });
    }

    /// <summary>Whether a mail can be snoozed: it is found again by its Message-ID.</summary>
    public static bool CanSnooze(MailAt mail)
    {
        ArgumentNullException.ThrowIfNull(mail);
        return !string.IsNullOrWhiteSpace(mail.Mail.MessageId);
    }
}
