using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Web;

namespace Webignite.Desktop.ViewModels;

/// <summary>
/// The Browser: tabs down the side, a slim address bar with the web tools at its end as a browser has its
/// extensions, and a device viewer that shows the page inside a phone, tablet or computer screen. Each tab is a
/// page view of its own (<see cref="PageCaptureToolViewModel"/>) with its own browser engine, started when the
/// tab is shown and shut down when the tab or the window closes, so nothing of the browser outlives the window.
/// </summary>
public sealed partial class BrowserToolViewModel : ViewModelBase, IDisposable
{
    /// <summary>The most tabs open at once: each holds a browser page in memory.</summary>
    public const int MostTabs = 12;

    private readonly AppServices services;

    public BrowserToolViewModel(AppServices services)
    {
        this.services = services;
        DeviceGroups =
        [
            new("Phones", [.. Devices.All.Where(d => d.Kind == DeviceKind.Phone).Select(d => new DeviceTile(d, this))]),
            new("Tablets", [.. Devices.All.Where(d => d.Kind == DeviceKind.Tablet).Select(d => new DeviceTile(d, this))]),
            new("Computers", [.. Devices.All.Where(d => d.Kind == DeviceKind.Computer).Select(d => new DeviceTile(d, this))]),
        ];
        Current = Add();
        TabsHidden = services.Settings.Browser.TabsHidden;
        ShowBookmarks();
    }

    public ObservableCollection<BrowserTab> Tabs { get; } = [];

    /// <summary>The bookmarks, along the row under the address bar.</summary>
    public ObservableCollection<BookmarkItem> Bookmarks { get; } = [];

    public bool HasBookmarks => Bookmarks.Count > 0;

    /// <summary>The page on screen is in the bookmarks: the star in the address bar is filled.</summary>
    public bool IsBookmarked => services.Settings.Browser.Has(Page.PageAddress);

    public string BookmarkTip => IsBookmarked ? "Take this page out of your bookmarks (Ctrl+D)" : "Keep this page in your bookmarks (Ctrl+D)";

    /// <summary>The tabs down the side are put away, leaving the page the whole width.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TabsShown), nameof(TabsTip))]
    public partial bool TabsHidden { get; private set; }

    public bool TabsShown => !TabsHidden;

    public string TabsTip => TabsHidden ? "Show the tabs down the side" : "Hide the tabs down the side";

    // Addresses of tabs closed in this window, the last one last, for Ctrl+Shift+T.
    private readonly List<string> closed = [];

    private void ShowBookmarks()
    {
        Bookmarks.Clear();
        foreach (var bookmark in services.Settings.Browser.Bookmarks)
            Bookmarks.Add(new BookmarkItem(bookmark, this));
        OnPropertyChanged(nameof(HasBookmarks));
        OnPropertyChanged(nameof(IsBookmarked));
        OnPropertyChanged(nameof(BookmarkTip));
    }

    /// <summary>Keeps the page on screen in the bookmarks, or takes it out when it is already there.</summary>
    [RelayCommand]
    private void ToggleBookmark()
    {
        var settings = services.Settings.Browser;
        var address = Page.PageAddress;
        if (address.Length == 0)
            return;
        if (!settings.Has(address) && settings.IsFull)
        {
            Page.Say($"There is room for {BrowserSettings.MostBookmarks} bookmarks and all of it is used, so this page wasn't kept. Take one out first.", problem: true);
            return;
        }
        services.Settings.Browser = settings.Has(address) ? settings.Drop(address) : settings.Keep(Page.PageTitle, address);
        ShowBookmarks();
    }

    /// <summary>Opens a bookmark in the tab on screen, or in a new tab when <paramref name="newTab"/>.</summary>
    public void Open(Bookmark bookmark, bool newTab = false)
    {
        if (newTab && !CanAddTab)
        {
            // Not over the page on screen, which was to stay.
            Page.Say($"There is room for {MostTabs} tabs and all of it is used. Close one first.", problem: true);
            return;
        }
        if (newTab)
            Current = Add();
        Page.CaptureAddress = bookmark.Address;
        Page.BrowseCommand.Execute(null);
    }

    public void Drop(Bookmark bookmark)
    {
        var place = services.Settings.Browser.PlaceOf(bookmark.Address);
        services.Settings.Browser = services.Settings.Browser.Drop(bookmark.Address);
        ShowBookmarks();
        services.OfferUndo($"Took {bookmark.Title} out of your bookmarks", () =>
        {
            services.Settings.Browser = services.Settings.Browser.PutBack(bookmark, place);
            ShowBookmarks();
        });
    }

    public void Rename(Bookmark bookmark, string title)
    {
        services.Settings.Browser = services.Settings.Browser.Rename(bookmark.Address, title);
        ShowBookmarks();
    }

    [RelayCommand]
    private void ToggleTabs()
    {
        TabsHidden = !TabsHidden;
        services.Settings.Browser = services.Settings.Browser with { TabsHidden = TabsHidden };
    }

    /// <summary>Asks the window to put the cursor in the address box (Ctrl+L), from a shortcut pressed inside the page.</summary>
    public event Action? AddressWanted;

    // A shortcut pressed while the page had the keyboard: the same as pressed anywhere else in the window.
    private void Pressed(string keys)
    {
        switch (keys)
        {
            case "Ctrl+T": NewTab(); break;
            case "Ctrl+W": CloseCurrent(); break;
            case "Ctrl+Tab": NextTab(null); break;
            case "Ctrl+Shift+Tab": NextTab("back"); break;
            case "Ctrl+Shift+T": ReopenTab(); break;
            case "Ctrl+D": ToggleBookmark(); break;
            case "Ctrl+L": AddressWanted?.Invoke(); break;
        }
    }

    /// <summary>Ctrl+W: closes the tab on screen.</summary>
    [RelayCommand]
    private void CloseCurrent() => CloseTab(Current);

    /// <summary>Ctrl+Tab and Ctrl+Shift+Tab: the next tab, or the one before, round and round.</summary>
    [RelayCommand]
    private void NextTab(string? back)
    {
        if (Tabs.Count < 2)
            return;
        var at = Tabs.IndexOf(Current);
        Current = Tabs[(at + (back is "back" ? Tabs.Count - 1 : 1)) % Tabs.Count];
    }

    /// <summary>Ctrl+Shift+T: opens the tab closed last again.</summary>
    [RelayCommand]
    private void ReopenTab()
    {
        if (closed.Count == 0 || !CanAddTab)
            return;
        var address = closed[^1];
        closed.RemoveAt(closed.Count - 1);
        Current = Add();
        Page.CaptureAddress = address;
        Page.BrowseCommand.Execute(null);
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Page))]
    public partial BrowserTab Current { get; private set; }

    /// <summary>The page of the tab on screen: what the address bar and the tools act on.</summary>
    public PageCaptureToolViewModel Page => Current.Page;

    public bool CanAddTab => Tabs.Count < MostTabs;

    /// <summary>The device panel is open beside the page.</summary>
    [ObservableProperty] public partial bool ShowsDevices { get; set; }

    public IReadOnlyList<DeviceGroup> DeviceGroups { get; }

    /// <summary>The name of the device the page on screen is shown as; empty when it fills the window.</summary>
    public string DeviceName => Page.CaptureDevice is { Device: { } device } ? device.Name : "";

    // A tab a page asked for goes next to that page's; any other goes last.
    private BrowserTab Add(WantedWindow? wanted = null, BrowserTab? from = null)
    {
        var tab = new BrowserTab(new PageCaptureToolViewModel(services) { Browses = true, For = wanted }) { From = from };
        tab.Page.PropertyChanged += PageChanged;
        tab.Page.Shortcut += Pressed;
        tab.Page.WindowWanted += window => OpenWindow(tab, window);
        tab.Page.CloseWanted += () => CloseDone(tab);
        Tabs.Insert(from is null ? Tabs.Count : Tabs.IndexOf(from) + 1, tab);
        OnPropertyChanged(nameof(CanAddTab));
        return tab;
    }

    // A link meant for a new tab, or a sign-in window, which keeps its way back to the page that asked.
    private void OpenWindow(BrowserTab from, WantedWindow window)
    {
        if (CanAddTab && Tabs.Contains(from))
            Current = Add(window, from);
        else
            from.Page.OpenHere(window);
    }

    // A page may close only a tab a page asked for, as in any browser.
    private void CloseDone(BrowserTab tab)
    {
        if (tab.From is null || !Tabs.Contains(tab))
            return;
        if (ReferenceEquals(tab, Current) && Tabs.Contains(tab.From))
            Current = tab.From;
        var kept = closed.Count;
        CloseTab(tab);
        // It closed itself, so Ctrl+Shift+T has nothing to bring back.
        closed.RemoveRange(kept, closed.Count - kept);
    }

    private void PageChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!ReferenceEquals(sender, Page))
            return;
        if (e.PropertyName is nameof(PageCaptureToolViewModel.CaptureDevice))
            DevicesChanged();
        else if (e.PropertyName is nameof(PageCaptureToolViewModel.PageAddress))
        {
            OnPropertyChanged(nameof(IsBookmarked));
            OnPropertyChanged(nameof(BookmarkTip));
        }
    }

    partial void OnCurrentChanged(BrowserTab oldValue, BrowserTab newValue)
    {
        // There is no tab before the first one.
        if (oldValue is { } was)
            was.IsCurrent = false;
        newValue.IsCurrent = true;
        DevicesChanged();
        OnPropertyChanged(nameof(IsBookmarked));
        OnPropertyChanged(nameof(BookmarkTip));
    }

    private void DevicesChanged()
    {
        OnPropertyChanged(nameof(DeviceName));
        foreach (var tile in DeviceGroups.SelectMany(g => g.Tiles))
            tile.Refresh();
    }

    [RelayCommand]
    private void NewTab()
    {
        if (!CanAddTab)
            return;
        Current = Add();
        AddressWanted?.Invoke();
    }

    [RelayCommand]
    private void Select(BrowserTab? tab)
    {
        if (tab is not null && Tabs.Contains(tab))
            Current = tab;
    }

    /// <summary>Closes a tab and shuts its page's browser down. The last tab closing leaves a fresh empty one.</summary>
    [RelayCommand]
    private void CloseTab(BrowserTab? tab)
    {
        if (tab is null || !Tabs.Contains(tab))
            return;
        var at = Tabs.IndexOf(tab);
        if (tab.Page.PageAddress is { Length: > 0 } address)
            closed.Add(address);
        if (Tabs.Count == 1)
            Current = Add();
        else if (ReferenceEquals(tab, Current))
            Current = Tabs[at == Tabs.Count - 1 ? at - 1 : at + 1];
        Tabs.Remove(tab);
        tab.Page.PropertyChanged -= PageChanged;
        tab.Page.Shortcut -= Pressed;
        tab.Page.Dispose();
        OnPropertyChanged(nameof(CanAddTab));
    }

    /// <summary>
    /// Opens or closes the device viewer. Opening it with the page filling the window shows it as a phone straight
    /// away, since that is what the viewer is for.
    /// </summary>
    [RelayCommand]
    private void ToggleDevices()
    {
        ShowsDevices = !ShowsDevices;
        if (ShowsDevices && !Page.IsDeviceOn)
            Show(Devices.All.First(d => d.Name == "iPhone 14"));
    }

    /// <summary>Shows the page on screen as a device.</summary>
    public void Show(Device device) => Page.CaptureDevice = Page.CaptureDevices.First(c => ReferenceEquals(c.Device, device));

    /// <summary>Back to the page filling the window, and the device panel put away.</summary>
    [RelayCommand]
    private void LeaveDevices()
    {
        Page.CaptureDevice = Page.CaptureDevices[0];
        ShowsDevices = false;
    }

    [RelayCommand]
    private void Rotate() => Page.CaptureSideways = !Page.CaptureSideways;

    public void Dispose()
    {
        foreach (var tab in Tabs)
        {
            tab.Page.PropertyChanged -= PageChanged;
            tab.Page.Shortcut -= Pressed;
            tab.Page.Dispose();
        }
    }
}

/// <summary>One tab of the browser: a page, and its name down the side.</summary>
public sealed partial class BrowserTab : ObservableObject
{
    public BrowserTab(PageCaptureToolViewModel page)
    {
        Page = page;
        page.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(PageCaptureToolViewModel.PageTitle) or nameof(PageCaptureToolViewModel.CaptureAddress))
                OnPropertyChanged(nameof(Title));
        };
    }

    public PageCaptureToolViewModel Page { get; }

    /// <summary>The tab whose page asked for this one, or null when the person opened it.</summary>
    public BrowserTab? From { get; init; }

    /// <summary>The page's own name; while it loads, its address; "New tab" before anything is opened.</summary>
    public string Title => Page.PageTitle.Length > 0 ? Page.PageTitle : Page.CaptureAddress.Trim().Length > 0 ? Page.CaptureAddress.Trim() : "New tab";

    [ObservableProperty] public partial bool IsCurrent { get; set; }
}

/// <summary>A bookmark on the row under the address bar: a click opens it; its menu opens it in a new tab, renames it or takes it out.</summary>
public sealed partial class BookmarkItem(Bookmark bookmark, BrowserToolViewModel browser)
{
    public Bookmark Bookmark => bookmark;
    public string Title => bookmark.Title;
    public string Address => bookmark.Address;

    [RelayCommand]
    private void Open() => browser.Open(bookmark);

    [RelayCommand]
    private void OpenInNewTab() => browser.Open(bookmark, newTab: true);

    [RelayCommand]
    private void Remove() => browser.Drop(bookmark);

    [RelayCommand]
    private void Rename(string? title) => browser.Rename(bookmark, title ?? "");
}

/// <summary>The devices of one kind in the device panel.</summary>
public sealed record DeviceGroup(string Name, IReadOnlyList<DeviceTile> Tiles);

/// <summary>A device to show the page as: its name and screen size, lit when it is the one on.</summary>
public sealed partial class DeviceTile(Device device, BrowserToolViewModel browser) : ObservableObject
{
    public string Name => device.Name;
    public string Size => $"{device.Width} × {device.Height}";
    public bool IsPhone => device.Kind == DeviceKind.Phone;
    public bool IsTablet => device.Kind == DeviceKind.Tablet;
    public bool IsComputer => device.Kind == DeviceKind.Computer;
    public bool IsOn => ReferenceEquals(browser.Page.CaptureDevice?.Device, device);

    internal void Refresh() => OnPropertyChanged(nameof(IsOn));

    [RelayCommand]
    private void Pick() => browser.Show(device);
}
