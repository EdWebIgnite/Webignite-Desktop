using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Mail;
using Webignite.Mail;

namespace Webignite.Desktop.ViewModels;

/// <summary>
/// One line in a menu on the Mail page: the right-click menu on messages and the Categories and Move buttons.
/// The view turns these into menu items, so the menus stay in one place.
/// </summary>
public sealed record MailMenuItem(string Header, Func<Task>? Run = null)
{
    public IReadOnlyList<MailMenuItem> Items { get; init; } = [];
    public bool? Checked { get; init; }
    public string? Colour { get; init; }
    public string? Icon { get; init; }
    public string? Gesture { get; init; }
    public bool IsEnabled { get; init; } = true;
    public bool IsSeparator { get; init; }

    /// <summary>On the short menu that opens first; the rest wait behind More options.</summary>
    public bool Main { get; init; }

    /// <summary>In the row of big buttons along the top, icon over the words.</summary>
    public bool Quick { get; init; }

    public static MailMenuItem Separator { get; } = new("-") { IsSeparator = true };

    /// <summary>The header of the line on the short menu that opens the whole menu in its place.</summary>
    public const string MoreOptions = "More options";

    /// <summary>
    /// The short menu: only the main lines, separators tidied, with More options at the end when anything was left
    /// out. <paramref name="more"/> opens the whole menu.
    /// </summary>
    public static IReadOnlyList<MailMenuItem> Short(IReadOnlyList<MailMenuItem> all, Func<Task> more)
    {
        var kept = new List<MailMenuItem>();
        foreach (var item in all.Where(i => i.Main || i.Quick || i.IsSeparator))
            if (!item.IsSeparator || kept.Count > 0 && !kept[^1].IsSeparator)
                kept.Add(item);
        while (kept.Count > 0 && kept[^1].IsSeparator)
            kept.RemoveAt(kept.Count - 1);
        if (kept.Count < all.Count(i => !i.IsSeparator))
        {
            kept.Add(Separator);
            kept.Add(new(MoreOptions, more) { Icon = "More" });
        }
        return kept;
    }
}

/// <summary>What you can do to the selected mail: read marks, Important, categories, move, archive and delete.</summary>
public partial class MailViewModel
{
    /// <summary>The picked messages, or the open one when nothing in the list is picked.</summary>
    internal IReadOnlyList<MailSummary> Targets()
    {
        // A picked conversation means all of its mail.
        var picked = PickedRows.SelectMany(r => r.Thread).ToList();
        return picked.Count > 0 ? picked : Reader is { } reader ? [reader.Summary] : [];
    }

    internal IEnumerable<(MailAccount Account, List<MailSummary> Mail)> ByMailbox(IEnumerable<MailSummary> mail) =>
        mail.GroupBy(m => m.AccountId)
            .Select(g => (Account: accounts.FirstOrDefault(a => a.Id == g.Key), Mail: g.ToList()))
            .Where(g => g.Account is not null)
            .Select(g => (g.Account!, g.Mail));

    internal static string Count(int n) => n == 1 ? "1 message" : $"{n} messages";


    [RelayCommand]
    private Task ToggleRead() => Mark(MailMark.Read, Targets().Any(m => !m.Seen));

    /// <summary>Marks the selected mail Important, or takes the mark off when all of it already has it.</summary>
    [RelayCommand]
    private Task ToggleImportant() => Mark(MailMark.Important, !Targets().All(m => m.Flagged));

    public Task SetImportant(IReadOnlyList<MailSummary> mail, bool on) => Mark(MailMark.Important, on, mail);

    private async Task Mark(MailMark mark, bool on, IReadOnlyList<MailSummary>? mail = null)
    {
        var changing = (mail ?? Targets()).Where(m => mark == MailMark.Read ? m.Seen != on : m.Flagged != on).ToList();
        if (changing.Count == 0)
            return;
        var updated = new List<MailSummary>();
        foreach (var (account, group) in ByMailbox(changing))
            await Run(async () => updated.AddRange(await services.Mail.MarkAsync(account, group, mark, on)), quiet: true);
        Updated(updated);
    }

    /// <summary>Puts mail in a category or takes it out. With no mail given, the selected mail.</summary>
    public Task SetCategory(string keyword, bool on, IReadOnlyList<MailSummary>? mail = null) => SetCategory(keyword, on, mail, learn: true);

    /// <summary>
    /// The same; putting mail in a triage group takes it out of the other groups and, unless sorting by itself, learns
    /// from it. Returns the mail that changed, as it is now.
    /// </summary>
    private async Task<IReadOnlyList<MailSummary>> SetCategory(string keyword, bool on, IReadOnlyList<MailSummary>? mail, bool learn)
    {
        var changing = (mail ?? Targets()).Where(m => MailCategories.Has(m, keyword) != on).ToList();
        if (changing.Count == 0)
            return [];
        if (on && Triage.OfKeyword(keyword, MailTriage.Groups(services)) is { } triage)
            await Regroup(triage, changing, learn);
        var updated = new List<MailSummary>();
        foreach (var (account, group) in ByMailbox(changing))
            await Run(async () => updated.AddRange(await services.Mail.SetCategoryAsync(account, group, keyword, on)), quiet: true);
        Updated(updated);
        return updated;
    }

    [RelayCommand]
    private async Task Archive() => await ArchiveMail(Targets());

    /// <summary>Archives this mail, with Undo (from the note or Ctrl+Z). True when all of it went.</summary>
    internal async Task<bool> ArchiveMail(IReadOnlyList<MailSummary> mail)
    {
        var (gone, moved, problem) = await MoveEach(mail, ArchiveMailAsync);
        if (gone.Count == 0)
            return false;
        // A client's or a project's mail is still theirs once archived, so there it stays on the list.
        var stays = box is { EveryFolder: true } ? moved : [];
        FollowMoved(stays);
        var kept = stays.Select(m => Key(m.Was)).ToHashSet();
        RemovedAndReload([.. gone.Where(m => !kept.Contains(Key(m)))]);
        Said(MailMoves.Said("Archived", gone.Count), moved, problem: problem);
        return gone.Count == mail.Count;
    }

    // Moves mail one mailbox at a time. What did move is told and can be undone, also when a mailbox stopped part way or refused.
    private async Task<(IReadOnlyList<MailSummary> Gone, IReadOnlyList<MailMoved> Moved, string? Problem)> MoveEach(IReadOnlyList<MailSummary> mail,
        Func<MailAccount, IReadOnlyList<MailSummary>, Task<IReadOnlyList<MailMoved>>> move)
    {
        var gone = new List<MailSummary>();
        var moved = new List<MailMoved>();
        var problems = new List<string>();
        foreach (var (account, group) in ByMailbox(mail))
            await Run(async () =>
            {
                try
                {
                    moved.AddRange(await move(account, group));
                    gone.AddRange(group);
                }
                catch (MailPartlyMovedException e)
                {
                    moved.AddRange(e.Moved);
                    gone.AddRange(e.Gone);
                    problems.Add(e.Message);
                }
            }, quiet: true, onError: problems.Add);
        var problem = problems.Count == 0 ? null : string.Join(" ", problems.Distinct());
        if (problem is not null && gone.Count == 0)
            SetStatus(problem, true);
        return (gone, moved, problem);
    }

    [RelayCommand]
    private Task Delete() => DeleteMail(Targets());

    /// <summary>Mail in Trash waiting for the yes to go for good, as nothing brings it back after that.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AsksForGood), nameof(ForGoodQuestion))]
    public partial IReadOnlyList<MailSummary> ForGood { get; private set; } = [];

    public bool AsksForGood => ForGood.Count > 0;
    public string ForGoodQuestion => ForGood.Count == 1 ? $"Delete \"{(ForGood[0].Subject.Length > 0 ? ForGood[0].Subject : "this mail")}\" for good? It can't be got back."
        : $"Delete these {ForGood.Count} mails for good? They can't be got back.";

    [RelayCommand]
    private Task DeleteForGood()
    {
        var going = ForGood;
        ForGood = [];
        return DeleteNow(going);
    }

    [RelayCommand]
    private void KeepInTrash() => ForGood = [];

    /// <summary>
    /// Puts this mail in Trash, with Undo (from the note or Ctrl+Z). Mail that is in Trash already goes for good, so
    /// that waits for a yes first (<see cref="ForGood"/>).
    /// </summary>
    internal Task DeleteMail(IReadOnlyList<MailSummary> mail)
    {
        var trash = accounts.Select(a => (a.Id, services.Store.ListMailFolders(a.Id).FirstOrDefault(f => f.Role == FolderRole.Trash)?.Path)).ToHashSet();
        ForGood = [.. mail.Where(m => trash.Contains((m.AccountId, m.Folder)))];
        return DeleteNow([.. mail.Except(ForGood)]);
    }

    private async Task DeleteNow(IReadOnlyList<MailSummary> mail)
    {
        var (gone, moved, problem) = await MoveEach(mail, DeleteMailAsync);
        if (gone.Count == 0)
            return;
        RemovedAndReload(gone);
        Said(MailMoves.Said("Deleted", gone.Count), moved, problem: problem);
    }

    /// <summary>
    /// Moves mail to a folder. Mail can only move within its own mailbox, so mail from another mailbox stays put.
    /// With no mail given, the selected mail.
    /// </summary>
    public async Task MoveTo(FolderNodeViewModel folder, IReadOnlyList<MailSummary>? mail = null)
    {
        if (folder.Kind != FolderKind.Folder)
            return;
        // Nothing brings mail back out of Snoozed unless it was snoozed.
        if (Snooze.IsSnoozeFolder(folder.Folder))
        {
            SetStatus($"Mail in {folder.Name} comes back at a time. Use Snooze to pick when.", true);
            return;
        }
        var all = mail ?? Targets();
        var moving = all.Where(m => m.AccountId == folder.Mailbox.Id && m.Folder != folder.Path).ToList();
        if (moving.Count == 0)
        {
            if (all.Any(m => m.AccountId != folder.Mailbox.Id))
                SetStatus("Mail can only move to a folder in its own mailbox.", true);
            return;
        }
        var (gone, moved, problem) = await MoveEach(moving, (account, group) => MoveMailAsync(account, group, folder.Path));
        if (gone.Count == 0)
            return;
        // Important, a category and a search show mail wherever it is, so there it stays on the list, in its new folder.
        var stays = ShowsEveryFolder && folder.Role is not (FolderRole.Trash or FolderRole.Junk) ? moved : [];
        FollowMoved(stays);
        var kept = stays.Select(m => Key(m.Was)).ToHashSet();
        RemovedAndReload([.. gone.Where(m => !kept.Contains(Key(m)))]);
        var unlearn = LearnMoney(folder.Mailbox, gone, folder.Name);
        var stayed = all.Count(m => m.AccountId != folder.Mailbox.Id);
        Said(MailMoves.Said("Moved", gone.Count, folder.Name), moved,
            stayed > 0 ? $" {Count(stayed)} from another mailbox stayed where it was." : "", problem, unlearn);
    }

    // A list of mail from any folder: Important, a category or project, or what a search found.
    private bool ShowsEveryFolder => box is { EveryFolder: true } || box is null && Filter != MailFilter.Waiting && (Search.Trim().Length > 0 || CurrentCategory is not null || CurrentFolder is { Kind: FolderKind.Important });

    // Mail that moved but stays on the list: its rows, the open mail and what the server found point at where it is now.
    private void FollowMoved(IReadOnlyList<MailMoved> moved)
    {
        if (moved.Count == 0)
            return;
        var now = moved.GroupBy(m => Key(m.Was)).ToDictionary(g => g.Key, g => g.Last().Now);
        foreach (var row in Messages.Where(r => r.Thread.Any(m => now.ContainsKey(Key(m)))))
            row.Update(now);
        if (Reader is { } reader)
            reader.Follow(now);
        ServerFindsChanged(now);
        box?.Changed(now);
        AdjustCounts(moved.Where(m => !m.Was.Seen).SelectMany(m => new[] { (m.Was.AccountId, m.Was.Folder, -1), (m.Now.AccountId, m.Now.Folder, 1) }), []);
    }

    // Mail dragged out of a money folder teaches Ignis to leave that sender alone; into one, to sort them there.
    // Gives what takes the lesson back, for Undo; null when nothing was learned.
    private Action? LearnMoney(MailAccount account, IReadOnlyList<MailSummary> moved, string toName)
    {
        var folders = services.Store.ListMailFolders(account.Id);
        var settings = services.Settings.MoneySort;
        var learned = settings;
        foreach (var mail in moved)
            learned = MoneyMail.Learn(learned, mail, folders.FirstOrDefault(f => f.Path == mail.Folder)?.Name ?? "", toName) ?? learned;
        if (learned == settings)
            return null;
        services.Settings.MoneySort = learned;
        return () => services.Settings.MoneySort = MoneyMail.Unlearn(services.Settings.MoneySort, settings, learned);
    }

    // Says what was done, with Undo (from the note or Ctrl+Z) when the server said where the mail went.
    private void Said(string done, IReadOnlyList<MailMoved> moved, string more = "", string? problem = null, Action? alsoUndo = null)
    {
        SetStatus(problem ?? done + "." + more, problem is not null);
        if (moved.Count > 0)
            services.OfferUndo(done, () =>
            {
                alsoUndo?.Invoke();
                PutBack(moved).Forget("Putting mail back", tell: true);
            });
    }

    // Undo: the mail goes back to the folders it came from, which are then read again so it shows there.
    internal async Task PutBack(IReadOnlyList<MailMoved> moved)
    {
        var mailboxes = services.Store.ListMailAccounts();
        foreach (var (accountId, folder, mail) in MailMoves.PutBack(moved))
            if (mailboxes.FirstOrDefault(a => a.Id == accountId) is { } account)
            {
                await MoveMailAsync(account, mail, folder);
                if (!services.IsDemo)
                    await services.Mail.SyncFolderAsync(account, folder);
            }
        if (!letGo)
            Reload();
        services.MailCountsChanged?.Invoke();
    }

    /// <summary>Moves mail on the server, or for the demo's mailbox (which has none) the copy on this PC. Returns where each went, for Undo.</summary>
    internal async Task<IReadOnlyList<MailMoved>> MoveMailAsync(MailAccount account, IReadOnlyList<MailSummary> mail, string target) =>
        services.IsDemo ? DemoMailbox.Move(services.Store, account, mail, target) : await services.Mail.MoveAsync(account, mail, target);

    // The demo's mailbox has no server: its Trash is the copy kept on this PC.
    private async Task<IReadOnlyList<MailMoved>> DeleteMailAsync(MailAccount account, IReadOnlyList<MailSummary> mail) =>
        services.IsDemo && services.Store.ListMailFolders(account.Id).FirstOrDefault(f => f.Role == FolderRole.Trash) is { } trash
            ? DemoMailbox.Move(services.Store, account, mail, trash.Path)
            : await services.Mail.DeleteAsync(account, mail);

    private async Task<IReadOnlyList<MailMoved>> ArchiveMailAsync(MailAccount account, IReadOnlyList<MailSummary> mail) =>
        services.IsDemo ? DemoMailbox.Move(services.Store, account, mail, DemoMailbox.ArchivePath(services.Store, account)) : await services.Mail.ArchiveAsync(account, mail);

    /// <summary>Takes the mail off the list. In views that gather mail from many folders, the list is read again.</summary>
    internal void RemovedAndReload(IReadOnlyCollection<MailSummary> gone)
    {
        Removed(gone);
    }


    /// <summary>The keys on the message list. Returns whether the key was used.</summary>
    public bool HandleKey(string key, bool shift)
    {
        switch (key)
        {
            case "Delete" or "Back":
                Press(DeleteCommand);
                return true;
            case "E":
                Press(ArchiveCommand);
                return true;
            case "I":
                Press(ToggleImportantCommand);
                return true;
            case "U":
                Press(ToggleReadCommand);
                return true;
            case "R" when Reader is { CanWrite: true } reader && SelectedCount <= 1:
                Press(shift ? reader.ReplyAllCommand : reader.ReplyCommand);
                return true;
            case "F" when Reader is { CanWrite: true } reader && SelectedCount <= 1:
                Press(reader.ForwardCommand);
                return true;
            default:
                return false;
        }
    }

    /// <summary>The keys that work on the message list, for the F1 list.</summary>
    public static IReadOnlyList<(string Keys, string What)> ListKeys { get; } =
    [
        ("Ctrl+click, Shift+click", "Select more than one message"),
        ("Delete", "Delete the selected mail"),
        ("E", "Archive"),
        ("I", "Important on or off"),
        ("U", "Read or unread"),
        ("R, Shift+R", "Reply, reply to all"),
        ("F", "Forward"),
    ];

    /// <summary>The right-click menu for the selected mail.</summary>
    public IReadOnlyList<MailMenuItem> MessageMenu()
    {
        var mail = Targets();
        if (mail.Count == 0)
            return [];
        var items = new List<MailMenuItem>();
        if (mail.Count == 1 && Reader is { CanWrite: true, IsNotDraft: true } reader)
        {
            items.Add(new("Reply", () => Do(reader.ReplyCommand)) { Gesture = "R", Icon = "Reply", Quick = true });
            items.Add(new("Reply all", () => Do(reader.ReplyAllCommand)) { Gesture = "Shift+R", Icon = "ReplyAll", Quick = true });
            items.Add(new("Forward", () => Do(reader.ForwardCommand)) { Gesture = "F", Icon = "MailForward", Quick = true });
            items.Add(MailMenuItem.Separator);
        }
        var unread = mail.Any(m => !m.Seen);
        items.Add(new(unread ? "Mark as read" : "Mark as unread", () => Mark(MailMark.Read, unread)) { Icon = "MailOpen", Gesture = "U", Main = true });
        var important = mail.All(m => m.Flagged);
        items.Add(new(important ? "Not important" : "Mark important", () => Mark(MailMark.Important, !important)) { Icon = "Flag", Gesture = "I", Main = true });
        items.Add(new("Categories") { Icon = "Tag", Items = CategoryMenu(), Main = true });
        if (box?.TakeOutItem(mail) is { } takeOut)
            items.Add(takeOut);
        items.Add(new("File under a project") { Icon = "Projects", Items = ProjectMenu(), Main = true });
        items.Add(new("Move to") { Icon = "FolderMove", Items = MoveMenu(), Main = true });
        items.Add(new("Snooze") { Icon = "Snooze", Items = SnoozePart.SnoozeMenu() });
        items.Add(new("Archive", () => Do(ArchiveCommand)) { Icon = "Archive", Gesture = "E", Main = true });
        // One row picked (a conversation counts as one): these act on the mail open from it.
        var one = PickedRows.Count <= 1 && Reader is { } open ? open.Summary : mail.Count == 1 ? mail[0] : null;
        if (one is not null)
        {
            items.Add(MailMenuItem.Separator);
            if (OpenReaderOf(one) is { CanSummarise: true })
                items.Add(new("Summarise this conversation", () => SummaryPart.Summarise()) { Icon = "Notes" });
            items.AddRange(MoreForOne(one));
        }
        // Its big buttons are the Mail page's own.
        if (box is null)
            items.Add(new("Go through these one by one", () =>
        {
            FocusPart.Start();
            return Task.CompletedTask;
        }) { Icon = "MailOpen" });
        items.Add(MailMenuItem.Separator);
        items.Add(new("Select all", () =>
        {
            SelectAll?.Invoke();
            return Task.CompletedTask;
        }) { Gesture = "Ctrl+A" });
        items.Add(new("Delete", () => Do(DeleteCommand)) { Icon = "Trash", Gesture = "Delete", Main = true });
        return items;
    }

    /// <summary>Every category with a tick when all the selected mail is in it, and a way to make a new one.</summary>
    public IReadOnlyList<MailMenuItem> CategoryMenu()
    {
        var mail = Targets();
        var items = categories.Select(c =>
        {
            var all = mail.Count > 0 && mail.All(m => MailCategories.Has(m, c.Keyword));
            return new MailMenuItem(c.Name, () => SetCategory(c.Keyword, !all)) { Checked = all, Colour = c.Colour, IsEnabled = mail.Count > 0 };
        }).ToList();
        // Made on the Mail page, beside its list.
        if (box is not null)
            return items.Count > 0 ? items : [new("No categories yet. Make them in Mail.") { IsEnabled = false }];
        if (items.Count > 0)
            items.Add(MailMenuItem.Separator);
        items.Add(new("New category…", () =>
        {
            EditorsPart.StartNewCategory(mail);
            return Task.CompletedTask;
        }));
        return items;
    }

    /// <summary>
    /// The projects still going, under their clients, each with a tick when all the selected mail is filed under
    /// it. Picking one files the mail there (or takes it out); the mail stays where it is.
    /// </summary>
    public IReadOnlyList<MailMenuItem> ProjectMenu()
    {
        var mail = Targets();
        var items = new List<MailMenuItem>();
        foreach (var group in ProjectGroups)
        {
            if (items.Count > 0)
                items.Add(MailMenuItem.Separator);
            items.Add(new MailMenuItem(group.Client) { IsEnabled = false });
            foreach (var project in group.Projects)
            {
                var all = mail.Count > 0 && mail.All(m => MailCategories.Has(m, project.Keyword));
                items.Add(new MailMenuItem("   " + project.Name, () => SetCategory(project.Keyword, !all)) { Checked = all, IsEnabled = mail.Count > 0 });
            }
        }
        // The rest: picking one files the mail and puts the project on the list.
        if (ProjectsToAdd.Count > 0)
        {
            if (items.Count > 0)
                items.Add(MailMenuItem.Separator);
            items.Add(new MailMenuItem("More projects") { IsEnabled = mail.Count > 0, Items = [.. ProjectsToAdd.Select(p => new MailMenuItem(p.Label, async () =>
            {
                ShowProject(p.ProjectId, true);
                await SetCategory(MailProjects.Keyword(p.ProjectId), true, mail);
            }))] });
        }
        if (items.Count == 0)
            items.Add(new MailMenuItem("No projects yet. Add them on a client's page.") { IsEnabled = false });
        return items;
    }

    /// <summary>The folders the selected mail can move to: those of its own mailbox.</summary>
    public IReadOnlyList<MailMenuItem> MoveMenu()
    {
        var mail = Targets();
        var mailboxes = mail.Select(m => m.AccountId).Distinct().ToList();
        if (mailboxes.Count != 1)
            return [new("Select mail from one mailbox to move it") { IsEnabled = false }];
        var here = mail.Select(m => m.Folder).Distinct().ToList();
        return Mailboxes.SelectMany(m => m.Folders)
            .Where(f => f.Kind == FolderKind.Folder && f.Mailbox.Id == mailboxes[0] && f.Role != FolderRole.Drafts
                && !Snooze.IsSnoozeFolder(f.Folder) && !(here.Count == 1 && here[0] == f.Path))
            .Select(f => new MailMenuItem(new string(' ', f.Depth * 4) + f.Name, () => MoveTo(f, mail)) { Icon = f.Icon })
            .ToList();
    }

    /// <summary>
    /// A key press runs the command only when it can run now, as a button would. A second Delete or E while the
    /// first is still talking to the server is ignored instead of acting on the same mail twice.
    /// </summary>
    private static void Press(System.Windows.Input.ICommand command)
    {
        if (command.CanExecute(null))
            command.Execute(null);
    }

    private static Task Do(System.Windows.Input.ICommand command)
    {
        if (command is IAsyncRelayCommand run)
            return run.ExecuteAsync(null);
        command.Execute(null);
        return Task.CompletedTask;
    }
}
