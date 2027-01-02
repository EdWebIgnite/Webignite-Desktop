using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Layout;

namespace Webignite.Desktop.ViewModels;

/// <summary>
/// The person's own pages: each a grid of widgets (My tasks, a project, Today, a note, the calculator and so on)
/// placed, moved and sized as they like, and saved by name in the sidebar under My pages. With no page open it
/// lists them. Widgets are only built while their page is open, and let go when it closes.
/// </summary>
public sealed partial class MyPagesViewModel : ViewModelBase, IHasSpot, IRefreshable, IHoldsWork, ITabTitle, IDisposable
{
    private readonly AppServices services;
    private readonly DispatcherTimer typing = new() { Interval = TimeSpan.FromMilliseconds(700) };
    private MyPage? page;
    private MyPage? before;
    private ToolsViewModel? tools;
    private bool nameTyped;

    public MyPagesViewModel(AppServices services, bool home = false)
    {
        this.services = services;
        IsHome = home;
        typing.Tick += (_, _) => KeepName();
        services.MyPagesChanged += ElsewhereChanged;
        ListPages();
        // Overview's widgets are one page, always open: there is no list to pick from and no name to give it.
        if (home)
            Show(Saved[0]);
    }

    /// <summary>
    /// This is the page of widgets on Overview and not one of My pages: one page, kept on its own, with no list,
    /// name or Delete. Everything about adding, arranging and sizing widgets is the same.
    /// </summary>
    public bool IsHome { get; }
    public bool IsOwnPage => !IsHome;

    // Where the pages are kept: the person's own pages, or the single page that is Overview's.
    private IReadOnlyList<MyPage> Saved
    {
        get => IsHome ? [services.Settings.OverviewBoard ?? OverviewParts.EmptyBoard()] : services.Settings.MyPages;
        set
        {
            if (IsHome)
                services.Settings.OverviewBoard = value.Count > 0 ? value[0] : OverviewParts.EmptyBoard();
            else
                services.Settings.MyPages = value;
        }
    }

    /// <summary>One set of tools for the page's calculator, clipboard and colour widgets.</summary>
    public ToolsViewModel Tools => tools ??= new ToolsViewModel(services);

    public string? TabTitle => page?.Name;

    public string Spot => page?.Id ?? "";

    public bool ShowSpot(string spot)
    {
        if (spot.Length == 0)
            ShowList();
        else
            OpenPage(spot);
        return Spot == spot;
    }

    /// <summary>The id of the page on screen, or null for the list of pages. The sidebar marks the matching entry.</summary>
    public string? Showing => page?.Id;

    public bool HoldsWork => nameTyped || Widgets.Any(w => w.Body is NoteBody { HasTyped: true });

    // The list of pages

    public ObservableCollection<PageCard> Cards { get; } = [];

    public bool IsList => page is null;
    public bool IsPage => page is not null;
    public bool NoPages => IsList && Cards.Count == 0;

    private void ListPages()
    {
        Cards.Clear();
        foreach (var saved in Saved)
            Cards.Add(new PageCard(saved, this));
        OnPropertyChanged(nameof(NoPages));
    }

    [RelayCommand]
    public void NewPage()
    {
        KeepAll();
        var made = MyPages.NewPage(Saved);
        Saved = [.. Saved, made];
        services.ChangedMyPages(this);
        ListPages();
        Show(made);
        IsEditing = true;
        NameAsked?.Invoke();
    }

    /// <summary>A new page was just made: the view puts the typing in its name, with the made-up name picked, ready to type over.</summary>
    public event Action? NameAsked;

    public void OpenPage(string id)
    {
        KeepAll();
        if (Saved.FirstOrDefault(p => p.Id == id) is { } saved)
            Show(saved);
    }

    [RelayCommand]
    public void ShowList()
    {
        KeepAll();
        Close();
        ListPages();
    }

    // The page on screen

    public ObservableCollection<WidgetViewModel> Widgets { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TabTitle))]
    public partial string EditName { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EditText), nameof(ExtraRows))]
    public partial bool IsEditing { get; set; }

    public string EditText => IsEditing ? "Done" : "Arrange";

    /// <summary>Room below the widgets while arranging, to drag one lower down.</summary>
    public int ExtraRows => IsEditing ? 4 * MyPages.Fine : 0;

    public bool IsEmptyPage => IsPage && Widgets.Count == 0;

    private bool loading;

    private void Show(MyPage shown)
    {
        Close();
        page = MyPages.Reconcile(shown);
        loading = true;
        EditName = page.Name;
        loading = false;
        foreach (var widget in page.Widgets.Where(w => !MyPages.IsGone(w.Kind) && Shows(w.Kind)))
            Widgets.Add(Made(page, widget));
        Changed();
    }

    /// <summary>Whether a kind of widget is offered and drawn: the timer only while Time is switched on. One that isn't stays on the page, for when it is.</summary>
    public bool Shows(WidgetKind kind) => kind != WidgetKind.Timer || services.Settings.Features.Has(Webignite.Core.Layout.Feature.Time);

    private void Close()
    {
        foreach (var widget in Widgets)
            widget.Dispose();
        Widgets.Clear();
        page = null;
        IsEditing = false;
        Changed();
    }

    private void Changed()
    {
        OnPropertyChanged(nameof(IsList));
        OnPropertyChanged(nameof(IsPage));
        OnPropertyChanged(nameof(NoPages));
        OnPropertyChanged(nameof(IsEmptyPage));
        OnPropertyChanged(nameof(Showing));
        OnPropertyChanged(nameof(TabTitle));
        ForChanged();
    }

    [RelayCommand]
    private void ToggleEditing()
    {
        KeepName();
        IsEditing = !IsEditing;
    }

    partial void OnEditNameChanged(string value)
    {
        if (loading || page is null)
            return;
        nameTyped = true;
        typing.Stop();
        typing.Start();
    }

    private void KeepName()
    {
        typing.Stop();
        if (!nameTyped || page is null)
            return;
        nameTyped = false;
        Save(MyPages.Rename(page, EditName));
    }

    /// <summary>The client the page on screen is for, by id; null for none.</summary>
    public string? ForClient => page?.ClientId;

    /// <summary>The project the page on screen is for, by id; null for none.</summary>
    public string? ForProject => page?.ProjectId;

    /// <summary>"For Bosveld Builders · New website" under the page's name; empty for a page for neither.</summary>
    public string ForText => page is null ? "" : MyPages.ForText(
        page.ClientId is { } client ? services.Clients.Get(client)?.Name : null,
        page.ProjectId is { } project ? services.Projects.Get(project)?.Name : null);

    public bool HasFor => ForText.Length > 0;

    /// <summary>Says which client the page is for, or none. In the sidebar it is then listed under that client.</summary>
    public void SetClient(string? clientId)
    {
        if (page is null)
            return;
        Save(MyPages.For(page, clientId, page.ProjectId));
        ShowAgain();
    }

    /// <summary>
    /// Says which project the page is for, or none. A project that belongs to a client brings its client along
    /// when the page has none yet, so the page is listed under that client.
    /// </summary>
    public void SetProject(string? projectId)
    {
        if (page is null)
            return;
        var client = page.ClientId ?? (projectId is null ? null : services.Projects.Get(projectId)?.ClientId);
        Save(MyPages.For(page, client, projectId));
        ShowAgain();
    }

    // The page is now for another project or client: its widgets that keep to one are built again.
    private void ShowAgain()
    {
        if (page is null)
            return;
        KeepAll();
        Show(page);
    }

    private void ForChanged()
    {
        OnPropertyChanged(nameof(ForClient));
        OnPropertyChanged(nameof(ForProject));
        OnPropertyChanged(nameof(ForText));
        OnPropertyChanged(nameof(HasFor));
    }

    /// <summary>The running projects, to pick one for a project widget; the page's own project first.</summary>
    public IReadOnlyList<(string Id, string Name)> ProjectChoices() =>
        [.. Webignite.Core.Projects.ProjectRules.Listed(services.Projects.Projects(), showDone: false)
            .OrderBy(p => p.Id == page?.ProjectId ? 0 : 1).Select(p => (p.Id, p.Name))];

    /// <summary>The clients by name, to pick one for a client widget; the page's own client first.</summary>
    public IReadOnlyList<(string Id, string Name)> ClientChoices() =>
        [.. services.Clients.List().OrderBy(c => c.Id == page?.ClientId ? 0 : 1).ThenBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).Select(c => (c.Id, c.Name))];

    /// <summary>Adds a widget in the first free spot, and shows it.</summary>
    public void AddWidget(WidgetKind kind, string? target = null)
    {
        if (page is null)
            return;
        var added = MyPages.Add(page, kind, target);
        var widget = added.Widgets[^1];
        Widgets.Add(Made(added, widget));
        Save(added);
        OnPropertyChanged(nameof(IsEmptyPage));
    }

    // A widget on screen, keeping to the page's project or client where it does.
    private WidgetViewModel Made(MyPage on, Widget widget) =>
        new(widget, WidgetBody.For(widget, MyPages.FocusOf(on, widget), services, this), this,
            on.ProjectId is not null ? "this project" : on.ClientId is not null ? "this client" : null);

    /// <summary>
    /// Switches a widget between keeping to the page's project or client and showing everything, and builds it
    /// again to show the other.
    /// </summary>
    public void SetEverything(WidgetViewModel shown, bool everything)
    {
        if (page is null || Widgets.IndexOf(shown) is var at && at < 0)
            return;
        shown.Body.Keep();
        Save(MyPages.SetEverything(page, shown.Id, everything));
        if (page.Widgets.FirstOrDefault(w => w.Id == shown.Id) is not { } widget)
            return;
        Widgets[at] = Made(page, widget);
        shown.Dispose();
    }

    /// <summary>Whose mail a mailbox on this page shows.</summary>
    internal Webignite.Core.Mail.MailScope MailOf(Widget widget) => page is null ? Webignite.Core.Mail.MailScope.Inbox : MyPages.MailOf(page, widget);

    /// <summary>Another inbox, client or project picked on a mailbox: kept with the page, and built again to show it.</summary>
    internal void SetMailOf(string widgetId, Webignite.Core.Mail.MailScope scope)
    {
        if (page is null || Widgets.FirstOrDefault(w => w.Id == widgetId) is not { } shown)
            return;
        Save(MyPages.SetMailOf(page, widgetId, scope));
        if (page.Widgets.FirstOrDefault(w => w.Id == widgetId) is not { } widget)
            return;
        Widgets[Widgets.IndexOf(shown)] = Made(page, widget);
        shown.Dispose();
    }

    public void RemoveWidget(WidgetViewModel widget)
    {
        if (page is null)
            return;
        // What was typed in it last is kept first, so Undo brings that back too.
        widget.Body.Keep();
        var (pageId, gone) = (page.Id, page.Widgets.FirstOrDefault(w => w.Id == widget.Id));
        Widgets.Remove(widget);
        widget.Dispose();
        Save(MyPages.Remove(page, widget.Id));
        OnPropertyChanged(nameof(IsEmptyPage));
        services.OfferUndo($"Removed {widget.Title}", () =>
        {
            // Only this widget goes back: the others stay as they are now, moved, typed in or removed since.
            if (page?.Id != pageId || gone is null)
                return;
            KeepAll();
            Save(MyPages.PutBack(page, gone));
            Show(page);
        });
    }

    /// <summary>A note widget's words, kept with the page.</summary>
    public void SetText(string widgetId, string text)
    {
        if (page is not null)
            Save(MyPages.SetText(page, widgetId, text));
    }

    /// <summary>Keeps a note widget's writing, with its formatting.</summary>
    public void SetNote(string widgetId, string text, string html)
    {
        if (page is not null)
            Save(MyPages.SetNote(page, widgetId, text, html));
    }

    /// <summary>A widget's colours, kept with the page.</summary>
    public void SetLook(string widgetId, TileLook? look)
    {
        if (page is not null)
            Save(MyPages.SetLook(page, widgetId, look));
    }

    /// <summary>Freezes the screen to pick a colour off it with the eyedropper, and hands its code over.</summary>
    public void PickFromScreen(Action<string> picked) => services.Go.PickColour(picked);

    /// <summary>The Files widget's folder, kept with the page.</summary>
    public void SetTarget(string widgetId, string target)
    {
        if (page is not null)
            Save(MyPages.SetTarget(page, widgetId, target));
    }

    // Dragging and sizing: the page as it was when the drag started, each step worked out from it, saved on letting go.

    public void BeginArranging() => before = page;

    public void MoveTo(WidgetViewModel widget, int column, int row)
    {
        if (before is not null)
            Place(MyPages.Move(before, widget.Id, column, row));
    }

    public void ResizeTo(WidgetViewModel widget, int width, int height)
    {
        if (before is not null)
            Place(MyPages.Resize(before, widget.Id, width, height));
    }

    /// <summary>Small, Medium or Large from the widget's Size menu: sized and kept at once, with no drag under way.</summary>
    public void SetSize(WidgetViewModel widget, int width, int height)
    {
        BeginArranging();
        ResizeTo(widget, width, height);
        EndArranging();
    }

    public void EndArranging()
    {
        if (before is null || page is null)
            return;
        before = null;
        Save(page);
    }

    private void Place(MyPage arranged)
    {
        page = arranged;
        foreach (var widget in Widgets)
        {
            if (arranged.Widgets.FirstOrDefault(w => w.Id == widget.Id) is { } placed)
                widget.Place(placed);
        }
    }

    [RelayCommand]
    private void DeletePage()
    {
        if (page is null)
            return;
        KeepAll();
        var all = Saved;
        var gone = all.FirstOrDefault(p => p.Id == page.Id) ?? page;
        Saved = [.. all.Where(p => p.Id != gone.Id)];
        services.ChangedMyPages(this);
        ShowList();
        services.OfferUndo($"Deleted {gone.Name}", () =>
        {
            var index = Math.Min(all.ToList().FindIndex(p => p.Id == gone.Id), Saved.Count);
            var restored = Saved.ToList();
            restored.Insert(Math.Max(0, index), gone);
            Saved = restored;
            services.ChangedMyPages(this);
            ListPages();
            Show(gone);
        });
    }

    private void Save(MyPage changed)
    {
        page = changed;
        var all = Saved.ToList();
        var at = all.FindIndex(p => p.Id == changed.Id);
        if (at < 0)
            all.Add(changed);
        else
            all[at] = changed;
        Saved = all;
        services.ChangedMyPages(this);
        OnPropertyChanged(nameof(TabTitle));
    }

    // Another copy of this page, or the sidebar, changed the pages.
    private void ElsewhereChanged(object? by)
    {
        if (ReferenceEquals(by, this))
            return;
        if (page is null)
        {
            ListPages();
            return;
        }
        KeepAll();
        if (Saved.FirstOrDefault(p => p.Id == page.Id) is { } fresh)
            Show(fresh);
        else
            ShowList();
    }

    public void Refresh()
    {
        if (page is null)
            ListPages();
        foreach (var widget in Widgets)
            widget.Body.Refresh();
    }

    private void KeepAll()
    {
        KeepName();
        foreach (var widget in Widgets)
            widget.Body.Keep();
    }

    /// <summary>Saves the page's name and notes as typed; called before the app closes.</summary>
    public void Keep() => KeepAll();

    public void Dispose()
    {
        KeepAll();
        services.MyPagesChanged -= ElsewhereChanged;
        typing.Stop();
        foreach (var widget in Widgets)
            widget.Dispose();
        Widgets.Clear();
        tools?.Dispose();
        tools = null;
    }
}

/// <summary>A page in the list of pages.</summary>
public sealed partial class PageCard(MyPage page, MyPagesViewModel pages)
{
    public string Name => page.Name;

    public string About => page.Widgets.Count switch
    {
        0 => "Empty",
        1 => "1 widget: " + MyPages.Label(page.Widgets[0].Kind),
        _ => $"{page.Widgets.Count} widgets: " + string.Join(", ", page.Widgets.Take(4).Select(w => MyPages.Label(w.Kind))) + (page.Widgets.Count > 4 ? " and more" : ""),
    };

    [RelayCommand]
    private void Open() => pages.OpenPage(page.Id);
}

/// <summary>A widget on the page on screen: where it sits on the grid, and what it shows.</summary>
public sealed partial class WidgetViewModel : ObservableObject, IDisposable
{
    private readonly MyPagesViewModel page;
    private readonly string pageIsFor;

    /// <param name="pageIsFor">"this project" or "this client" on a page for one, so the widget can keep to it; null otherwise.</param>
    public WidgetViewModel(Widget widget, WidgetBody body, MyPagesViewModel page, string? pageIsFor = null)
    {
        this.page = page;
        Body = body;
        Id = widget.Id;
        Kind = widget.Kind;
        // A mailbox has a choice of its own for whose mail it shows.
        CanKeepTo = pageIsFor is not null && MyPages.Follows(widget.Kind) && widget.Kind != WidgetKind.Mail;
        this.pageIsFor = pageIsFor ?? "";
        Everything = widget.Everything;
        Place(widget);
        body.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(WidgetBody.Title))
                OnPropertyChanged(nameof(Title));
        };
    }

    public string Id { get; }
    public WidgetKind Kind { get; }
    public WidgetBody Body { get; }

    public string Title => Body.Title ?? MyPages.Label(Kind);

    /// <summary>On a page for a project or client, a widget that can keep to it or show everything.</summary>
    public bool CanKeepTo { get; }

    /// <summary>Shows everything rather than only the page's project or client.</summary>
    public bool Everything { get; }

    /// <summary>The switch in its heading: what it shows now.</summary>
    public string KeepToText => Everything ? "Everything" : "Just " + pageIsFor;

    public string KeepToTip => Everything
        ? $"Showing everything. Click to show just what is for {pageIsFor}."
        : $"Showing just what is for {pageIsFor}. Click to show everything.";

    [RelayCommand]
    private void ToggleKeepTo() => page.SetEverything(this, !Everything);

    [ObservableProperty] public partial int Column { get; private set; }
    [ObservableProperty] public partial int Row { get; private set; }
    [ObservableProperty] public partial int Width { get; private set; }
    [ObservableProperty] public partial int Height { get; private set; }

    /// <summary>The widget's heading, body and top line colours; null when it is plain.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasColour), nameof(Dot))]
    public partial TileLook? Look { get; private set; }

    public bool HasColour => Look is not null;

    /// <summary>One of its colours, for the dot that opens the colour pop-up while arranging.</summary>
    public string? Dot => Look?.Head ?? Look?.Body ?? Look?.Line;

    /// <summary>Gives the widget its colours (null makes it plain) and keeps them with the page.</summary>
    public void Wear(TileLook? look)
    {
        Look = TileLook.Tidied(look);
        page.SetLook(Id, Look);
    }

    public void Place(Widget widget)
    {
        Column = widget.Column;
        Row = widget.Row;
        Width = widget.Width;
        Height = widget.Height;
        Look = WidgetLooks.Of(widget);
    }

    [RelayCommand]
    private void Remove() => page.RemoveWidget(this);

    public void Dispose() => Body.Dispose();
}
