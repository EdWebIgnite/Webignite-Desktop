using CommunityToolkit.Mvvm.ComponentModel;

namespace Webignite.Desktop.ViewModels;

/// <summary>
/// One open copy of a page. A page can be open more than once (two Mail tabs, two clients side by side), so
/// the sidebar entry (<see cref="Module"/>) and what is open are kept apart: each module has its main copy,
/// and more can be opened. A copy is built the first time it is shown and can be let go again when nobody
/// has looked at it for a while (<see cref="Release"/>), unless it holds open work.
/// </summary>
public sealed partial class PageHost(Module module, Func<ViewModelBase> build) : ObservableObject
{
    private ViewModelBase? page;

    private static int made;

    /// <summary>Tells this copy from the page's others while the app is open.</summary>
    public int Id { get; } = Interlocked.Increment(ref made);

    public Module Module { get; } = module;
    public Page Key => Module.Key;
    /// <summary>What the tab says: what is open in the page (a client, an invoice), or the page's name.</summary>
    public string Title => page is ITabTitle { TabTitle: { Length: > 0 } title } ? title : Module.Title;
    public bool FullBleed => Module.FullBleed;

    /// <summary>Whether this is the module's own copy, which is never closed, only let go.</summary>
    public bool IsMain => ReferenceEquals(Module.Main, this);

    /// <summary>The page, built now if it hasn't been yet.</summary>
    public ViewModelBase Page
    {
        get
        {
            if (page is null)
            {
                page = build();
                page.PropertyChanged += PageChanged;
            }
            return page;
        }
    }

    // The page belongs to this copy alone, so listening to it holds nothing that would outlive both.
    private void PageChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ITabTitle.TabTitle))
            OnPropertyChanged(nameof(Title));
        else if (e.PropertyName == nameof(IGoesBack.CanGoBack))
            OnPropertyChanged(nameof(CanGoBack));
    }

    /// <summary>Whether the page has a screen open to go back from (<see cref="IGoesBack"/>). A page not built has none.</summary>
    public bool CanGoBack => page is IGoesBack { CanGoBack: true };

    /// <summary>Goes back one step within the page. Returns false when there was nowhere to go back to.</summary>
    public bool GoBack()
    {
        if (page is not IGoesBack { CanGoBack: true } back)
            return false;
        back.GoBack();
        return true;
    }

    /// <summary>Whether the page has been built and not let go since.</summary>
    public bool IsBuilt => page is not null;

    /// <summary>When the page was last on screen, for letting go of pages nobody is looking at.</summary>
    public DateTimeOffset LastSeen { get; internal set; } = DateTimeOffset.Now;

    /// <summary>Whether something is open or typed here, so it isn't let go just because another page came on screen.</summary>
    public bool HoldsWork => page is IHoldsWork { HoldsWork: true };

    /// <summary>Whether this copy may be closed: what can be saved is saved first (<see cref="IHoldsWork.ReadyToClose"/>).</summary>
    public bool ReadyToClose() => page is not IHoldsWork work || work.ReadyToClose();

    /// <summary>
    /// Lets the page go so its memory can be freed, unless it holds open work. Returns true when it went. With
    /// <paramref name="closing"/> the person is closing it and <see cref="ReadyToClose"/> said yes, so what is open goes too.
    /// </summary>
    public bool Release(bool closing = false)
    {
        if (page is null || !closing && HoldsWork)
            return false;
        var old = page;
        old.PropertyChanged -= PageChanged;
        page = null;
        (old as IDisposable)?.Dispose();
        OnPropertyChanged(nameof(IsBuilt));
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(CanGoBack));
        return true;
    }

    /// <summary>Most pages scroll inside a centred column; Mail fills the window with its own panes.</summary>
    public bool Scrolls => !FullBleed;

    /// <summary>
    /// How wide the page may grow: a reading width for forms, otherwise a wide column. On a big screen a page
    /// stretched edge to edge leaves its buttons far from the boxes they go with, so it stays centred instead.
    /// </summary>
    public double MaxContentWidth => Module.ReadingWidth ? ReadingWidth : WideWidth;

    public const double ReadingWidth = 1040;
    public const double WideWidth = 1440;

    // Each page is handed to only one of the two hosts, so its view is never built twice.
    public ViewModelBase? ScrollingPage => FullBleed ? null : Page;
    public ViewModelBase? FullPage => FullBleed ? Page : null;
}
