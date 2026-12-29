using Webignite.Core.Calendar;
using Webignite.Core.Documents;
using Webignite.Core.Mail;
using Webignite.Core.Phone;
using Webignite.Core.Projects;
using Webignite.Data;
using Webignite.Mail;
using Webignite.Services;

namespace Webignite.Phone;

/// <summary>
/// Everything the phone's screens share: its own database (the same tables as the PC, kept only on the phone),
/// the mail service the PC uses, the sign-in to the sync server and what it brings (clients, contacts, quotes,
/// invoices, my tasks and calendar) and takes back to my PC (<see cref="Queue"/>), and the phone itself. Mail goes straight between the phone and the mail server; it
/// never passes through the sync server.
/// </summary>
public sealed class PhoneServices : IAsyncDisposable
{
    /// <param name="syncHandler">How the sync server is reached; the tests hand over one that reaches it in memory.</param>
    public PhoneServices(IPhone phone, TimeProvider? clock = null, HttpMessageHandler? syncHandler = null)
    {
        Phone = phone;
        Clock = clock ?? TimeProvider.System;
        Directory.CreateDirectory(phone.DataFolder);
        Store = new LocalStore(Path.Combine(phone.DataFolder, "ignis-phone.db"), new Vault(phone.VaultKey()), Clock);
        Mail = new MailService(Store, phone.Secrets);
        reading = new MailService(Store, phone.Secrets);
        Account = new AccountClient(Store, phone.Secrets, syncHandler);
        Sync = new SyncService(Store, Account, Clock) { OnlyTakes = PhoneBusiness.Takes, PhoneSends = ToSend };
        Queue = new PhoneQueue(Store, Clock);
        Billing = new PhoneBilling(Store, Sync, Account, Clock);
    }

    public IPhone Phone { get; }
    public TimeProvider Clock { get; }
    public LocalStore Store { get; }
    public MailService Mail { get; }

    // Opening a mail has its own line to the mail server, so it never waits for a check of the folders to finish.
    private readonly MailService reading;

    /// <summary>
    /// Mail work, away from the thread that draws the screen: reading what the server says, unlocking and saving it
    /// would otherwise hold up every tap and every step of a scroll.
    /// </summary>
    public Task<T> MailAsync<T>(Func<MailService, Task<T>> work) => Task.Run(() => work(Mail));

    /// <inheritdoc cref="MailAsync{T}"/>
    public Task MailAsync(Func<MailService, Task> work) => Task.Run(() => work(Mail));

    /// <summary>A whole mail, from the phone when it was fetched before, otherwise from the server.</summary>
    public Task<byte[]> ReadMailAsync(MailAccount account, string folder, uint uid, CancellationToken cancel = default) =>
        Task.Run(() => reading.GetMessageAsync(account, folder, uid, cancel), cancel);

    /// <summary>
    /// Looks for words in every mail on the server (<see cref="MailService.SearchServerAsync"/>), on the line of its own that opening a
    /// mail uses, so a check of the folders isn't held up meanwhile.
    /// </summary>
    public Task<IReadOnlyList<MailSummary>> SearchServerAsync(MailAccount account, string words, CancellationToken cancel = default) =>
        Task.Run(() => reading.SearchServerAsync(account, words, cancel), cancel);

    /// <summary>Takes a mailbox and its mail off the phone; nothing changes on the server.</summary>
    public Task RemoveMailboxAsync(MailAccount account) => Task.Run(async () =>
    {
        await reading.RemoveAccountAsync(account);
        await Mail.RemoveAccountAsync(account);
    });

    /// <summary>
    /// Moves the unread counts Mailboxes shows by what was just done to a mailbox's mail (<see cref="MailFolders.Recounted"/>),
    /// so it says the right number without each folder being checked again. Read and written in one go, away from the screen.
    /// </summary>
    internal void Recount(string accountId, IEnumerable<(string Path, int Change)> changes)
    {
        List<(string, int)> list = [.. changes];
        if (list.Count == 0)
            return;
        Store.ChangeMailFolders(accountId, folders => MailFolders.Recounted(folders, list));
    }

    /// <summary>What was just done to mail that the server hasn't answered to yet.</summary>
    public MailPending Pending { get; } = new();

    /// <summary>How many of the newest mails are fetched whole ahead of being opened, and how big one may be, to go easy on data.</summary>
    public const int AheadCount = 15;
    public const long AheadBytes = 300 * 1024;

    private int fetchingAhead;

    /// <summary>
    /// Fetches the newest mail whole while nobody is waiting for it, so a tap opens it at once, with or without a
    /// signal. One run at a time; it stops quietly when the server can't be reached.
    /// </summary>
    public async Task FetchAheadAsync(IReadOnlyList<(MailAccount Account, MailSummary Mail)> newest, CancellationToken cancel = default)
    {
        if (Interlocked.Exchange(ref fetchingAhead, 1) == 1)
            return;
        try
        {
            await Task.Run(async () =>
            {
                foreach (var (account, mail) in newest.Where(m => m.Mail.Size <= AheadBytes).Take(AheadCount))
                {
                    cancel.ThrowIfCancellationRequested();
                    if (!Store.HasMailBody(account.Id, mail.Folder, mail.Uid))
                        await reading.GetMessageAsync(account, mail.Folder, mail.Uid, cancel);
                }
            }, cancel);
        }
        catch (Exception e) when (e is MailException or OperationCanceledException or ObjectDisposedException)
        {
            // Only a head start: opening the mail fetches it then, and says what's wrong if it can't.
        }
        finally
        {
            Volatile.Write(ref fetchingAhead, 0);
        }
    }

    /// <summary>The sign-in to the sync server, as on the PC; the phone signs in from the PC's QR code, never with the password.</summary>
    public AccountClient Account { get; }

    /// <summary>
    /// Brings clients, contacts, quotes and invoices from the sync server. All it sends is what was changed here for
    /// my PC to do (<see cref="Queue"/>).
    /// </summary>
    public SyncService Sync { get; }

    /// <summary>What was changed on the phone and my PC still has to do.</summary>
    public PhoneQueue Queue { get; }

    /// <summary>Quotes and invoices made on the phone.</summary>
    public PhoneBilling Billing { get; }

    /// <summary>Set while Ignis is put away: what can still be undone goes too, as nobody is there to undo it.</summary>
    public bool SendsAll { get; set; }

    private IReadOnlyList<PhoneChange> ToSend()
    {
        Settle();
        return Queue.Ready(SendsAll);
    }

    /// <summary>What my PC couldn't do, with why, until someone has been told.</summary>
    public IReadOnlyList<PhoneAnswer> NotDone => Store.GetSetting<List<PhoneAnswer>>(NotDoneName) ?? [];

    public void ToldNotDone() => Store.SetSetting(NotDoneName, new List<PhoneAnswer>());

    private const string NotDoneName = "phone-changes-not-done";

    private void Settle()
    {
        if (Sync.State.Me is not { } me || Sync.PhoneAnswersOf(me) is not { } copy || PhoneChanges.Open(copy, Account.PersonalKey) is not { } answers)
            return;
        if (Queue.Settle(answers) is { Count: > 0 } problems)
            Store.SetSetting(NotDoneName, NotDone.Concat(problems).ToList());
    }

    /// <summary>Whether something done here can reach my PC: signed in from it, with the key only the two hold.</summary>
    public bool CanChange => Account.IsSignedIn && Account.PersonalKey is not null;

    public DateTimeOffset Now => Clock.GetLocalNow();

    private const string TakesName = "phone-sync-takes";

    /// <summary>
    /// Brings the business over from the sync server: whatever changed since last time, or everything again when
    /// this version of Ignis takes kinds an older one skipped. Skipped when the phone isn't signed in.
    /// </summary>
    public Task<SyncResult> SyncBusinessAsync(CancellationToken cancel = default)
    {
        // One at a time: asked again meanwhile (pulling the list down while it runs), the same one is waited for.
        if (syncing is { IsCompleted: false } running)
            return running;
        return syncing = Task.Run(() => SyncNowAsync(cancel), CancellationToken.None);
    }

    private Task<SyncResult>? syncing;

    /// <summary>Waits for a sync under way, so nothing it brings lands after signing out or once the phone app has closed.</summary>
    public Task SettleAsync() => syncing is { } running ? Task.WhenAny(running) : Task.CompletedTask;

    private async Task<SyncResult> SyncNowAsync(CancellationToken cancel)
    {
        if (!Account.IsSignedIn)
            return new SyncResult(Skipped: true);
        var takes = PhoneBusiness.TakesKey;
        if (Store.GetSetting<string>(TakesName) != takes)
        {
            Sync.StartOver();
            Store.SetSetting(TakesName, takes);
        }
        var result = await Sync.SyncAsync(cancel);
        UseCurrency();
        if (result.Worked)
            await TakeMailboxesAsync(cancel);
        PhoneReminders.Plan(this);
        return result;
    }

    private const string MailboxesFromPcName = "mailboxes-from-pc";
    private const string TakenOffName = "mailboxes-taken-off";
    private const string OwnSignatureName = "mailboxes-own-signature";

    /// <summary>A mailbox was taken off here, so the PC's copy doesn't put it back.</summary>
    public void MailboxTakenOff(string address)
    {
        Note(TakenOffName, address, on: true);
        Note(OwnSignatureName, address, on: false);
    }

    /// <summary>A mailbox was put on the phone by hand, so what was taken off before counts for nothing.</summary>
    public void MailboxAdded(string address) => Note(TakenOffName, address, on: false);

    /// <summary>A signature was written here, so the PC's doesn't replace it.</summary>
    public void SignatureWritten(string address) => Note(OwnSignatureName, address, on: true);

    private void Note(string name, string address, bool on) => Store.ChangeSetting<List<string>>(name, now =>
    {
        var rest = (now ?? []).Where(a => !a.Equals(address, StringComparison.OrdinalIgnoreCase)).ToList();
        return on ? [.. rest, address] : rest;
    });

    /// <summary>
    /// Matches the phone's mailboxes to the ones my PC last sent (<see cref="MyMailboxes"/>): new ones are added with
    /// their passwords, changed settings and passwords are taken over, and one the PC sent before and has let go of is
    /// taken off the phone. A mailbox put on the phone some other way is left as it is. Nothing happens when no copy
    /// came, or this phone can't open it.
    /// </summary>
    public async Task TakeMailboxesAsync(CancellationToken cancel = default)
    {
        if (Sync.State.Me is not { } me || Sync.MyMailboxesOf(me) is not { } copy
            || MyMailboxes.Open(copy, Account.PersonalKey) is not { } fromPc)
            return;
        var cameBefore = Store.GetSetting<List<string>>(MailboxesFromPcName) ?? [];
        var changes = MyMailboxes.Plan(Store.ListMailAccounts(), a => Phone.Secrets.Read(MailService.SecretName(a)), fromPc, cameBefore,
            Store.GetSetting<List<string>>(TakenOffName), Store.GetSetting<List<string>>(OwnSignatureName));
        foreach (var account in changes.Remove)
            await RemoveMailboxAsync(account);
        foreach (var (account, password) in changes.Change)
        {
            Store.SaveMailAccount(account);
            if (password is not null)
                Mail.SavePassword(account, password);
        }
        var added = new List<MailAccount>();
        foreach (var mailbox in changes.Add)
        {
            var account = Store.SaveMailAccount(MyMailboxes.ToAccount(mailbox, Guid.NewGuid().ToString("N"), Now));
            Mail.SavePassword(account, mailbox.Password!);
            added.Add(account);
        }
        Store.SetSetting(MailboxesFromPcName, fromPc.Select(m => m.Address).ToList());
        foreach (var account in added)
        {
            try
            {
                await Mail.SyncAccountAsync(account, cancel);
            }
            catch (MailException e)
            {
                PhoneBackground.Note("Fetching the folders of " + account.Address, e);
            }
        }
        if (changes.Remove.Count > 0 || changes.Change.Count > 0 || added.Count > 0)
            MailboxesTaken?.Invoke();
    }

    /// <summary>
    /// Told, on a background thread, when what the PC sent took a mailbox off the phone, put one on or changed one: the
    /// lists on the screen may still show mail of a mailbox that is gone.
    /// </summary>
    public Action? MailboxesTaken { get; set; }

    /// <summary>Amounts in the currency picked on the PC (Settings, Quotes and invoices), which comes over with the rest.</summary>
    public void UseCurrency() =>
        Money.Currency = Store.GetSetting<DocumentSettings>("documents")?.Currency ?? Currencies.Default;

    /// <summary>My tasks as my PC last sent them, with what was changed here since; null before any came, or when no PC sends them yet.</summary>
    public MyWorkCopy? MyWork() => Sync.State.Me is { } me && Sync.MyWorkOf(me) is { } copy && MyWorkCopies.Open(copy, Account.PersonalKey) is { } open
        ? open with { Lines = PhoneChanges.Over(open.Lines, Queue.Waiting()) } : null;

    /// <summary>Tasks came, but this phone hasn't the key for them, as with <see cref="CalendarLocked"/>.</summary>
    public bool WorkLocked => Sync.State.Me is { } me && Sync.MyWorkOf(me) is not null && MyWork() is null;

    /// <summary>
    /// My calendar as my PC last sent it, with what was changed here since, opened with the personal key the PC's code gave this phone. Null before any
    /// came; <see cref="CalendarLocked"/> says when one came but this phone can't open it.
    /// </summary>
    public IReadOnlyList<MyCalendarEntry>? MyCalendar() =>
        Sync.State.Me is { } me && Sync.MyCalendarOf(me) is { } copy && MyCalendarCopies.Open(copy, Account.PersonalKey) is { } entries
            ? PhoneChanges.Over(entries, Queue.Waiting()) : null;

    /// <summary>A calendar came, but this phone hasn't the key for it: signed in before Ignis sent calendars, or from another PC.</summary>
    public bool CalendarLocked => Sync.State.Me is { } me && Sync.MyCalendarOf(me) is { } copy && MyCalendarCopies.Open(copy, Account.PersonalKey) is null;

    /// <summary>
    /// Takes the business off the phone after signing out; signed in again, it all comes back from the server. The
    /// mailboxes the PC sent stay, as ones put on the phone by hand do: mail goes straight to the mail server.
    /// </summary>
    public void ForgetBusiness()
    {
        Store.ForgetBusiness();
        Account.ForgetPersonalKey();
        Sync.StartOver();
    }

    /// <summary>GitHub's list of releases, for the update check; the tests hand back their own.</summary>
    public Func<CancellationToken, Task<string>> FetchReleases { get; set; } = FetchFromGitHubAsync;

    private static async Task<string> FetchFromGitHubAsync(CancellationToken cancel)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        // GitHub turns away requests that don't say what's asking.
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Ignis-Phone");
        http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return await http.GetStringAsync(new Uri(Core.Phone.PhoneUpdates.Releases), cancel);
    }

    public async ValueTask DisposeAsync()
    {
        await SettleAsync();
        Sync.Dispose();
        Account.Dispose();
        await reading.DisposeAsync();
        await Mail.DisposeAsync();
        Store.Dispose();
    }
}
