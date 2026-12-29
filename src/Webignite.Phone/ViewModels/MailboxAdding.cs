using Webignite.Core.Mail;
using Webignite.Mail;

namespace Webignite.Phone.ViewModels;

/// <summary>Checks a mailbox with its server, keeps it and its password on the phone, and fetches its folders.</summary>
internal static class MailboxAdding
{
    /// <summary>The problem, worded for the person, or null once the mailbox is kept.</summary>
    public static async Task<string?> AddAsync(PhoneServices services, MailAccount account, string password, Func<MailAccount, string, Task<string?>>? test = null)
    {
        if (services.Store.ListMailAccounts().Any(a => string.Equals(a.Address, account.Address, StringComparison.OrdinalIgnoreCase)))
            return account.Address + " is already on this phone.";
        var problem = await Task.Run(() => (test ?? ((a, p) => MailService.TestAsync(a, p)))(account, password));
        if (problem is not null)
            return problem;
        var kept = services.Store.SaveMailAccount(account);
        services.Mail.SavePassword(kept, password);
        services.MailboxAdded(kept.Address);
        try
        {
            await services.MailAsync(mail => mail.SyncAccountAsync(kept));
        }
        catch (MailException e)
        {
            PhoneBackground.Note("Fetching the new mailbox's folders", e);
        }
        return null;
    }
}
