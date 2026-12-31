using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Mail;

namespace Webignite.Desktop.ViewModels;

/// <summary>Making, renaming and removing your own folders and categories. The editor shows at the foot of the folder list.</summary>
public sealed partial class MailEditorsPart(AppServices services, MailViewModel page) : ViewModelBase
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCategoryEditor))]
    public partial CategoryEditorViewModel? CategoryEditor { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFolderEditor))]
    public partial FolderEditorViewModel? FolderEditor { get; set; }

    public bool HasCategoryEditor => CategoryEditor is not null;
    public bool HasFolderEditor => FolderEditor is not null;

    [RelayCommand]
    private void NewCategory() => StartNewCategory([]);

    /// <summary>Opens the category editor. Mail given here goes into the new category once it is saved.</summary>
    public void StartNewCategory(IReadOnlyList<MailSummary> applyTo)
    {
        FolderEditor = null;
        CategoryEditor = new CategoryEditorViewModel(page, null, MailCategories.NextColour(page.CategoryList), applyTo);
    }

    public void StartEditCategory(MailCategory category)
    {
        FolderEditor = null;
        CategoryEditor = new CategoryEditorViewModel(page, category, category.Colour, []);
    }

    internal async Task SaveCategory(CategoryEditorViewModel editor)
    {
        if (MailCategories.Check(page.CategoryList, editor.Name, editor.Editing?.Keyword) is { } problem)
        {
            editor.Problem = problem;
            return;
        }
        var saved = editor.Editing is { } old
            ? MailCategories.Change(page.CategoryList, old.Keyword, editor.Name, editor.Colour)
            : MailCategories.Add(page.CategoryList, editor.Name, editor.Colour);
        services.Settings.MailCategories = saved;
        var keyword = editor.Editing?.Keyword ?? saved[^1].Keyword;
        CategoryEditor = null;
        CategoriesChanged(keyword);
        if (editor.ApplyTo.Count > 0)
            await page.SetCategory(keyword, true, editor.ApplyTo);
    }

    internal void RemoveCategory(CategoryEditorViewModel editor)
    {
        if (editor.Editing is not { } old)
            return;
        services.Settings.MailCategories = MailCategories.Remove(page.CategoryList, old.Keyword);
        // A rule giving it stops giving it; one that did nothing else goes.
        var gave = services.Settings.MailRules.Rules.Count(r => string.Equals(r.Category, old.Keyword, StringComparison.OrdinalIgnoreCase));
        if (gave > 0)
            services.Settings.ChangeMailRules(now => now with { Rules = MailRules.CategoryRemoved(now.Rules, old.Keyword) });
        CategoryEditor = null;
        if (page.CurrentCategory?.Keyword == old.Keyword)
            page.CurrentCategory = null;
        CategoriesChanged(null);
        if (page.CurrentCategory is null && page.CurrentFolder is null)
            page.Reload();
        page.SetStatus($"Removed the category {old.Name}. The mail in it is still where it was."
            + (gave == 0 ? "" : $" {Webignite.Core.Wording.Count(gave, "mail rule")} no longer {(gave == 1 ? "gives" : "give")} it."), false);
    }

    private void CategoriesChanged(string? keepOpen)
    {
        var current = page.CurrentCategory?.Keyword ?? keepOpen;
        var showing = page.CurrentCategory is not null;
        page.LoadCategories();
        page.CurrentCategory = showing ? page.Categories.FirstOrDefault(c => c.Keyword == current) : null;
        page.MarkCurrent();
        foreach (var row in page.Messages)
            row.RefreshDots();
        page.Reader?.RefreshCategories();
        OnPropertyChanged(nameof(page.ListTitle));
    }

    public void StartNewFolder(MailAccount mailbox, FolderNodeViewModel? parent)
    {
        CategoryEditor = null;
        FolderEditor = new FolderEditorViewModel(page, FolderEditorMode.New, mailbox, parent);
    }

    public void StartRenameFolder(FolderNodeViewModel folder)
    {
        CategoryEditor = null;
        FolderEditor = new FolderEditorViewModel(page, FolderEditorMode.Rename, folder.Mailbox, folder);
    }

    public void StartRemoveFolder(FolderNodeViewModel folder)
    {
        CategoryEditor = null;
        FolderEditor = new FolderEditorViewModel(page, FolderEditorMode.Remove, folder.Mailbox, folder);
    }

    internal async Task SaveFolder(FolderEditorViewModel editor)
    {
        var folders = services.Store.ListMailFolders(editor.Mailbox.Id);
        var account = editor.Mailbox;
        switch (editor.Mode)
        {
            case FolderEditorMode.New:
            {
                var parentPath = editor.Folder?.Path ?? folders.FirstOrDefault(f => f.Role == FolderRole.Inbox)?.Path ?? "INBOX";
                if ((FolderNames.Check(editor.Name, FolderNames.Children(folders, parentPath))
                    ?? FolderNames.CheckOwn(editor.Name, parentPath, FolderNames.SeparatorOf(folders))) is { } problem)
                {
                    editor.Problem = problem;
                    return;
                }
                MailFolder? made = null;
                var ok = await page.Run(async () => made = await services.Mail.CreateFolderAsync(account, editor.Folder?.Path, editor.Name),
                    quiet: true, onError: e => editor.Problem = e);
                if (!ok || made is null)
                    return;
                FolderEditor = null;
                page.Reload();
                page.SetStatus($"Made the folder {made.Name}.", false);
                break;
            }
            case FolderEditorMode.Rename when editor.Folder is { } folder:
            {
                var parent = FolderNames.Parent(folder.Path, folder.Folder.Separator);
                var siblings = FolderNames.Children(folders, parent);
                if ((FolderNames.Check(editor.Name, siblings, folder.Name)
                    ?? (editor.Name.Trim() == folder.Name ? null : FolderNames.CheckOwn(editor.Name, parent, folder.Folder.Separator))) is { } problem)
                {
                    editor.Problem = problem;
                    return;
                }
                if (editor.Name.Trim() == folder.Name)
                {
                    FolderEditor = null;
                    return;
                }
                if (!await page.Run(() => services.Mail.RenameFolderAsync(account, folder.Path, editor.Name), quiet: true, onError: e => editor.Problem = e))
                    return;
                // Rules moving mail into it follow it, as does snoozed mail that goes back to it, and the money folders.
                var renamed = FolderNames.Renamed(folder.Path, editor.Name, folder.Folder.Separator);
                Webignite.Mail.FolderFollowers.Follow(services.Store, account.Id, folder.Path, renamed, folder.Folder.Separator);
                FolderEditor = null;
                // The folder that is open stays open under its new name, also when it is one inside the folder renamed.
                page.Reload(page.CurrentFolder is { Kind: FolderKind.Folder } open && open.Mailbox.Id == account.Id && FolderNames.IsAtOrInside(open.Path, folder.Path, folder.Folder.Separator)
                    ? account.Id + "|" + renamed + open.Path[folder.Path.Length..] : null);
                page.SetStatus($"Renamed {folder.Name} to {editor.Name.Trim()}.", false);
                break;
            }
            case FolderEditorMode.Remove when editor.Folder is { } folder:
            {
                if (MailRules.MovingInto(services.Settings.MailRules.Rules, account.Id, folder.Path, folder.Folder.Separator).Count is > 0 and var moving)
                {
                    editor.Problem = $"{moving} mail rule{(moving == 1 ? " moves" : "s move")} mail into {folder.Name}. Change or remove {(moving == 1 ? "it" : "them")} under Mail rules first.";
                    return;
                }
                if (!await page.Run(() => services.Mail.DeleteFolderAsync(account, folder.Path), quiet: true, onError: e => editor.Problem = e))
                    return;
                FolderEditor = null;
                if (page.CurrentFolder?.Key == folder.Key)
                    page.CurrentFolder = null;
                page.Reload();
                page.SetStatus($"Removed the folder {folder.Name}.", false);
                break;
            }
        }
    }

    internal void CloseEditors()
    {
        CategoryEditor = null;
        FolderEditor = null;
    }
}

public partial class CategoryEditorViewModel : ViewModelBase
{
    private readonly MailViewModel owner;

    public CategoryEditorViewModel(MailViewModel owner, MailCategory? editing, string colour, IReadOnlyList<MailSummary> applyTo)
    {
        this.owner = owner;
        Editing = editing;
        ApplyTo = applyTo;
        Name = editing?.Name ?? "";
        Colours = MailCategories.Colours.Select(c => new ColourChoiceViewModel(c, this)).ToList();
        Colour = colour;
    }

    public MailCategory? Editing { get; }
    public IReadOnlyList<MailSummary> ApplyTo { get; }
    public IReadOnlyList<ColourChoiceViewModel> Colours { get; }
    public bool IsEditing => Editing is not null;

    public string Heading => Editing is null
        ? ApplyTo.Count switch
        {
            0 => "New category",
            1 => "New category for this mail",
            var n => $"New category for {n} messages",
        }
        : "Edit category";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProblem))]
    public partial string Problem { get; set; } = "";

    [ObservableProperty] public partial string Name { get; set; }
    [ObservableProperty] public partial string Colour { get; set; } = "";

    public bool HasProblem => Problem.Length > 0;

    partial void OnNameChanged(string value) => Problem = "";

    partial void OnColourChanged(string value)
    {
        foreach (var choice in Colours)
            choice.IsChosen = choice.Colour == value;
    }

    /// <summary>A colour of your own, from the colour picker under the ones offered.</summary>
    [RelayCommand]
    private void PickOwn(string colour) => Colour = MailCategories.Usable(colour) ?? Colour;

    [RelayCommand]
    private Task Save() => owner.EditorsPart.SaveCategory(this);

    [RelayCommand]
    private void Cancel() => owner.EditorsPart.CloseEditors();

    /// <summary>The yes to removing the category, from the flyout on Remove (Controls/ConfirmFlyout).</summary>
    [RelayCommand]
    private void Remove() => owner.EditorsPart.RemoveCategory(this);
}

public partial class ColourChoiceViewModel(string colour, CategoryEditorViewModel editor) : ViewModelBase
{
    public string Colour => colour;
    public string Tip => char.ToUpperInvariant(colour[0]) + colour[1..];

    [ObservableProperty] public partial bool IsChosen { get; set; }

    [RelayCommand]
    private void Pick() => editor.Colour = colour;
}

public enum FolderEditorMode
{
    New,
    Rename,
    Remove,
}

public partial class FolderEditorViewModel(MailViewModel owner, FolderEditorMode mode, MailAccount mailbox, FolderNodeViewModel? folder) : ViewModelBase
{
    public FolderEditorMode Mode => mode;
    public MailAccount Mailbox => mailbox;

    /// <summary>The folder being renamed or removed, or the one a new folder goes inside (none means Inbox).</summary>
    public FolderNodeViewModel? Folder => folder;

    public bool AsksName => mode != FolderEditorMode.Remove;

    public string Heading => mode switch
    {
        FolderEditorMode.New => $"New folder in {folder?.Name ?? "Inbox"}",
        FolderEditorMode.Rename => $"Rename {folder?.Name}",
        _ => $"Remove {folder?.Name}?",
    };

    public string Note => mode switch
    {
        FolderEditorMode.New => $"Made on the mail server for {mailbox.Address}, so it shows on your phone too.",
        FolderEditorMode.Rename => "Renamed on the mail server too. The mail in it stays.",
        _ => "This takes it off the mail server. Only an empty folder can be removed.",
    };

    public string SaveLabel => mode switch
    {
        FolderEditorMode.New => "Make folder",
        FolderEditorMode.Rename => "Rename",
        _ => "Remove it",
    };

    [ObservableProperty] public partial string Name { get; set; } = mode == FolderEditorMode.Rename ? folder?.Name ?? "" : "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProblem))]
    public partial string Problem { get; set; } = "";

    public bool HasProblem => Problem.Length > 0;

    partial void OnNameChanged(string value) => Problem = "";

    [RelayCommand]
    private Task Save() => owner.EditorsPart.SaveFolder(this);

    [RelayCommand]
    private void Cancel() => owner.EditorsPart.CloseEditors();
}
