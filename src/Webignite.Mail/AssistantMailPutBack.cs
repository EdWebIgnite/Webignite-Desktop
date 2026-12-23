using Webignite.Core.Mail;
using Webignite.Data;

namespace Webignite.Mail;

/// <summary>
/// Puts back what Claude or ChatGPT did to mail: mail moved goes back to the folders it came from, a folder made is
/// removed again (only while empty), a renamed or moved folder takes its old name and place, a removed folder is made
/// again, and a rule goes back to how it was. Rules moving mail into a folder follow it back.
/// </summary>
public sealed class AssistantMailPutBack(LocalStore store, MailService mail)
{
    /// <summary>The changes in the list of what assistants changed that this puts back.</summary>
    public static bool Handles(string? field) => field is "mail-moved" or MailRuleUndo.Field
        or AssistantMailMoves.FolderMovedField or AssistantMailMoves.FolderMadeField
        or AssistantMailMoves.FolderRenamedField or AssistantMailMoves.FolderRemovedField;

    /// <summary>Puts it back and marks it so; a problem in plain words when it can't, else null.</summary>
    public async Task<string?> ApplyAsync(AssistantLog.Entry entry, CancellationToken cancel = default)
    {
        if (!entry.CanPutBack)
            return "That has been put back already.";
        string? problem;
        if (entry.Field == MailRuleUndo.Field)
            problem = PutRuleBack(entry);
        else if (store.ListMailAccounts().FirstOrDefault(a => a.Id == entry.RecordId) is not { } account)
            problem = "That mailbox isn't on this PC any more.";
        else
        {
            try
            {
                problem = entry.Field switch
                {
                    "mail-moved" => await PutMailBackAsync(account, entry, cancel),
                    AssistantMailMoves.FolderMovedField => await PutFolderBackAsync(account, entry, cancel),
                    AssistantMailMoves.FolderMadeField => await RemoveMadeAsync(account, entry, cancel),
                    AssistantMailMoves.FolderRenamedField => await RenameBackAsync(account, entry, cancel),
                    AssistantMailMoves.FolderRemovedField => await MakeAgainAsync(account, entry, cancel),
                    _ => "That can't be put back.",
                };
            }
            catch (MailException e)
            {
                problem = e.Message;
            }
        }
        if (problem is null)
            AssistantLog.MarkPutBack(store, entry.Id);
        return problem;
    }

    private string? PutRuleBack(AssistantLog.Entry entry)
    {
        if (MailRuleUndo.PutBack(Rules().Rules, entry.Before) is null)
            return "That can't be put back.";
        store.ChangeSetting<MailRuleSettings>(MailRuleSettings.SettingName, now =>
            (now ?? new()) with { Rules = MailRuleUndo.PutBack((now ?? new()).Rules, entry.Before) ?? (now ?? new()).Rules });
        return null;
    }

    private async Task<string?> PutMailBackAsync(MailAccount account, AssistantLog.Entry entry, CancellationToken cancel)
    {
        var groups = AssistantMailMoves.PutBack(account.Id, entry.Before);
        if (groups.Count == 0)
            return "That can't be put back.";
        foreach (var (folder, moved) in groups)
            await mail.MoveAsync(account, moved, folder, cancel);
        return null;
    }

    private async Task<string?> PutFolderBackAsync(MailAccount account, AssistantLog.Entry entry, CancellationToken cancel)
    {
        if (AssistantMailMoves.FolderBack(entry.Before) is not { } back)
            return "That can't be put back.";
        var path = await mail.MoveFolderAsync(account, back.Path, back.Into, cancel);
        RulesFollow(account, back.Path, path);
        return null;
    }

    private async Task<string?> RemoveMadeAsync(MailAccount account, AssistantLog.Entry entry, CancellationToken cancel)
    {
        if (string.IsNullOrEmpty(entry.Before))
            return "That can't be put back.";
        if (MailRules.MovingInto(Rules().Rules, account.Id, entry.Before).Count > 0)
            return "A mail rule moves mail into that folder, so it stays. Change or remove the rule first.";
        await mail.DeleteFolderAsync(account, entry.Before, cancel);
        return null;
    }

    private async Task<string?> RenameBackAsync(MailAccount account, AssistantLog.Entry entry, CancellationToken cancel)
    {
        if (AssistantMailMoves.FolderBack(entry.Before) is not { } back)
            return "That can't be put back.";
        await mail.RenameFolderAsync(account, back.Path, back.Into, cancel);
        RulesFollow(account, back.Path, FolderNames.Renamed(back.Path, back.Into));
        return null;
    }

    private async Task<string?> MakeAgainAsync(MailAccount account, AssistantLog.Entry entry, CancellationToken cancel)
    {
        if (string.IsNullOrEmpty(entry.Before))
            return "That can't be put back.";
        if (store.ListMailFolders(account.Id).Any(f => f.Path == entry.Before))
            return null;
        var parent = FolderNames.Parent(entry.Before);
        await mail.CreateFolderAsync(account, parent.Length == 0 ? null : parent, entry.Before[(parent.Length == 0 ? 0 : parent.Length + 1)..], cancel);
        return null;
    }

    private MailRuleSettings Rules() => store.GetSetting<MailRuleSettings>(MailRuleSettings.SettingName) ?? new MailRuleSettings();

    private void RulesFollow(MailAccount account, string from, string to)
    {
        if (from != to && MailRules.MovingInto(Rules().Rules, account.Id, from).Count > 0)
            store.ChangeSetting<MailRuleSettings>(MailRuleSettings.SettingName, now =>
                (now ?? new()) with { Rules = MailRules.FolderRenamed((now ?? new()).Rules, account.Id, from, to) });
    }
}
