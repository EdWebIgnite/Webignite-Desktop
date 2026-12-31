using Webignite.Core.Mail;
using Webignite.Core.Phone;
using Webignite.Mail;

namespace Webignite.Phone.ViewModels;

/// <summary>A mail and the mailbox it is in.</summary>
public sealed record MailAt(MailAccount Account, MailSummary Mail);

// Filing and marking mail, one or many at a time and from more than one mailbox: shown as done at once, with the mail
// server catching up behind it, and new mail as it lands.
public sealed partial class PhoneShell
{
    /// <summary>Archives a mail: off the screen at once, with Undo while the server does it.</summary>
    internal Task ArchiveMail(MailAccount account, MailSummary mail) => ArchiveMail([new(account, mail)]);

    /// <inheritdoc cref="ArchiveMail(MailAccount, MailSummary)"/>
    internal Task ArchiveMail(IReadOnlyList<MailAt> mail)
    {
        var archives = mail.Select(m => m.Account).DistinctBy(a => a.Id)
            .ToDictionary(a => a.Id, a => FolderNames.Archive(Services.Store.ListMailFolders(a.Id)));
        List<MailAt> going = [.. mail.Where(m => archives[m.Account.Id]?.Path != m.Mail.Folder)];
        if (going.Count == 0)
        {
            Tell((mail.Count == 1 ? "It's in " : "They're in ") + (archives.Values.FirstOrDefault()?.Name ?? "Archive") + " already.");
            return Task.CompletedTask;
        }
        return MoveMail(going, going.Count == 1 ? "Archived" : going.Count + " archived", (service, account, some) => service.ArchiveAsync(account, some));
    }

    /// <summary>Puts a mail in Trash: off the screen at once, with Undo while the server does it.</summary>
    internal Task TrashMail(MailAccount account, MailSummary mail) => TrashMail([new(account, mail)]);

    /// <summary>
    /// Puts mail in Trash. Mail already there is left alone, as Delete would take it away for good: that is only done
    /// from the open mail, after a yes.
    /// </summary>
    internal Task TrashMail(IReadOnlyList<MailAt> mail)
    {
        var role = Roles(mail);
        List<MailAt> going = [.. mail.Where(m => role(m) != FolderRole.Trash)];
        if (going.Count == 0)
        {
            Tell(mail.Count == 1 ? "It's in Trash already. Open it to delete it for good." : "They're in Trash already. Open one to delete it for good.");
            return Task.CompletedTask;
        }
        return MoveMail(going, going.Count == 1 ? "Moved to Trash" : going.Count + " moved to Trash", (service, account, some) => service.DeleteAsync(account, some));
    }

    /// <summary>Junk goes to the mailbox's junk folder, and mail wrongly in there goes back to its inbox.</summary>
    internal Task JunkMail(IReadOnlyList<MailAt> mail)
    {
        var role = Roles(mail);
        var back = mail.All(m => role(m) == FolderRole.Junk);
        var folders = mail.Select(m => m.Account).DistinctBy(a => a.Id).ToDictionary(a => a.Id,
            a => back ? InboxOf(a) : Services.Store.ListMailFolders(a.Id).FirstOrDefault(f => f.Role == FolderRole.Junk)?.Path);
        List<MailAt> going = [.. mail.Where(m => folders[m.Account.Id] is { } to && to != m.Mail.Folder)];
        if (going.Count == 0)
        {
            Tell("This mailbox has no junk folder on the phone yet. Open Mailboxes and pull down to read its folders again, then try again.", problem: true);
            return Task.CompletedTask;
        }
        return MoveMail(going, back ? "Moved to the inbox" : going.Count == 1 ? "Moved to Junk" : going.Count + " moved to Junk",
            (service, account, some) => service.MoveAsync(account, some, folders[account.Id]!));
    }

    /// <summary>The times a mail can be put away until.</summary>
    internal PickTimeViewModel PickSnooze(Action<DateTimeOffset> picked) => new(this, "Snooze until", "Snooze until then", picked);

    /// <summary>Puts mail away until later: off the lists at once, with Undo, and back in its folder, unread, when the time comes.</summary>
    internal Task SnoozeMail(IReadOnlyList<MailAt> mail, DateTimeOffset until)
    {
        List<MailAt> going = [.. mail.Where(PhoneLater.CanSnooze)];
        if (going.Count == 0)
        {
            Tell("This mail can't be snoozed: the mail server gave no ID to find it again by.", problem: true);
            return Task.CompletedTask;
        }
        var said = Core.Mail.Snooze.Until(until, Services.Now);
        return MoveMail(going, (going.Count == 1 ? "Snoozed " : going.Count + " snoozed ") + said,
            (service, account, some) => PhoneLater.SnoozeAsync(Services, service, account, some, until));
    }

    private bool catchingUp;

    /// <summary>Sends and brings back what is due while Ignis is open, and says what came of it.</summary>
    internal async Task CatchUpAsync()
    {
        if (catchingUp || closing)
            return;
        catchingUp = true;
        try
        {
            var notes = await Task.Run(() => PhoneLater.RunDueAsync(Services));
            // One note for the lot, as each takes the last one's place. What didn't go is kept until it is read.
            if (notes.Where(n => !n.IsProblem).ToList() is { Count: > 0 } passing)
                Tell(passing.Count == 1 ? passing[0].Title + ". " + passing[0].Text
                    : string.Join(" ", passing.GroupBy(n => n.Title).Select(g => g.Count() == 1 ? g.Key + "." : $"{g.Key} ({g.Count()}).")),
                    problem: passing.Any(n => n.GoesLater));
            foreach (var note in notes.Where(n => n.IsProblem))
                NotSent(note.Title + ". " + note.Text);
            if (notes.Count > 0)
                await MailChanged();
        }
        finally
        {
            catchingUp = false;
        }
    }

    // Each mailbox's folders are read once, however many mails were picked.
    private Func<MailAt, FolderRole?> Roles(IReadOnlyList<MailAt> mail)
    {
        var folders = mail.Select(m => m.Account.Id).Distinct().ToDictionary(id => id, id => Services.Store.ListMailFolders(id));
        return m => folders[m.Account.Id].FirstOrDefault(f => f.Path == m.Mail.Folder)?.Role;
    }

    internal Task MoveMail(MailAccount account, MailSummary mail, string said, Func<MailService, Task<IReadOnlyList<MailMoved>>> move) =>
        MoveMail([new(account, mail)], said, (service, _, _) => move(service));

    /// <summary>
    /// Archive, Delete and Move: the mail goes off the lists the moment it's asked, and Undo is offered straight away.
    /// The server does it behind that, each mailbox's own; if one says no, its mail comes back and the note says why.
    /// </summary>
    internal async Task MoveMail(IReadOnlyList<MailAt> mail, string said,
        Func<MailService, MailAccount, IReadOnlyList<MailSummary>, Task<IReadOnlyList<MailMoved>>> move)
    {
        var parts = mail.GroupBy(m => m.Account.Id).Select(g =>
        {
            var account = g.First().Account;
            IReadOnlyList<MailSummary> some = [.. g.Select(m => m.Mail)];
            return (Account: account, Holds: some.Select(Services.Pending.Leave).ToList(), Moving: Services.MailAsync(service => move(service, account, some)));
        }).ToList();
        var undone = false;
        void LetGo((MailAccount, List<IDisposable> Holds, Task<IReadOnlyList<MailMoved>>) part) => part.Holds.ForEach(h => h.Dispose());
        Tell(said, actionText: "Undo", action: async () =>
        {
            undone = true;
            parts.ForEach(LetGo);
            MailChanged().Forget("Showing the mail again");
            foreach (var part in parts)
            {
                IReadOnlyList<MailMoved> moved;
                try
                {
                    moved = await part.Moving;
                }
                catch (MailPartlyMovedException e)
                {
                    // The server stopped half way: what did go comes back.
                    moved = e.Moved;
                }
                catch (MailException)
                {
                    // It never went, so it's back already; what was wrong is said below.
                    continue;
                }
                if (moved.Count == 0)
                    Tell("The mail server didn't say where it put the mail, so it can't be put back from here. Look in the folder it went to.", problem: true);
                else
                    await PutBackAsync(part.Account, moved);
            }
        }, lasts: TimeSpan.FromSeconds(8));
        MailChanged().Forget("Taking the mail off the list");
        foreach (var part in parts)
        {
            try
            {
                await part.Moving;
            }
            catch (MailPartlyMovedException e)
            {
                // Some of it went. This note takes the place of the one with Undo, so it offers that itself.
                if (undone || e.Moved.Count == 0)
                    Tell(e.Message, problem: true);
                else
                    Tell(e.Message, problem: true, actionText: "Undo", action: () => PutBackAsync(part.Account, e.Moved));
            }
            catch (MailException e)
            {
                Tell(e.Message + " The mail is back where it was.", problem: true);
            }
            finally
            {
                LetGo(part);
            }
        }
        if (!undone)
            await MailChanged();
    }

    /// <summary>Marks a mail read, unread or flagged: shown so at once, and put back as it was if the server says no. True when it worked.</summary>
    internal Task<bool> MarkMail(MailAccount account, MailSummary mail, MailMark mark, bool on, bool quiet = false) =>
        MarkMail([new(account, mail)], mark, on, quiet);

    /// <inheritdoc cref="MarkMail(MailAccount, MailSummary, MailMark, bool, bool)"/>
    internal async Task<bool> MarkMail(IReadOnlyList<MailAt> mail, MailMark mark, bool on, bool quiet = false)
    {
        var holds = mail.Select(m => mark == MailMark.Read ? Services.Pending.Set(m.Mail, seen: on) : Services.Pending.Set(m.Mail, flagged: on)).ToList();
        MailChanged().Forget("Showing the mark");
        try
        {
            await Task.WhenAll(mail.GroupBy(m => m.Account.Id)
                .Select(g => (g.First().Account, Mail: g.Select(m => m.Mail).ToList()))
                .Select(g => Services.MailAsync(service => service.MarkAsync(g.Account, g.Mail, mark, on))));
            return true;
        }
        catch (MailException e)
        {
            // Opening a mail marks it read; without a signal that's no reason to interrupt the reading.
            if (quiet)
                PhoneBackground.Note("Marking a mail", e);
            else
                Tell(e.Message, problem: true);
            return false;
        }
        finally
        {
            holds.ForEach(h => h.Dispose());
            await MailChanged();
        }
    }

    private IEnumerable<MailListViewModel> Lists => stack.Concat(tabs.Values).OfType<MailListViewModel>().Distinct();

    // Every list of mail that's open, on the screen or kept behind it.
    private Task MailChanged() => Task.WhenAll(Lists.ToList().Select(list => list.MailChanged()));

    /// <summary>Undo after Archive, Delete or Move: puts the mail back where it was and brings the list up to date.</summary>
    internal async Task PutBackAsync(MailAccount account, IReadOnlyList<MailMoved> moved)
    {
        try
        {
            await Services.MailAsync(async service =>
            {
                foreach (var (_, folder, mail) in MailMoves.PutBack(moved))
                    await service.MoveAsync(account, mail, folder);
            });
        }
        catch (MailException e)
        {
            Tell(e.Message, problem: true);
        }
        await MailChanged();
    }

    private MailWatch? watch;
    private SynchronizationContext? screen;

    /// <summary>
    /// While Ignis is in sight each inbox is watched, so new mail shows as it lands. Out of sight the watch stops, to
    /// go easy on the battery, and Android's look every 15 minutes takes over.
    /// </summary>
    internal void WatchForMail()
    {
        if (closing || wentAway is not null)
            return;
        screen = SynchronizationContext.Current;
        if (watch is null)
        {
            watch = Services.NewWatch();
            watch.NewMail = Landed;
            watch.Missed = Missed;
        }
        watch.Keep(Services.Store.ListMailAccounts());
    }

    private bool Missed(string accountId, uint next) =>
        !closing && Services.Store.ListMailAccounts().FirstOrDefault(a => a.Id == accountId) is { } account
        && next > Services.Store.ListMailSummaries(accountId, InboxOf(account), 50).Select(m => m.Uid).DefaultIfEmpty().Max() + 1;

    private void StopWatching() => watch?.Keep([]);

    // Told on a background thread: the lists are the screen's.
    private void Landed(string accountId)
    {
        if (screen is { } on)
            on.Post(_ => BringAsync(accountId).Forget("Bringing new mail"), null);
        else
            BringAsync(accountId).Forget("Bringing new mail");
    }

    /// <summary>Brings a mailbox's inbox up to date without a busy mark: nobody asked, it just shows.</summary>
    internal async Task BringAsync(string accountId)
    {
        if (closing || Services.Store.ListMailAccounts().FirstOrDefault(a => a.Id == accountId) is not { } account)
            return;
        try
        {
            await Services.MailAsync(service => service.SyncFolderAsync(account, InboxOf(account)));
        }
        catch (MailException e)
        {
            // The next look, or pulling the list down, says so if it goes on.
            PhoneBackground.Note("Bringing new mail for " + account.Address, e);
            return;
        }
        await MailChanged();
        foreach (var list in Lists.ToList())
            await list.Landed(onScreen: list == Current);
    }

    // Told on a background thread: a mailbox came, went or changed with what the PC sent. The list in sight goes home
    // when its mailbox is gone, the others drop that mailbox's mail, and the watch follows the mailboxes there are now.
    private void MailboxesTaken()
    {
        void Show()
        {
            if (closing)
                return;
            foreach (var list in Lists.ToList())
                (list == Current ? list.ShownAsync() : list.MailChanged()).Forget("Showing the mailboxes as they are now");
            WatchForMail();
        }
        if (screen is { } on)
            on.Post(_ => Show(), null);
        else
            Show();
    }

    /// <summary>A notification's button did something to mail while Ignis was open: the lists show it.</summary>
    public void MailChangedElsewhere() => MailChanged().Forget("Showing what a notification did");
}
