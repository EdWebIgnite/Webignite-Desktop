using Webignite.Core.Mail;
using Webignite.Data;

namespace Webignite.Mail;

/// <summary>
/// Claude and ChatGPT filing mail: making folders and moving mail between them, Trash and Junk included, never
/// deleting. Each move is written in the list of what they changed, with Put back (Settings, Claude and ChatGPT).
/// </summary>
public sealed partial class AssistantTools
{
    public sealed record FolderMade(string Mailbox, string Name, string Path, bool AlreadyThere);

    public sealed record MailFiled(string Mailbox, string Folder, int Moved, int AlreadyThere, IReadOnlyList<string> NewIds, string? Note);

    /// <summary>Makes a mail folder, inside another or, when none is given, inside the inbox. One already there is used as it is.</summary>
    public async Task<FolderMade> CreateFolderAsync(string? mailbox, string name, string? parent, string who, CancellationToken cancel = default)
    {
        if (AssistantMailMoves.CheckFolderName(name) is { } problem)
            throw new AssistantException(problem);
        var account = OneMailbox(mailbox);
        var folders = store.ListMailFolders(account.Id);
        var parentPath = string.IsNullOrWhiteSpace(parent)
            ? folders.FirstOrDefault(f => f.Role == FolderRole.Inbox)?.Path ?? "INBOX"
            : OneFolder(account, parent).Path;
        var wanted = name.Trim();
        // The server's separator is one character, whatever it is ("/" or "."), so a folder directly inside the parent
        // has a path one longer than both.
        var already = folders.FirstOrDefault(f => f.Path.Length == parentPath.Length + 1 + wanted.Length
            && f.Path.StartsWith(parentPath, StringComparison.OrdinalIgnoreCase) && f.Path.EndsWith(wanted, StringComparison.OrdinalIgnoreCase));
        if (already is not null)
            return new FolderMade(account.Address, already.Name, already.Path, true);
        var made = await mail.CreateFolderAsync(account, parentPath, wanted, cancel);
        AssistantLog.Add(store, clock.GetUtcNow(), who, "mail", account.Id, $"Made the mail folder {made.Name} in {account.Address}");
        AssistantSignal.Touch(store, "mail", clock);
        return new FolderMade(account.Address, made.Name, made.Path, false);
    }

    /// <summary>
    /// Moves mail into a folder of the same mailbox. Archive is made if the mailbox has none yet; any other folder
    /// has to be there already. Returns each mail's new id.
    /// </summary>
    public async Task<MailFiled> MoveAsync(IReadOnlyList<string>? ids, string folder, string who, CancellationToken cancel = default)
    {
        var (wanted, problem) = AssistantMailMoves.CheckIds(ids);
        if (problem is not null)
            throw new AssistantException(problem);
        var found = wanted.Select(Find).ToList();
        if (found.Select(f => f.Account.Id).Distinct(StringComparer.Ordinal).Count() > 1)
            throw new AssistantException("Those are in more than one mailbox. Mail can't move between mailboxes: move each mailbox's mail on its own.");
        var account = found[0].Account;
        var target = await TargetAsync(account, folder, cancel);
        var mailToMove = found.Select(f => f.Summary).Where(m => m.Folder != target.Path).ToList();
        var alreadyThere = found.Count - mailToMove.Count;
        var moved = mailToMove.Count == 0 ? [] : await mail.MoveAsync(account, mailToMove, target.Path, cancel);
        if (mailToMove.Count > 0)
        {
            var said = AssistantMailMoves.Said(mailToMove.Count, target.Name, account.Address);
            // Put back needs to know where each went; mail whose new number the server didn't say can't be put back.
            if (moved.Count > 0)
                AssistantLog.Add(store, clock.GetUtcNow(), who, "mail", account.Id, said, field: "mail-moved", before: AssistantMailMoves.Keep(moved));
            else
                AssistantLog.Add(store, clock.GetUtcNow(), who, "mail", account.Id, said);
            AssistantSignal.Touch(store, "mail", clock);
        }
        var note = moved.Count < mailToMove.Count
            ? $"The mail server didn't say the new number of {mailToMove.Count - moved.Count}, so search {target.Name} again to find them."
            : null;
        return new MailFiled(account.Address, target.Name, mailToMove.Count, alreadyThere, [.. moved.Select(m => AssistantMail.Id(m.Now))], note);
    }

    private async Task<MailFolder> TargetAsync(MailAccount account, string folder, CancellationToken cancel)
    {
        if (string.IsNullOrWhiteSpace(folder))
            throw new AssistantException("Say which folder to move the mail to: a name or path from list_mailboxes, or Inbox, Archive, Trash or Junk.");
        var folders = store.ListMailFolders(account.Id);
        if (folder.Trim().Equals("archive", StringComparison.OrdinalIgnoreCase) && FolderNames.Archive(folders) is null && !Matches(folders, folder).Any())
            return await mail.CreateFolderAsync(account, null, "Archive", cancel);
        return OneFolder(account, folder);
    }

    private MailFolder OneFolder(MailAccount account, string folder)
    {
        var matches = Matches(store.ListMailFolders(account.Id), folder).ToList();
        // A full path is exact; a bare name found in two places needs the path.
        var exact = matches.Where(f => f.Path.Equals(folder.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
        if (exact.Count == 1)
            return exact[0];
        return matches.Count switch
        {
            1 => matches[0],
            0 => throw new AssistantException($"{account.Address} has no folder called {folder.Trim()}. Make it with create_mail_folder, or pick one from list_mailboxes."),
            _ => throw new AssistantException($"{account.Address} has more than one folder called {folder.Trim()}: {string.Join(", ", matches.Select(f => f.Path))}. Give the path."),
        };
    }

    private static IEnumerable<MailFolder> Matches(IEnumerable<MailFolder> folders, string folder)
    {
        var wanted = folder.Trim();
        return folders.Where(f => f.Path.Equals(wanted, StringComparison.OrdinalIgnoreCase) || f.Name.Equals(wanted, StringComparison.OrdinalIgnoreCase)
            || f.Role != FolderRole.Other && f.Role.ToString().Equals(wanted, StringComparison.OrdinalIgnoreCase));
    }

    private MailAccount OneMailbox(string? mailbox)
    {
        var visible = Visible();
        if (AssistantMail.FindMailbox(visible, mailbox) is { } named)
            return named;
        if (!string.IsNullOrWhiteSpace(mailbox))
            throw new AssistantException($"No mailbox shared with assistants is called {mailbox.Trim()}. See list_mailboxes.");
        return visible.Count switch
        {
            1 => visible[0],
            0 => throw new AssistantException("No mailbox is shared with assistants. Eddie shares one in its settings in Mail."),
            _ => throw new AssistantException("Say which mailbox: more than one is shared. See list_mailboxes."),
        };
    }
}
