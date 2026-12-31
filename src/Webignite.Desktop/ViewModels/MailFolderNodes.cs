using System.Collections.ObjectModel;
using Avalonia.Controls.Selection;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Mail;
using Webignite.Mail;

namespace Webignite.Desktop.ViewModels;

/// <summary>A heading in the folder list: one mailbox and its folders, or the top group with All inboxes and Important.</summary>
public partial class MailboxNodeViewModel : ViewModelBase
{
    private readonly MailViewModel owner;

    private MailboxNodeViewModel(string title, string address, MailAccount? account, MailViewModel owner)
    {
        Title = title;
        Address = address;
        Account = account;
        this.owner = owner;
    }

    public MailboxNodeViewModel(MailAccount account, IReadOnlyList<MailFolder> folders, MailViewModel owner, bool showSnoozed = false)
        : this(account.DisplayName, account.Address, account, owner)
    {
        Folders = (folders.Count == 0
                ? [new MailFolder { AccountId = account.Id, Path = "INBOX", Name = "Inbox", Role = FolderRole.Inbox }]
                : folders)
            // The Snoozed folder stays out of sight, unless another PC put mail in it.
            .Where(f => showSnoozed || !Snooze.IsSnoozeFolder(f))
            .Select(f => new FolderNodeViewModel(f, account, owner))
            .ToList();
        // The name stands for the Inbox: it opens it, carries its unread count and lights up while it's open.
        Inbox = Folders.FirstOrDefault(f => f.Role == FolderRole.Inbox);
        if (Inbox is not null)
            Inbox.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(FolderNodeViewModel.Unread))
                    OnPropertyChanged(nameof(InboxUnreadText));
                else if (e.PropertyName == nameof(FolderNodeViewModel.IsCurrent))
                    OnPropertyChanged(nameof(IsInboxCurrent));
            };
        // The person's own folders sit under Folders, which carries their unread count while folded. A folder with
        // folders inside it folds them away under its own arrow and carries their unread count while folded.
        var own = OwnFolders;
        foreach (var folder in own)
        {
            folder.Inside = [.. own.Where(f => f != folder && FolderNames.IsAtOrInside(f.Path, folder.Path, folder.Folder.Separator))];
            folder.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName != nameof(FolderNodeViewModel.Unread))
                    return;
                OnPropertyChanged(nameof(OwnUnreadText));
                foreach (var parent in own.Where(p => p.Inside.Contains(folder)))
                    parent.InsideChanged();
            };
        }
    }

    /// <summary>Opens the folders kept opened (by <see cref="MailboxFolding.FolderKey"/>); the rest start folded.</summary>
    public void OpenFolders(IReadOnlyList<string> opened)
    {
        foreach (var folder in OwnFolders.Where(f => f.HasInside))
            folder.IsFolderFolded = !opened.Contains(MailboxFolding.FolderKey(folder.Mailbox.Id, folder.Path), StringComparer.Ordinal);
        ShowFolders();
    }

    /// <summary>
    /// From Claude and ChatGPT on top while anything waits there (or while it is open), then All inboxes (when there is
    /// more than one mailbox) and Important.
    /// </summary>
    public static MailboxNodeViewModel Smart(MailViewModel owner, int? allInboxesUnread, int fromAssistants = 0, bool assistantsOpen = false)
    {
        var node = new MailboxNodeViewModel("", "", null, owner);
        var folders = new List<FolderNodeViewModel>();
        if (fromAssistants > 0 || assistantsOpen)
            folders.Add(FolderNodeViewModel.SmartView(FolderKind.FromAssistants, owner, fromAssistants));
        if (allInboxesUnread is { } unread)
            folders.Add(FolderNodeViewModel.SmartView(FolderKind.AllInboxes, owner, unread));
        folders.Add(FolderNodeViewModel.SmartView(FolderKind.Important, owner, 0));
        node.Folders = folders;
        return node;
    }

    public string Title { get; }
    public string Address { get; }
    public MailAccount? Account { get; }
    public bool HasTitle => Account is not null;
    public IReadOnlyList<FolderNodeViewModel> Folders { get; private set; } = [];

    /// <summary>The mailbox's own folders: Inbox, Drafts, Sent, Archive, Junk and Trash (and All inboxes and Important on top).</summary>
    public IReadOnlyList<FolderNodeViewModel> MainFolders => [.. Folders.Where(f => !IsOwn(f))];

    /// <summary>The folders the person made, under the Folders row.</summary>
    public IReadOnlyList<FolderNodeViewModel> OwnFolders => [.. Folders.Where(IsOwn)];

    private static bool IsOwn(FolderNodeViewModel folder) => folder.Kind == FolderKind.Folder && folder.Role == FolderRole.Other;

    /// <summary>This mailbox's Inbox, which a click on its name opens.</summary>
    public FolderNodeViewModel? Inbox { get; }

    public string InboxUnreadText => Inbox?.UnreadText ?? "";

    public bool IsInboxCurrent => Inbox?.IsCurrent == true;

    /// <summary>
    /// Folded (as every mailbox starts): only the name shows, and a folder open now other than the Inbox. Its arrow
    /// drops the folders down; the opened ones are kept in the setting <c>mail-opened</c>.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOpen), nameof(ShowsNewFolder), nameof(ShowsOwnRow))]
    public partial bool IsFolded { get; set; }

    public bool IsOpen => !IsFolded;

    /// <summary>
    /// The person's own folders folded away under the Folders row (as they start), the mailbox's own still showing.
    /// The opened ones are kept in the setting <c>mail-folders-opened</c>.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOwnOpen), nameof(ShowsNewFolder), nameof(OwnUnreadText))]
    public partial bool IsOwnFolded { get; set; }

    public bool IsOwnOpen => !IsOwnFolded;

    /// <summary>The Folders row shows on an open mailbox that has folders the person made.</summary>
    public bool ShowsOwnRow => HasTitle && !IsFolded && OwnFolders.Count > 0;

    /// <summary>The unread mail in the person's own folders, on the Folders row while they're folded away.</summary>
    public string OwnUnreadText => IsOwnFolded && OwnFolders.Sum(f => f.Unread) is > 0 and var unread ? unread.ToString(System.Globalization.CultureInfo.CurrentCulture) : "";

    /// <summary>A line above or below while another mailbox is dragged over this one, where it will go.</summary>
    [ObservableProperty] public partial bool DropAbove { get; set; }

    [ObservableProperty] public partial bool DropBelow { get; set; }

    /// <summary>New folder shows on an open mailbox with the folders made showing, or none made yet.</summary>
    public bool ShowsNewFolder => HasTitle && !IsFolded && (!IsOwnFolded || OwnFolders.Count == 0);

    partial void OnIsFoldedChanged(bool value) => ShowFolders();

    partial void OnIsOwnFoldedChanged(bool value) => ShowFolders();

    /// <summary>Hides or shows the folders for the fold, keeping the folder open now in sight.</summary>
    public void ShowFolders()
    {
        var folded = Folders.Where(f => f.HasInside && f.IsFolderFolded).Select(f => f.Path).ToList();
        foreach (var folder in Folders)
            folder.IsHidden = !MailboxFolding.Shows(IsFolded, IsOwnFolded && IsOwn(folder), folder.Role, folder.IsCurrent,
                IsOwn(folder) && MailboxFolding.UnderFolded(folder.Path, folded, folder.Folder.Separator));
    }

    [RelayCommand]
    private void ToggleFold()
    {
        if (Account is not null)
            owner.FoldMailbox(this);
    }

    [RelayCommand]
    private void ToggleOwnFold()
    {
        if (Account is not null)
            owner.FoldOwnFolders(this);
    }

    /// <summary>A click on the mailbox's name: its Inbox. A second click (a double-click) leaves it as it is.</summary>
    [RelayCommand]
    private void OpenInbox()
    {
        if (Inbox is not null && !IsInboxCurrent)
            owner.Open(Inbox);
    }

    [RelayCommand]
    private void Edit()
    {
        if (Account is not null)
            owner.EditMailbox(Account);
    }

    /// <summary>Starts a new folder inside this mailbox's Inbox.</summary>
    [RelayCommand]
    private void NewFolder()
    {
        if (Account is not null)
            owner.EditorsPart.StartNewFolder(Account, null);
    }
}

public enum FolderKind
{
    Folder,
    AllInboxes,
    Important,

    /// <summary>What Claude and ChatGPT prepared to be sent: mail proposals and the drafts they saved.</summary>
    FromAssistants,
}

public partial class FolderNodeViewModel : ViewModelBase
{
    private readonly MailViewModel owner;

    public FolderNodeViewModel(MailFolder folder, MailAccount mailbox, MailViewModel owner)
    {
        this.owner = owner;
        Mailbox = mailbox;
        Folder = folder;
        Path = folder.Path;
        Name = folder.Name;
        Role = folder.Role;
        Depth = Role == FolderRole.Other ? Math.Max(0, FolderNames.Levels(folder.Path, folder.Separator).Length - 1 - (FolderNames.IsAtOrInside(folder.Path.ToUpperInvariant(), "INBOX", folder.Separator) ? 1 : 0)) : 0;
        Unread = folder.Unread;
    }

    private FolderNodeViewModel(FolderKind kind, MailViewModel owner, int unread)
    {
        this.owner = owner;
        Mailbox = null!;
        Folder = null!;
        Kind = kind;
        Path = "";
        Name = kind switch
        {
            FolderKind.AllInboxes => "All inboxes",
            FolderKind.FromAssistants => Webignite.Core.Assistants.AssistantMailbox.Name,
            _ => "Important",
        };
        Role = kind == FolderKind.AllInboxes ? FolderRole.Inbox : FolderRole.Other;
        Unread = unread;
    }

    public static FolderNodeViewModel SmartView(FolderKind kind, MailViewModel owner, int unread) => new(kind, owner, unread);

    public FolderKind Kind { get; }
    public MailAccount Mailbox { get; }
    public MailFolder Folder { get; }
    public string Path { get; }
    public string Name { get; }
    public FolderRole Role { get; }
    public bool IsImportant => Kind == FolderKind.Important;
    public bool IsRealFolder => Kind == FolderKind.Folder;
    public int Depth { get; }
    /// <summary>
    /// A folder the person made sits a step in, under the Folders row, the step taken by the column its arrow is in;
    /// a folder inside one, a step more.
    /// </summary>
    public Avalonia.Thickness Indent => new(8 + Depth * 12, 3, 8, 3);

    /// <summary>The person's own folders have a column for the arrow of a folder with folders inside it.</summary>
    public bool HasFoldColumn => Kind == FolderKind.Folder && Role == FolderRole.Other;

    /// <summary>The person's folders inside this one, at every level.</summary>
    public IReadOnlyList<FolderNodeViewModel> Inside
    {
        get;
        internal set
        {
            field = value;
            OnPropertyChanged(nameof(HasInside));
            OnPropertyChanged(nameof(IsFolderOpen));
            OnPropertyChanged(nameof(ShowsFolded));
        }
    } = [];

    public bool HasInside => Inside.Count > 0;

    /// <summary>The folders inside folded away (as they start), this one showing their unread mail with its own.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFolderOpen), nameof(ShowsFolded), nameof(UnreadText))]
    public partial bool IsFolderFolded { get; set; }

    public bool IsFolderOpen => HasInside && !IsFolderFolded;

    public bool ShowsFolded => HasInside && IsFolderFolded;

    /// <summary>The unread mail in a folder inside this one changed.</summary>
    internal void InsideChanged()
    {
        if (ShowsFolded)
            OnPropertyChanged(nameof(UnreadText));
    }

    [RelayCommand]
    private void ToggleFolderFold()
    {
        if (HasInside)
            owner.FoldFolder(this);
    }

    public string Key => Kind switch
    {
        FolderKind.AllInboxes => "*",
        FolderKind.Important => "!important",
        FolderKind.FromAssistants => "!assistants",
        _ => Mailbox.Id + "|" + Path,
    };

    /// <summary>The icon name from Styles/Icons.axaml for this folder's job.</summary>
    public string Icon => Kind switch
    {
        FolderKind.AllInboxes => "Inbox",
        FolderKind.Important => "Flag",
        FolderKind.FromAssistants => "Chat",
        _ => Role switch
        {
            FolderRole.Inbox => "Inbox",
            FolderRole.Drafts => "Draft",
            FolderRole.Sent => "Send",
            FolderRole.Archive => "Archive",
            FolderRole.Junk => "Junk",
            FolderRole.Trash => "Trash",
            _ => "Folder",
        },
    };

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private Task MarkAllRead() => owner.MarkFolderRead(this);

    /// <summary>Only folders you made can be renamed or removed.</summary>
    public bool CanChange => Kind == FolderKind.Folder && FolderNames.CanChange(Folder);

    /// <summary>
    /// Unread counts only show where they help: inboxes and your own folders, not Sent or Trash. A folded folder adds
    /// the unread mail of the folders inside it.
    /// </summary>
    public string UnreadText => (ShowsFolded ? Unread + Inside.Sum(f => f.Unread) : Unread) is > 0 and var unread
        && Role is not (FolderRole.Sent or FolderRole.Trash or FolderRole.Drafts or FolderRole.Junk)
        ? unread.ToString(System.Globalization.CultureInfo.CurrentCulture)
        : "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UnreadText))]
    public partial int Unread { get; set; }

    /// <summary>Out of sight while its mailbox is folded up.</summary>
    [ObservableProperty] public partial bool IsHidden { get; set; }

    [ObservableProperty] public partial bool IsCurrent { get; set; }

    /// <summary>Lit up while mail is dragged over it.</summary>
    [ObservableProperty] public partial bool IsDropTarget { get; set; }

    [RelayCommand]
    private void Open() => owner.Open(this);

    /// <summary>Focus on this group: its mail one at a time.</summary>
    [RelayCommand]
    private void GoThrough() => owner.FocusPart.Start(this);

    [RelayCommand]
    private void NewFolder()
    {
        if (Kind == FolderKind.Folder)
            owner.EditorsPart.StartNewFolder(Mailbox, this);
    }

    [RelayCommand]
    private void Rename()
    {
        if (CanChange)
            owner.EditorsPart.StartRenameFolder(this);
    }

    [RelayCommand]
    private void Remove()
    {
        if (CanChange)
            owner.EditorsPart.StartRemoveFolder(this);
    }
}

/// <summary>One of your categories in the folder list: its dot, its name, and the mail in it when clicked.</summary>
public partial class CategoryNodeViewModel(MailCategory category, MailViewModel owner) : ViewModelBase
{
    public MailCategory Category => category;
    public string Keyword => category.Keyword;
    public string Name => category.Name;
    public string Colour => category.Colour;
    public string Key => "#" + category.Keyword;

    [ObservableProperty] public partial bool IsCurrent { get; set; }
    [ObservableProperty] public partial bool IsDropTarget { get; set; }

    [RelayCommand]
    private void Open() => owner.Open(this);

    /// <summary>Focus on this group: its mail one at a time.</summary>
    [RelayCommand]
    private void GoThrough() => owner.FocusPart.Start(this);

    [RelayCommand]
    private void Edit() => owner.EditorsPart.StartEditCategory(category);

    /// <summary>Set when this stands for a project mail is filed under, rather than a category of your own.</summary>
    public string? ProjectId { get; init; }

    [RelayCommand]
    private void OpenInPlanner()
    {
        if (ProjectId is { } id)
            owner.OpenProject(id);
    }

    [RelayCommand]
    private void TakeOffList()
    {
        if (ProjectId is { } id)
            owner.ShowProject(id, false);
    }
}

/// <summary>A project that can be put on Mail's list.</summary>
public sealed partial class MailProjectChoice(string label, string projectId, MailViewModel owner)
{
    public string Label => label;
    public string ProjectId => projectId;

    [RelayCommand]
    private void Add() => owner.ShowProject(projectId, true);
}

/// <summary>A client in the Mail sidebar's Projects list, with their projects to file mail under.</summary>
public sealed record MailProjectGroupNode(string Client, IReadOnlyList<CategoryNodeViewModel> Projects);
