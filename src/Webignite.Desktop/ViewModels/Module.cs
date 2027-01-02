using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Webignite.Desktop.ViewModels;

/// <summary>
/// One entry in the sidebar. The app is a shell of modules, so Mail and later tools slot in as another entry
/// without touching the rest. What is open is a <see cref="PageHost"/>: each module has its main one, and
/// pages that can be open more than once make more with <see cref="NewHost"/>.
/// </summary>
public sealed partial class Module : ObservableObject, ICounted
{
    private readonly Func<ViewModelBase> build;

    public Module(Page key, string title, Func<ViewModelBase> build, string icon, bool fullBleed = false, bool readingWidth = false)
    {
        ReadingWidth = readingWidth;
        Key = key;
        Title = title;
        Icon = icon;
        FullBleed = fullBleed;
        this.build = build;
        Main = new PageHost(this, build);
    }

    /// <summary>Which page this is. Jumps from other pages use this, so a title can change freely.</summary>
    public Page Key { get; }

    public string Title { get; }

    /// <summary>The key of its line icon in Styles/Icons.axaml, without the "Icon." in front.</summary>
    public string Icon { get; }

    public bool FullBleed { get; }

    /// <summary>
    /// A page of the Planner section (Home, My tasks and projects, Calendar, Week, Time): it shows in the Planner
    /// sidebar, not the main one, and opening it brings the Planner sidebar up.
    /// </summary>
    public bool InPlanner { get; init; }

    /// <summary>A Planner page left off the ribbon (Time, as the work isn't billed by the hour): still under More and in search.</summary>
    public bool OffRibbon { get; init; }

    /// <summary>One of the personal assistant tools (Lists): on the menus only while they're switched on in Settings.</summary>
    public bool ForPa { get; init; }

    /// <summary>The feature this page belongs to (Settings, Features): on the menus and in search only while it's switched on. Null for a page that is always there.</summary>
    public Webignite.Core.Layout.Feature? Feature { get; init; }

    /// <summary>Whether the page is switched off: a PA tool while they're off, or a feature that is switched off.</summary>
    public bool IsOff(AppSettings settings) =>
        ForPa && !settings.PaTools || Feature is { } feature && !settings.Features.Has(feature);

    /// <summary>
    /// An area's page of tiles (Business, Computer, Tools). The tab across the top opens it; it is never on the
    /// sidebar, the open menu or the dock.
    /// </summary>
    public bool IsArea { get; init; }

    /// <summary>
    /// The pages this entry stands for, as tabs across the top of them (Billing: Quotes, Invoices, Money, Recurring).
    /// It has no page of its own: opening it opens the tab used last. Null for an ordinary page.
    /// </summary>
    public IReadOnlyList<Page>? Tabs { get; init; }

    /// <summary>
    /// The entry this page is a tab of (Billing, for Invoices). Such a page isn't on the menus itself; its entry is,
    /// and is the one lit while the page is open. Null for a page with an entry of its own.
    /// </summary>
    public Page? Under { get; init; }

    /// <summary>
    /// Forms to read and fill in (Settings) keep a comfortable width on a big screen; everything else uses the
    /// whole window, as lists, boards and calendars should.
    /// </summary>
    public bool ReadingWidth { get; }

    /// <summary>The module's own open copy, the one the sidebar shows.</summary>
    public PageHost Main { get; }

    /// <summary>Another copy of the page, open alongside the first.</summary>
    public PageHost NewHost() => new(this, build);

    /// <summary>The heading this page sits under, if any. Folding the group takes the page off the list.</summary>
    public NavGroup? Group { get; internal set; }

    internal SidebarViewModel? Sidebar { get; set; }

    public bool CanMoveUp => Sidebar?.CanMove(this, -1) == true;
    public bool CanMoveDown => Sidebar?.CanMove(this, +1) == true;

    [RelayCommand(CanExecute = nameof(CanMoveUp))]
    private void MoveUp() => Sidebar?.Move(this, -1);

    [RelayCommand(CanExecute = nameof(CanMoveDown))]
    private void MoveDown() => Sidebar?.Move(this, +1);

    /// <summary>The sidebar's right-click menu: put everything back.</summary>
    public IRelayCommand? ResetSidebarCommand => Sidebar?.ResetCommand;

    /// <summary>It can be taken off the menus (everything but Settings and Planner's Home can).</summary>
    public bool CanTakeOffMenu => Sidebar?.CanTakeOff(this) == true;

    [RelayCommand(CanExecute = nameof(CanTakeOffMenu))]
    private void TakeOffMenu() => Sidebar?.TakeOff(this);

    /// <summary>Opens the menu to choose what is on it.</summary>
    public IRelayCommand? EditMenuCommand => Sidebar?.EditCommand;

    internal void Changed()
    {
        OnPropertyChanged(nameof(CanMoveUp));
        OnPropertyChanged(nameof(CanMoveDown));
        OnPropertyChanged(nameof(ResetSidebarCommand));
        OnPropertyChanged(nameof(EditMenuCommand));
        OnPropertyChanged(nameof(CanTakeOffMenu));
        TakeOffMenuCommand.NotifyCanExecuteChanged();
        MoveUpCommand.NotifyCanExecuteChanged();
        MoveDownCommand.NotifyCanExecuteChanged();
    }

    /// <summary>A count shown beside the name, e.g. unread mail. Zero hides it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBadge))]
    public partial int Badge { get; set; }

    public bool HasBadge => Badge > 0;

    // The group it's in, or Planner, counts it too.
    partial void OnBadgeChanged(int value) => Sidebar?.Count();
}

/// <summary>Something on the menus with a count beside it: a page (unread mail), or what holds pages and adds theirs up.</summary>
public interface ICounted : System.ComponentModel.INotifyPropertyChanged
{
    int Badge { get; }
    bool HasBadge { get; }
}

/// <summary>
/// A heading between groups of pages in the sidebar. Clicking it folds the group up to the heading or opens
/// it out again. A heading with no words is only a little space, e.g. above Settings, and can't fold.
/// </summary>
public sealed partial class NavGroup(string key, string title) : ObservableObject, ICounted
{
    /// <summary>What the folded state is saved under, so the title can change freely.</summary>
    public string Key { get; } = key;
    public string Title { get; } = title;
    public bool CanFold => Title.Length > 0;

    /// <summary>Its icon on the folded sidebar, where the group is one icon and its pages open beside it on hover.</summary>
    public string Icon { get; init; } = "Tiles";

    /// <summary>The group's pages, tools and links, for the folded sidebar's list beside its icon.</summary>
    public System.Collections.ObjectModel.ObservableCollection<GroupEntry> Entries { get; } = [];

    /// <summary>The heading in sentence case, as the list beside the icon shows it.</summary>
    public string Name => Title.Length == 0 ? "" : Title[..1] + Title[1..].ToLowerInvariant();

    internal SidebarViewModel? Owner { get; set; }

    /// <summary>The page with everything in it as tiles (Business, Computer, Tools); null for a group without one.</summary>
    public Module? Everything { get; set; }
    public bool HasEverything => Everything is not null;
    public string EverythingText => "Everything in " + Name;

    /// <summary>Opens that page.</summary>
    public IRelayCommand? OpenEverythingCommand { get; set; }

    /// <summary>What its pages count together, shown on its icon, on the dock, and on the heading while it is folded.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBadge), nameof(ShowsBadge))]
    public partial int Badge { get; set; }

    public bool HasBadge => Badge > 0;
    public bool ShowsBadge => HasBadge && IsFolded;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFolded), nameof(ShowsBadge))]
    public partial bool IsOpen { get; set; } = true;

    public bool IsFolded => !IsOpen;

    public void Toggle()
    {
        if (CanFold)
            Owner?.Fold(this, !IsOpen);
    }

    [RelayCommand]
    private void ToggleFold() => Toggle();

    public bool CanMoveUp => Owner?.CanMove(this, -1) == true;
    public bool CanMoveDown => Owner?.CanMove(this, +1) == true;

    [RelayCommand(CanExecute = nameof(CanMoveUp))]
    private void MoveUp() => Owner?.Move(this, -1);

    [RelayCommand(CanExecute = nameof(CanMoveDown))]
    private void MoveDown() => Owner?.Move(this, +1);

    public IRelayCommand? ResetSidebarCommand => Owner?.ResetCommand;

    /// <summary>Opens the menu to choose what is on it.</summary>
    public IRelayCommand? EditMenuCommand => Owner?.EditCommand;

    public string FoldText => IsOpen ? "Fold up" : "Open out";

    internal void Changed()
    {
        OnPropertyChanged(nameof(CanMoveUp));
        OnPropertyChanged(nameof(CanMoveDown));
        OnPropertyChanged(nameof(ResetSidebarCommand));
        OnPropertyChanged(nameof(EditMenuCommand));
        OnPropertyChanged(nameof(FoldText));
        MoveUpCommand.NotifyCanExecuteChanged();
        MoveDownCommand.NotifyCanExecuteChanged();
    }
}

/// <summary>One line in a group's list beside the folded sidebar: what it's called, its icon, and what it opens.</summary>
public sealed partial class GroupEntry(string title, string icon, object target) : ObservableObject
{
    public string Title { get; } = title;
    public string Icon { get; } = icon;
    public object Target { get; } = target;

    /// <summary>Its count, when it has one.</summary>
    public ICounted? Counts => Target as ICounted;

    /// <summary>It is what is on screen. Set as the list opens.</summary>
    [ObservableProperty] public partial bool IsCurrent { get; set; }

    public bool IsSameAs(GroupEntry other) => Title == other.Title && Icon == other.Icon && ReferenceEquals(Target, other.Target);
}
