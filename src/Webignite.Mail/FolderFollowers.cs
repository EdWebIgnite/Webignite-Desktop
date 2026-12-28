using Webignite.Core.Mail;
using Webignite.Data;

namespace Webignite.Mail;

/// <summary>
/// What goes along when a folder is renamed or moved, by the person or by an assistant: the rules moving mail into it,
/// snoozed mail that goes back to it (or to a folder inside it), and the money folders, which go by name.
/// </summary>
public static class FolderFollowers
{
    /// <summary>The setting the money folders are kept in.</summary>
    public const string MoneySetting = "money-sort";

    /// <summary>Points everything at the folder's new path. Returns how many rules went along.</summary>
    public static int Follow(LocalStore store, string accountId, string from, string to, string? separator)
    {
        if (from == to)
            return 0;
        var following = MailRules.MovingInto(store.GetSetting<MailRuleSettings>(MailRuleSettings.SettingName)?.Rules ?? [], accountId, from, separator).Count;
        if (following > 0)
            store.ChangeSetting<MailRuleSettings>(MailRuleSettings.SettingName, now =>
                (now ?? new()) with { Rules = MailRules.FolderRenamed((now ?? new()).Rules, accountId, from, to, separator) });
        if (store.GetSetting<SnoozeSettings>(SnoozeSettings.SettingName) is { Snoozed.Count: > 0 })
            store.ChangeSetting<SnoozeSettings>(SnoozeSettings.SettingName, now =>
                (now ?? new()) with { Snoozed = Snooze.FolderRenamed((now ?? new()).Snoozed, accountId, from, to, separator) });
        // The money folders go by name, for every mailbox: another mailbox still using the old name keeps it.
        var (was, name) = (Name(from, separator), Name(to, separator));
        var elsewhere = store.ListMailAccounts().Where(a => a.Id != accountId).SelectMany(a => store.ListMailFolders(a.Id));
        var money = store.GetSetting<MoneySortSettings>(MoneySetting) ?? new();
        if (was != name && !ReferenceEquals(MoneyMail.FolderRenamed(money, was, name), money) && !elsewhere.Any(f => f.Name.Equals(was, StringComparison.OrdinalIgnoreCase)))
            store.ChangeSetting<MoneySortSettings>(MoneySetting, now => MoneyMail.FolderRenamed(now ?? new(), was, name));
        return following;
    }

    private static string Name(string path, string? separator) => FolderNames.MovedInto(path, "", separator);
}
