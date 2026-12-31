using Webignite.Core.Mail;
using Webignite.Data;

namespace Webignite.Mail;

/// <summary>
/// Claude and ChatGPT filing mail: making, renaming and removing folders (only empty ones of the person's own) and
/// moving mail between them, never into Trash or Junk and never deleting mail: mail they think should go goes to To
/// Delete for Eddie. Each move is written in the list of what they changed, with Put back (Settings, Claude and ChatGPT).
/// </summary>
public sealed partial class AssistantTools
{
    public sealed record FolderMade(string Mailbox, string Name, string Path, bool AlreadyThere);

    public sealed record FolderRenamed(string Mailbox, string From, string To, string Path, int RulesFollowed);

    public sealed record FolderRemoved(string Mailbox, string Name, string Path);

    public sealed record FolderMoved(string Mailbox, string Name, string From, string Path, int RulesFollowed);

    public sealed record MailFiled(string Mailbox, string Folder, int Moved, int AlreadyThere, IReadOnlyList<string> NewIds, string? Checked, string? Note);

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
        AssistantLog.Add(store, clock.GetUtcNow(), who, "mail", account.Id, $"Made the mail folder {made.Name} in {account.Address}",
            field: AssistantMailMoves.FolderMadeField, before: made.Path);
        AssistantSignal.Touch(store, "mail", clock);
        return new FolderMade(account.Address, made.Name, made.Path, false);
    }

    /// <summary>
    /// Renames one of the person's own folders (never Inbox, Sent, Drafts, Archive, Junk or Trash). Rules moving mail
    /// into it follow it to its new name.
    /// </summary>
    public async Task<FolderRenamed> RenameFolderAsync(string? mailbox, string folder, string name, string who, CancellationToken cancel = default)
    {
        var account = OneMailbox(mailbox);
        var target = OwnFolder(account, folder, "renamed");
        var folders = store.ListMailFolders(account.Id);
        if ((FolderNames.Check(name ?? "", FolderNames.Children(folders, FolderNames.Parent(target.Path, target.Separator)), target.Name) ?? AssistantMailMoves.CheckFolderName(name)) is { } problem)
            throw new AssistantException(problem);
        var wanted = name!.Trim();
        if (wanted == target.Name)
            return new FolderRenamed(account.Address, target.Name, wanted, target.Path, 0);
        await mail.RenameFolderAsync(account, target.Path, wanted, cancel);
        var path = FolderNames.Renamed(target.Path, wanted, target.Separator);
        var following = FolderFollowers.Follow(store, account.Id, target.Path, path, target.Separator);
        AssistantLog.Add(store, clock.GetUtcNow(), who, "mail", account.Id, $"Renamed the mail folder {target.Name} to {wanted} in {account.Address}",
            field: AssistantMailMoves.FolderRenamedField, before: AssistantMailMoves.KeepFolder(path, target.Name));
        AssistantSignal.Touch(store, "mail", clock);
        return new FolderRenamed(account.Address, target.Name, wanted, path, following);
    }

    /// <summary>
    /// Moves one of the person's own folders, with everything inside it, into another folder, or back up to the inbox
    /// when <paramref name="into"/> is Inbox. Rules moving mail into it, or a folder inside it, follow it. Put back
    /// moves it back.
    /// </summary>
    public async Task<FolderMoved> MoveFolderAsync(string? mailbox, string folder, string into, string who, CancellationToken cancel = default)
    {
        var account = OneMailbox(mailbox);
        var moving = OwnFolder(account, folder, "moved");
        if (string.IsNullOrWhiteSpace(into))
            throw new AssistantException("Say which folder to move it into: a name or path from list_mailboxes, or Inbox.");
        var folders = store.ListMailFolders(account.Id);
        var target = OneFolder(account, into);
        if (Snooze.IsSnoozeFolder(target))
            throw new AssistantException($"{target.Name} is where Ignis keeps snoozed mail, so folders don't go inside it.");
        if (AssistantMailMoves.CheckFolderMove(moving, target, folders) is { } problem)
            throw new AssistantException(problem);
        var wasIn = FolderNames.Parent(moving.Path, moving.Separator);
        if (wasIn == target.Path)
            return new FolderMoved(account.Address, moving.Name, wasIn, moving.Path, 0);
        var path = await mail.MoveFolderAsync(account, moving.Path, target.Path, cancel);
        var following = FolderFollowers.Follow(store, account.Id, moving.Path, path, moving.Separator);
        AssistantLog.Add(store, clock.GetUtcNow(), who, "mail", account.Id, $"Moved the mail folder {moving.Name} into {target.Name} in {account.Address}",
            field: AssistantMailMoves.FolderMovedField, before: AssistantMailMoves.KeepFolder(path, wasIn));
        AssistantSignal.Touch(store, "mail", clock);
        return new FolderMoved(account.Address, moving.Name, wasIn, path, following);
    }

    /// <summary>
    /// Removes one of the person's own folders, only when it is empty with no folders inside it, and no rule moves mail
    /// into it. Mail is never deleted this way.
    /// </summary>
    public async Task<FolderRemoved> RemoveFolderAsync(string? mailbox, string folder, string who, CancellationToken cancel = default)
    {
        var account = OneMailbox(mailbox);
        var target = OwnFolder(account, folder, "removed");
        var folders = store.ListMailFolders(account.Id);
        if (folders.Any(f => f.Path != target.Path && FolderNames.IsAtOrInside(f.Path, target.Path, target.Separator)))
            throw new AssistantException($"{target.Name} has folders inside it. Only an empty folder with nothing inside it can be removed.");
        // Whether it is empty is asked of the mail server itself, as the count here can be a few minutes old.
        var rules = store.GetSetting<MailRuleSettings>(MailRuleSettings.SettingName) ?? new MailRuleSettings();
        if (MailRules.MovingInto(rules.Rules, account.Id, target.Path, target.Separator).Count is > 0 and var count)
            throw new AssistantException($"{count} mail rule{(count == 1 ? "" : "s")} move{(count == 1 ? "s" : "")} mail into {target.Name}, so it stays. "
                + "The user can change or remove the rule in Mail, Rules first.");
        await mail.DeleteFolderAsync(account, target.Path, cancel);
        AssistantLog.Add(store, clock.GetUtcNow(), who, "mail", account.Id, $"Removed the empty mail folder {target.Name} from {account.Address}",
            field: AssistantMailMoves.FolderRemovedField, before: target.Path);
        AssistantSignal.Touch(store, "mail", clock);
        return new FolderRemoved(account.Address, target.Name, target.Path);
    }

    /// <summary>A folder the person made, which can be renamed or removed; Ignis's own Snoozed folder stays too.</summary>
    private MailFolder OwnFolder(MailAccount account, string? folder, string what)
    {
        if (string.IsNullOrWhiteSpace(folder))
            throw new AssistantException("Say which folder: a name or path from list_mailboxes.");
        var found = OneFolder(account, folder);
        if (!FolderNames.CanChange(found))
            throw new AssistantException($"{found.Name} is one of the mailbox's own folders (Inbox, Sent, Drafts, Archive, Junk or Trash) and can't be {what}.");
        if (Snooze.IsSnoozeFolder(found))
            throw new AssistantException($"{found.Name} is where Ignis keeps snoozed mail, so it can't be {what}.");
        return found;
    }

    /// <summary>
    /// Moves mail into a folder of the same mailbox, never Trash, Junk or Drafts. Archive and To Delete are made if the
    /// mailbox has none yet; any other folder has to be there already. Returns each mail's new id.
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
        var target = await TargetAsync(account, folder, who, cancel);
        var mailToMove = found.Select(f => f.Summary).Where(m => m.Folder != target.Path).ToList();
        var alreadyThere = found.Count - mailToMove.Count;
        IReadOnlyList<MailMoved> moved = [];
        MailPartlyMovedException? partly = null;
        try
        {
            if (mailToMove.Count > 0)
                moved = await mail.MoveAsync(account, mailToMove, target.Path, cancel);
        }
        catch (MailPartlyMovedException e)
        {
            // What did move is written down with Put back, and then the problem is told.
            (partly, moved, mailToMove) = (e, e.Moved, [.. e.Gone]);
        }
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
        if (partly is not null)
            throw partly;
        var check = mailToMove.Count == 0 ? null : AssistantMailMoves.Checked(await CheckAsync(account, mailToMove, moved, target.Path, cancel), target.Name);
        var note = moved.Count < mailToMove.Count
            ? $"The mail server didn't say the new number of {mailToMove.Count - moved.Count}, so search {target.Name} again to find them."
            : null;
        return new MailFiled(account.Address, target.Name, mailToMove.Count, alreadyThere, [.. moved.Select(m => AssistantMail.Id(m.Now))], check, note);
    }

    // A move is checked on the server so the assistant knows before it removes the folder the mail came from. A check
    // that can't be made is said, never taken for a yes.
    private async Task<MoveCheck?> CheckAsync(MailAccount account, IReadOnlyList<MailSummary> asked, IReadOnlyList<MailMoved> moved, string target, CancellationToken cancel)
    {
        try
        {
            var check = await mail.CheckMovedAsync(account, asked, moved, target, cancel);
            if (!AssistantMailMoves.AllLanded(check))
                AppLog.Write($"Mail moved by an assistant in {account.Address}: {check.Landed} of {check.Asked} found in {target}, {check.StillThere} still where they were.");
            return check;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            AppLog.Write($"Checking mail moved by an assistant in {account.Address}: {e.Message}");
            return null;
        }
    }

    private async Task<MailFolder> TargetAsync(MailAccount account, string folder, string who, CancellationToken cancel)
    {
        if (string.IsNullOrWhiteSpace(folder))
            throw new AssistantException($"Say which folder to move the mail to: a name or path from list_mailboxes, or Inbox, Archive or {AssistantMailMoves.ToDelete}.");
        var folders = store.ListMailFolders(account.Id);
        if (folder.Trim().Equals("archive", StringComparison.OrdinalIgnoreCase) && FolderNames.Archive(folders) is null && !Matches(folders, folder).Any())
            return await MadeAsync(account, "Archive", who, cancel);
        if (folder.Trim().Equals(AssistantMailMoves.ToDelete, StringComparison.OrdinalIgnoreCase) && !Matches(folders, folder).Any())
            return await MadeAsync(account, AssistantMailMoves.ToDelete, who, cancel);
        var target = OneFolder(account, folder);
        return AssistantMailMoves.CheckTarget(target) is { } problem ? throw new AssistantException(problem) : target;
    }

    // A folder made on the way to moving mail is written down like one asked for.
    private async Task<MailFolder> MadeAsync(MailAccount account, string name, string who, CancellationToken cancel)
    {
        var made = await mail.CreateFolderAsync(account, null, name, cancel);
        AssistantLog.Add(store, clock.GetUtcNow(), who, "mail", account.Id, $"Made the mail folder {made.Name} in {account.Address}");
        return made;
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
            0 => throw new AssistantException("No mailbox is shared with assistants. The user shares one in its settings in Mail."),
            _ => throw new AssistantException("Say which mailbox: more than one is shared. See list_mailboxes."),
        };
    }
}
