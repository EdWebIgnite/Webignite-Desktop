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
    /// <param name="microsoftHandler">How Microsoft's sign-in is reached; the tests hand over a made-up one.</param>
    public PhoneServices(IPhone phone, TimeProvider? clock = null, HttpMessageHandler? syncHandler = null, HttpMessageHandler? microsoftHandler = null)
    {
        Phone = phone;
        Clock = clock ?? TimeProvider.System;
        Directory.CreateDirectory(phone.DataFolder);
        Store = new LocalStore(Path.Combine(phone.DataFolder, "ignis-phone.db"), new Vault(phone.VaultKey()), Clock);
        // One for all that signs in to mail: a Microsoft mailbox's token is the one the PC sent, and the phone doesn't
        // swap it for its own.
        mailTokens = new MailTokens(phone.Secrets, microsoftHandler) { KeepsNewer = false };
        Mail = new MailService(Store, phone.Secrets, mailTokens) { CountsUnread = true };
        reading = new MailService(Store, phone.Secrets, mailTokens);
        Account = new AccountClient(Store, phone.Secrets, syncHandler) { PullAtMost = PhoneBusiness.PullAtMost, PullWait = PhoneBusiness.PullWait };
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
    private readonly MailTokens mailTokens;

    /// <summary>A watch on the inboxes, which signs in as the rest of the phone's mail does. Whoever asks for it puts it away.</summary>
    internal MailWatch NewWatch() => new(Phone.Secrets, mailTokens);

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
        var stop = stopSync = new CancellationTokenSource();
        return syncing = Task.Run(async () =>
        {
            using var either = CancellationTokenSource.CreateLinkedTokenSource(cancel, stop.Token);
            try
            {
                return await SyncNowAsync(either.Token);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested && !cancel.IsCancellationRequested)
            {
                return new SyncResult(Skipped: true);
            }
        }, CancellationToken.None);
    }

    private Task<SyncResult>? syncing;
    private CancellationTokenSource? stopSync;

    /// <summary>
    /// Breaks off a sync under way and waits until it has let go, for signing out: a page on a slow line may take minutes
    /// (<see cref="PhoneBusiness.PullWait"/>), and all it brings would go from the phone again at once.
    /// </summary>
    public Task StopSyncAsync()
    {
        stopSync?.Cancel();
        return SettleAsync();
    }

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
        if (!Account.IsSignedIn)
        {
            // Signed in when this began and not now: the server said the sign-in is over.
            SignedOutByServer();
            return result;
        }
        UseCurrency();
        if (result.Worked)
            await TakeMailboxesAsync(cancel);
        PhoneReminders.Plan(this);
        return result;
    }

    private const string SignedOutName = "phone-signed-out";

    /// <summary>
    /// The sync server ended this phone's sign-in (the password was changed, Sign out other PCs was picked on the PC, or it
    /// ran its 90 days), which the phone only learns at its next sync, open or not. The shell puts the business screens
    /// away and says so (<see cref="SignedOut"/>).
    /// </summary>
    public event Action? SignedOutByItself;

    /// <summary>
    /// Set once the server ended the sign-in, until the phone is signed in again or, with nothing kept, the person has
    /// been told: whether something changed here that hadn't been sent was kept for then. Null otherwise.
    /// </summary>
    public PhoneSignedOut? SignedOut => Store.GetSetting<PhoneSignedOut>(SignedOutName);

    /// <summary>The person was told. What was kept is still remembered, with the workspace it belongs to, until the phone is signed in again.</summary>
    public void ToldSignedOut() => Store.SetSetting(SignedOutName, SignedOut is { KeptUnsent: true } kept ? kept with { Told = true } : null);

    // As signing out in Settings: the business goes from the phone, so a phone that was lost has none of it. Nobody was
    // asked this time, so what was made or changed here and never reached the server is kept, out of sight, and goes once
    // the phone is signed in to the same workspace again.
    private void SignedOutByServer()
    {
        var unsent = Sync.DocumentsToSend;
        var kept = unsent.Count > 0 || Queue.Waiting().Count > 0;
        var workspace = Sync.State.WorkspaceId;
        Forget(kept ? unsent : null);
        Store.SetSetting(SignedOutName, new PhoneSignedOut(kept, kept ? workspace : ""));
        PhoneReminders.Plan(this);
        Phone.DrawWidgets();
        SignedOutByItself?.Invoke();
    }

    /// <summary>
    /// The phone was signed in from the PC's code. What was kept from before the server ended the last sign-in belongs to
    /// that workspace: signed in to another one, it is let go of rather than sent there.
    /// </summary>
    public void SignedInTo(string workspaceId)
    {
        // Only what was kept goes: the personal key is this sign-in's own, given a moment ago with the PC's code.
        if (SignedOut is { KeptUnsent: true } before && before.WorkspaceId != workspaceId)
            ForgetWhatCameOver(null);
        Store.SetSetting<PhoneSignedOut?>(SignedOutName, null);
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

    /// <summary>Mailboxes my PC sent were put on the phone just now; said on the thread the sync runs on.</summary>
    public event Action? MailboxesCame;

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
        // Said before their folders are fetched, which takes a while for each: the inbox can show meanwhile.
        if (added.Count > 0)
            MailboxesCame?.Invoke();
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

    /// <summary>
    /// The id an entry added on this phone has now: the PC's answer says so when it got another one there (an entry
    /// Google keeps). The id itself for anything else.
    /// </summary>
    public string EntryNow(string id) =>
        Sync.State.Me is { } me && Sync.PhoneAnswersOf(me) is { } copy && PhoneChanges.Open(copy, Account.PersonalKey) is { } answers
        && answers.LastOrDefault(a => a.From == id && a.Became is not null) is { Became: { } became } ? became : id;

    /// <summary>A calendar came, but this phone hasn't the key for it: signed in before Ignis sent calendars, or from another PC.</summary>
    public bool CalendarLocked => Sync.State.Me is { } me && Sync.MyCalendarOf(me) is { } copy && MyCalendarCopies.Open(copy, Account.PersonalKey) is null;

    /// <summary>
    /// Takes the business off the phone after signing out, with the business's settings, who is who and where the sync was
    /// up to; signed in again, it all comes back from the server, and signed in to another workspace nothing of this one
    /// is left to mix with it. The mailboxes the PC sent stay, as ones put on the phone by hand do: mail goes straight to
    /// the mail server.
    /// </summary>
    public void ForgetBusiness() => Forget(null);

    private void Forget(IReadOnlyCollection<string>? unsent)
    {
        ForgetWhatCameOver(unsent);
        Account.ForgetPersonalKey();
    }

    private void ForgetWhatCameOver(IReadOnlyCollection<string>? unsent)
    {
        Store.ForgetBusiness(unsent);
        // The currency came with the business's settings, which went too.
        UseCurrency();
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
        mailTokens.Dispose();
        Store.Dispose();
    }
}

/// <summary>The sync server ended the phone's sign-in.</summary>
/// <param name="KeptUnsent">Something made or changed here hadn't been sent, and was kept.</param>
/// <param name="WorkspaceId">The workspace that belongs to, so it never goes to another.</param>
/// <param name="Told">The person has been told.</param>
public sealed record PhoneSignedOut(bool KeptUnsent, string WorkspaceId, bool Told = false);
