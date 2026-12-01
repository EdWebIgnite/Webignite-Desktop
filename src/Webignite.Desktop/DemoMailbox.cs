using Webignite.Core.Mail;
using Webignite.Data;

namespace Webignite.Desktop;

/// <summary>
/// The demo's mailbox has no server, so moving its mail (Archive, Move, Snooze and Undo) moves the copy kept on this
/// PC instead: the mail and its words go to the other folder under a new number, as a server would do it.
/// </summary>
public static class DemoMailbox
{
    public static IReadOnlyList<MailMoved> Move(LocalStore store, MailAccount account, IReadOnlyList<MailSummary> mail, string target)
    {
        var moving = mail.Where(m => m.Folder != target).ToList();
        if (moving.Count == 0)
            return [];
        if (!store.ListMailFolders(account.Id).Any(f => f.Path == target))
            store.SaveMailFolder(new MailFolder { AccountId = account.Id, Path = target, Name = target });
        var next = store.ListMailSummaries(account.Id, target, 5000).Select(m => m.Uid).DefaultIfEmpty(0u).Max() + 1;
        var newUids = new Dictionary<(string Folder, uint Uid), uint>();
        var moved = new List<MailSummary>();
        foreach (var m in moving)
        {
            var uid = next++;
            newUids[(m.Folder, m.Uid)] = uid;
            moved.Add(m with { Folder = target, Uid = uid });
            if (store.GetMailBody(account.Id, m.Folder, m.Uid) is { } body)
                store.SaveMailBody(account.Id, target, uid, body);
        }
        store.SaveMailSummaries(moved);
        foreach (var group in moving.GroupBy(m => m.Folder))
            store.DeleteMailMessages(account.Id, group.Key, group.Select(m => m.Uid).ToList());
        return MailMoves.Moved(moving, target, newUids);
    }

    /// <summary>The demo's Archive folder, as the mailbox has one.</summary>
    public static string ArchivePath(LocalStore store, MailAccount account) =>
        FolderNames.Archive(store.ListMailFolders(account.Id))?.Path ?? "Archive";
}
