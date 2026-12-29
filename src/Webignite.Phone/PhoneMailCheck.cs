using Webignite.Core.Mail;
using Webignite.Core.Phone;
using Webignite.Mail;

namespace Webignite.Phone;

/// <summary>
/// The look for new mail the Android app runs about every 15 minutes, open or not: once signed in, what changed on the
/// PC comes over first (mailboxes added there among it); then each mailbox's inbox is brought up to date and the mail to tell about is handed back (<see cref="PhoneNewMail"/>). The newest mail of each inbox is
/// remembered as told, here and whenever the inbox is shown in the app, so nothing already seen is told about again.
/// </summary>
public static class PhoneMailCheck
{
    private const string ToldName = "phone-mail-told";

    public static async Task<IReadOnlyList<ArrivedMail>> RunAsync(PhoneServices services, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(services);
        // Mailboxes added or changed on the PC come first, so their new mail is looked for too.
        if (services.Account.IsSignedIn && PhoneBusiness.Due(services.Sync.State.LastSynced, services.Now))
            await services.SyncBusinessAsync(cancel);
        var found = new List<ArrivedMail>();
        var quiet = Quiet(services);
        foreach (var account in services.Store.ListMailAccounts().Where(a => !quiet.Contains(a.Id)))
        {
            var inbox = InboxOf(services, account);
            try
            {
                await services.Mail.SyncFolderAsync(account, inbox, cancel: cancel);
            }
            catch (MailException e)
            {
                PhoneBackground.Note("Looking for new mail in " + account.Address, e);
                continue;
            }
            var last = LastTold(services, account.Id, inbox);
            var mail = services.Store.ListMailSummaries(account.Id, inbox, 200);
            found.AddRange(PhoneNewMail.ToTell(mail, last)
                .Select(m => new ArrivedMail(account.Id, account.Address, inbox, m.Uid, m.From?.Display ?? "", m.Subject)));
            Remember(services, account.Id, PhoneNewMail.Told(mail, last));
        }
        return found;
    }

    /// <summary>The inbox was shown in the app: what's in it now has been seen, so it isn't told about later.</summary>
    public static void Seen(PhoneServices services, MailAccount account, string path)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(account);
        if (path != InboxOf(services, account))
            return;
        var last = LastTold(services, account.Id, path);
        Remember(services, account.Id, PhoneNewMail.Told(services.Store.ListMailSummaries(account.Id, path, 200), last));
    }

    private const string ShownName = "phone-mail-shown";

    /// <summary>
    /// What the notification lists: the mail just found and, while the last notification is still up
    /// (<paramref name="stillUp"/>), what it told about that is unread yet. Kept for the next one.
    /// </summary>
    public static IReadOnlyList<ArrivedMail> ToShow(PhoneServices services, IReadOnlyList<ArrivedMail> found, bool stillUp)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(found);
        if (found.Count == 0)
            return found;
        var earlier = stillUp ? services.Store.GetSetting<List<ArrivedMail>>(ShownName) ?? [] : [];
        var all = PhoneNewMail.With(found, earlier, m => services.Store.GetMailSummary(m.AccountId, m.Folder, m.Uid) is { Seen: false });
        services.Store.SetSetting(ShownName, all);
        return all;
    }

    private const string NumberingName = "phone-mail-numbering";

    // The newest mail told about. When the server has given the folder new numbers since, the old one means nothing, and
    // would keep new mail from ever being told about: it starts afresh, as a mailbox just added does.
    private static uint? LastTold(PhoneServices services, string accountId, string inbox)
    {
        var numbering = services.Store.ListMailFolders(accountId).FirstOrDefault(f => f.Path == inbox)?.UidValidity ?? 0;
        lock (Writing)
        {
            var told = Told(services);
            var numbers = services.Store.GetSetting<Dictionary<string, uint>>(NumberingName) ?? [];
            var was = numbers.GetValueOrDefault(accountId);
            if (numbering != 0 && was != numbering)
            {
                numbers[accountId] = numbering;
                services.Store.SetSetting(NumberingName, numbers);
                if (was != 0 && told.Remove(accountId))
                    services.Store.SetSetting(ToldName, told);
            }
            return told.TryGetValue(accountId, out var last) ? last : null;
        }
    }

    private const string QuietName = "phone-mail-quiet";

    /// <summary>Whether new mail in this mailbox is told about (Settings, on the phone); every mailbox is, until switched off.</summary>
    public static bool Tells(PhoneServices services, string accountId) => !Quiet(services).Contains(accountId);

    /// <summary>
    /// Switches telling about this mailbox's new mail on or off. Switched back on, it starts afresh: the next look
    /// tells nothing and remembers the newest, so what came while it was off isn't all told at once.
    /// </summary>
    public static void SetTells(PhoneServices services, string accountId, bool on)
    {
        ArgumentNullException.ThrowIfNull(services);
        lock (Writing)
        {
            var quiet = Quiet(services);
            if (on ? !quiet.Remove(accountId) : !quiet.Add(accountId))
                return;
            services.Store.SetSetting(QuietName, quiet);
            if (on)
            {
                var told = Told(services);
                if (told.Remove(accountId))
                    services.Store.SetSetting(ToldName, told);
            }
        }
    }

    private static HashSet<string> Quiet(PhoneServices services) =>
        services.Store.GetSetting<HashSet<string>>(QuietName) ?? [];

    private static string InboxOf(PhoneServices services, MailAccount account) =>
        services.Store.ListMailFolders(account.Id).FirstOrDefault(f => f.Role == FolderRole.Inbox)?.Path ?? "INBOX";

    private static Dictionary<string, uint> Told(PhoneServices services) =>
        services.Store.GetSetting<Dictionary<string, uint>>(ToldName) ?? [];

    // Read and written in one go, as the look in the background and the open app can both come here.
    private static readonly Lock Writing = new();

    private static void Remember(PhoneServices services, string accountId, uint? newest)
    {
        if (newest is not { } uid)
            return;
        lock (Writing)
        {
            var told = Told(services);
            if (told.TryGetValue(accountId, out var was) && was >= uid)
                return;
            told[accountId] = uid;
            services.Store.SetSetting(ToldName, told);
        }
    }
}
