using Webignite.Core.Calendar;
using Webignite.Core.Documents;
using Webignite.Core.Projects;
using Webignite.Data;
using Webignite.Mail;
using Webignite.Services;

namespace Webignite.Phone;

/// <summary>
/// Everything the phone's screens share: its own database (the same tables as the PC, kept only on the phone),
/// the mail service the PC uses, the sign-in to the sync server and what it brings (clients, contacts, quotes,
/// invoices, my tasks and calendar, only ever read), and the phone itself. Mail goes straight between the phone and the mail server; it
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
        Account = new AccountClient(Store, phone.Secrets, syncHandler);
        Sync = new SyncService(Store, Account, Clock) { OnlyTakes = PhoneBusiness.Takes };
    }

    public IPhone Phone { get; }
    public TimeProvider Clock { get; }
    public LocalStore Store { get; }
    public MailService Mail { get; }

    /// <summary>The sign-in to the sync server, as on the PC; the phone signs in from the PC's QR code, never with the password.</summary>
    public AccountClient Account { get; }

    /// <summary>Brings clients, contacts, quotes and invoices from the sync server; it only reads, and never sends anything.</summary>
    public SyncService Sync { get; }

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
        return syncing = SyncNowAsync(cancel);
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
        return result;
    }

    /// <summary>Amounts in the currency picked on the PC (Settings, Quotes and invoices), which comes over with the rest.</summary>
    public void UseCurrency() =>
        Money.Currency = Store.GetSetting<DocumentSettings>("documents")?.Currency ?? Currencies.Default;

    /// <summary>My tasks as my PC last sent them; null before any came, or when no PC sends them yet.</summary>
    public MyWorkCopy? MyWork() => Sync.State.Me is { } me ? Sync.MyWorkOf(me) : null;

    /// <summary>
    /// My calendar as my PC last sent it, opened with the personal key the PC's code gave this phone. Null before any
    /// came; <see cref="CalendarLocked"/> says when one came but this phone can't open it.
    /// </summary>
    public IReadOnlyList<MyCalendarEntry>? MyCalendar() =>
        Sync.State.Me is { } me && Sync.MyCalendarOf(me) is { } copy ? MyCalendarCopies.Open(copy, Account.PersonalKey) : null;

    /// <summary>A calendar came, but this phone hasn't the key for it: signed in before Ignis sent calendars, or from another PC.</summary>
    public bool CalendarLocked => Sync.State.Me is { } me && Sync.MyCalendarOf(me) is { } copy && MyCalendarCopies.Open(copy, Account.PersonalKey) is null;

    /// <summary>Takes the business off the phone after signing out; signed in again, it all comes back from the server.</summary>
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
        await Mail.DisposeAsync();
        Store.Dispose();
    }
}
