using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Controls.Notifications;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Avalonia;
using Webignite.Data;
using Webignite.Desktop.Controls;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Views;

public partial class MainWindow : Window
{
    private readonly WindowNotificationManager notes;

    public MainWindow()
    {
        InitializeComponent();
        DragInRibbon();
        // Made before the window's template is applied, so it can put itself in the window's top layer.
        notes = new WindowNotificationManager(this) { Position = NotificationPosition.BottomRight, MaxItems = 3 };
        // The mouse's back and forward buttons, wherever they are pressed: as the back arrow goes.
        AddHandler(PointerPressedEvent, MouseBack, Avalonia.Interactivity.RoutingStrategies.Tunnel);
    }

    private void MouseBack(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is not MainViewModel main)
            return;
        PickSide(main, e.Source);
        // The page beside has no trail of its own: back there closes what is open on it.
        e.Handled = e.GetCurrentPoint(this).Properties.PointerUpdateKind switch
        {
            PointerUpdateKind.XButton1Pressed => main.InBeside ? main.GoBack() : main.StepBack(),
            PointerUpdateKind.XButton2Pressed => !main.InBeside && main.StepForward(),
            _ => e.Handled,
        };
    }

    private MainViewModel? wired; // the view model whose events this window listens to

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is not MainViewModel main || ReferenceEquals(main, wired))
            return;
        // Only the first time: the app has one window and one main view model, so listening again would only
        // add a second copy of each handler.
        if (wired is not null)
            return;
        wired = main;
        WirePopOuts(main);
        WireSplit(main);
        WireTasksButton(main);
        // What's new after an update: made when it shows and let go when it closes.
        void WhatsNew() => WhatsNewHost.Content = main.WhatsNewPart.Showing ? new WhatsNewView { DataContext = main.WhatsNewPart } : null;
        main.WhatsNewPart.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainWhatsNewPart.Showing))
                WhatsNew();
        };
        WhatsNew();
        main.WindowIsActive = () => IsActive && WindowState != WindowState.Minimized;
        main.PageInFront = () => popOuts.FirstOrDefault(p => p.Value.IsActive && p.Value.WindowState != WindowState.Minimized).Key?.Key;
        // Enter, Esc and the arrows do the same in the results as in the box above them.
        SearchHits.AddHandler(KeyDownEvent, SearchKeys, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        main.FlashTaskbar = Flash;
        main.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(MainViewModel.ShowingShortcuts))
                ShowShortcutList(main);
        };
        main.Search.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(QuickSearchViewModel.IsOpen) && main.Search.IsOpen)
                Dispatcher.UIThread.Post(() => SearchBox.Focus(), DispatcherPriority.Input);
        };
        if (App.Services is { } services)
        {
            services.ShowNote = ShowNote;
            services.IsInFront = () => IsActive && WindowState != WindowState.Minimized;
            if (OperatingSystem.IsMacOS() && Files.MacNotifier.IsAvailable)
            {
                var notifier = new Files.MacNotifier(BringForward);
                services.ShowWindowsNote = notifier.Show;
                Closed += (_, _) => services.ShowWindowsNote = null;
            }
            if (OperatingSystem.IsWindows())
            {
                // Made with the first notification, when the window is sure to be up; taken away again as the window closes.
                services.ShowWindowsNote = (title, text, onClick) => (windowsNotes ??= new WindowsNotifier(this, BringForward)).Show(title, text, onClick);
                Closed += (_, _) =>
                {
                    services.ShowWindowsNote = null;
                    windowsNotes?.Dispose();
                    windowsNotes = null;
                };
            }
            Restore(services.Settings.Window, main);
            ApplyAppearance(services.Settings.Appearance);
            services.Settings.AppearanceChanged += ApplyAppearance;
            AreaColours.Apply(services.Settings.ColourCoding);
            services.Settings.ColoursChanged += () => AreaColours.Apply(services.Settings.ColourCoding);
            FollowMenu(main);
            WireScreenshots(main, services);
            WireRecording(main, services);
            WireQuickNote(services);
            WireNewTask(services);
            WireTools(services);
            WireCompose(services);
            WireColourPicker(services);
            WireRuler(services);
            WireScreenText(services);
            WireShortcuts(services);
            WirePictures(services);
            WireChat(services, main);
        }
    }

    private async Task CloseWhenReady(MainViewModel main, AppServices services)
    {
        preparing = true;
        try
        {
            var unfinished = await FinishRecordingBeforeClose(main);
            string? problem;
            List<Window> hidden = [];
            try
            {
                problem = Together(unfinished, Together(main.KeepOpenWork(), UnsavedHere()));
                // Everything typed is saved, so the windows go at once. A mail still to send and the last sync
                // (a few seconds when the server is slow or off) finish behind them, and then the app ends.
                if (problem is null)
                {
                    // Its words are saved before the last sync, not after it.
                    quickNote?.Close();
                    hidden = HideEveryWindow();
                    SingleCopy.StopListening();
                }
                problem = await main.FinishBeforeCloseAsync(problem);
            }
            catch (Exception e)
            {
                AppLog.Write("Saving open work before closing failed", e);
                problem = "Open work couldn't all be saved: " + e.Message;
            }
            if (!closing.Leaves(problem, DateTimeOffset.Now))
            {
                // Something needs the person after all (a mail that wouldn't go): the windows come back to say so.
                foreach (var window in hidden)
                    window.Show();
                if (hidden.Count > 0)
                {
                    SingleCopy.ListenAgain();
                    Activate();
                }
                // Closing again leaves anyway, so a mail server that's down can't keep the app open (ClosingAgain).
                App.AfterExit = null;
                App.RestartAfterExit = false;
                services.ShowNote?.Invoke("Not closed yet", problem + " Close again to leave without it.", null);
                return;
            }
        }
        finally
        {
            preparing = false;
        }
        await SecretClipboard.ClearNowAsync();
        readyToClose = true;
        Close();
    }

    private void KeepBeforeWindowsStops(MainViewModel main)
    {
        readyToClose = true;
        try
        {
            main.KeepOpenWork();
            if (!main.HasMailGoing)
                return;
            // The mail goes, or is saved to Drafts, while this waits; Windows ends an app that takes over 5 seconds.
            var frame = new Avalonia.Threading.DispatcherFrame();
            async Task Finish()
            {
                await Task.WhenAny(main.FinishMailAsync(), Task.Delay(TimeSpan.FromSeconds(4)));
                frame.Continue = false;
            }
            Finish().Forget("Sending mail before Windows shuts down");
            Avalonia.Threading.Dispatcher.UIThread.PushFrame(frame);
        }
        catch (Exception e)
        {
            AppLog.Write("Saving open work before Windows shut down failed", e);
        }
    }

    // Hides every window of the app that is showing, and says which, so they can be shown again.
    private static List<Window> HideEveryWindow()
    {
        var showing = Application.Current?.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop
            ? desktop.Windows.Where(w => w.IsVisible).ToList()
            : [];
        foreach (var window in showing)
            window.Hide();
        return showing;
    }

    /// <summary>Opens the window where it was last time, at the same size and on the same page.</summary>
    private void Restore(WindowPlacement? placement, MainViewModel main)
    {
        if (placement is null)
            return;
        Width = Math.Max(MinWidth, placement.Width);
        Height = Math.Max(MinHeight, placement.Height);
        WindowStartupLocation = WindowStartupLocation.Manual;
        Position = new Avalonia.PixelPoint(placement.X, placement.Y);
        if (placement.Maximized)
            WindowState = WindowState.Maximized;
        // The tabs come back as they were; before there were tabs, the page that was open.
        if (App.Services?.Settings.Tabs is { Pages.Count: > 0 } tabs)
        {
            main.RestoreTabs(tabs);
            Dispatcher.UIThread.Post(() => RestorePopOuts(main, tabs));
        }
        else if (Enum.TryParse<Page>(placement.LastPage, out var key) && main.Modules.FirstOrDefault(m => m.Key == key && !main.Sidebar.Hides(m)) is { } page)
            main.Selected = page;
    }

    private bool watchingScreen;

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        // Freezes of the screen go into the log with what was showing, so a click that went nowhere can be traced.
        if (!watchingScreen)
        {
            watchingScreen = true;
            var watch = new ScreenWatch(() => (DataContext as MainViewModel)?.Current?.Title ?? "");
            Closed += (_, _) => watch.Dispose();
        }
        // A screen that was there last time may be unplugged now: bring the window back into view.
        if (Screens.ScreenFromPoint(Position + new Avalonia.PixelPoint(40, 20)) is null && Screens.Primary is { } screen)
            Position = new Avalonia.PixelPoint(
                screen.WorkingArea.X + Math.Max(0, (screen.WorkingArea.Width - (int)(Width * screen.Scaling)) / 2),
                screen.WorkingArea.Y + Math.Max(0, (screen.WorkingArea.Height - (int)(Height * screen.Scaling)) / 2));
        // Closed on a big screen and opened on a smaller one: made to fit it.
        if (WindowState == WindowState.Normal && Screens.ScreenFromPoint(Position + new Avalonia.PixelPoint(40, 20)) is { } here)
        {
            var area = here.WorkingArea;
            var (x, y, width, height) = Webignite.Core.Layout.WindowFitting.Into(Position.X, Position.Y, Width, Height,
                (area.X, area.Y, area.Width, area.Height), here.Scaling, MinWidth, MinHeight);
            if ((width, height) != (Width, Height))
            {
                (Width, Height) = (width, height);
                Position = new Avalonia.PixelPoint(x, y);
            }
        }
    }

    private bool readyToClose, preparing;
    private readonly Webignite.Core.Layout.ClosingAgain closing = new();

    // The chat, tools, pictures and quick note close with the app: once it really closes, not when closing is called off.
    private readonly List<Action> alongside = [];

    private void ClosesAlong(Action close) => alongside.Add(close);

    // What only the windows know isn't saved.
    private string? UnsavedHere() =>
        newTask?.Part is { HasTyping: true, Saved: null } ? "The New task box has a task that isn't saved."
        : toolWindows.TryGetValue(ToolKind.Snippets, out var tool) && tool.Tools.Snippets.HasUnsavedSnippet ? "A snippet being written isn't saved."
        : null;

    private static string? Together(string? first, string? second) => first is null ? second : second is null ? first : first + " " + second;

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel || App.Services is not { } services || DataContext is not MainViewModel main)
            return;
        // Closing waits until open work is saved and a mail in its undo wait has gone. Windows shutting down gives a
        // few seconds only and can't be asked anything, so what can be saved is saved here and now. On a Mac, Quit and
        // Cmd+Q arrive as the whole app shutting down, and the Mac does wait, so there it is always done in full.
        if (!readyToClose && e.CloseReason == WindowCloseReason.OSShutdown && !OperatingSystem.IsMacOS())
            KeepBeforeWindowsStops(main);
        if (!readyToClose && (e.CloseReason == WindowCloseReason.WindowClosing || OperatingSystem.IsMacOS()))
        {
            e.Cancel = true;
            if (!preparing)
                CloseWhenReady(main, services).Forget("Getting ready to close");
            return;
        }
        var before = services.Settings.Window;
        var normal = WindowState == WindowState.Normal;
        var place = new Avalonia.PixelPoint(before?.X ?? Position.X, before?.Y ?? Position.Y);
        // Maximised on another screen than it was last on: it opens maximised on this one.
        if (WindowState == WindowState.Maximized && Screens.ScreenFromWindow(this) is { } on
            && Screens.ScreenFromPoint(place + new Avalonia.PixelPoint(40, 20))?.Bounds != on.Bounds)
            place = new Avalonia.PixelPoint(on.WorkingArea.X + 40, on.WorkingArea.Y + 40);
        services.Settings.Window = new WindowPlacement
        {
            // Maximised or minimised: keep the normal size from last time so un-maximising still looks right.
            X = normal ? Position.X : place.X,
            Y = normal ? Position.Y : place.Y,
            Width = normal ? Width : before?.Width ?? Width,
            Height = normal ? Height : before?.Height ?? Height,
            Maximized = WindowState == WindowState.Maximized,
            LastPage = main.Selected.Key.ToString(),
        };
        services.Settings.Tabs = main.TabState(Placement);
        foreach (var close in alongside)
            close();
        ClosePopOutsQuietly();
    }

    /// <summary>The colours, the style and the movement (<see cref="Looks"/> puts both on every window); pages get their fade.</summary>
    private void ApplyAppearance(AppearanceSettings appearance)
    {
        Palettes.Apply(appearance);
        Looks.Follow(this);
        Looks.Apply(appearance);
        var motion = WindowsMotion.Effective(appearance.Motion);
        Controls.Spinner.Still = motion == Motion.Off;
        ScrollingHost.PageTransition = FadeRise.For(motion);
        FullHost.PageTransition = FadeRise.For(motion);
    }

    // Picking a tab shows it. While a tab's page is being swapped the strip briefly has nothing picked; that is ignored.
    private void TabPicked(object? sender, SelectionChangedEventArgs e)
    {
        if (TabStrip.SelectedItem is PageHost tab && DataContext is MainViewModel main && main.Current != tab)
            main.Current = tab;
    }

    // A middle click on a tab closes it, as in a browser.
    private void TabReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (e.InitialPressMouseButton == MouseButton.Middle && (sender as Control)?.DataContext is PageHost tab && DataContext is MainViewModel main)
        {
            main.CloseTab(tab);
            e.Handled = true;
        }
    }

    private QuickSearchViewModel? Search => (DataContext as MainViewModel)?.Search;

    private void SearchKeys(object? sender, KeyEventArgs e)
    {
        if (Search is not { } search)
            return;
        switch (e.Key)
        {
            case Key.Down: search.Move(1); e.Handled = true; break;
            case Key.Up: search.Move(-1); e.Handled = true; break;
            case Key.Enter: search.OpenChosen(); e.Handled = true; break;
            case Key.Escape: search.Hide(); e.Handled = true; break;
        }
    }

    // A click on the dimmed part closes the list; one inside the box is for the box.
    private void CloseShortcuts(object? sender, PointerPressedEventArgs e)
    {
        if (ReferenceEquals(e.Source, sender) && DataContext is MainViewModel main)
            main.ShowingShortcuts = false;
    }

    // The list is built when F1 first asks for it, and let go when it closes, so it costs nothing at start-up.
    private void ShowShortcutList(MainViewModel main)
    {
        if (!main.ShowingShortcuts)
        {
            ShortcutHost.Content = null;
            return;
        }
        var list = new ShortcutListView { DataContext = main.ShortcutsPart };
        ShortcutHost.Content = list;
        Avalonia.Threading.Dispatcher.UIThread.Post(list.FocusSearch, Avalonia.Threading.DispatcherPriority.Background);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape && DataContext is MainViewModel { MenuPart.IsMenuOpen: true } menu)
        {
            menu.MenuPart.IsMenuOpen = false;
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Escape && DataContext is MainViewModel { ShowingShortcuts: true } main)
        {
            main.ShowingShortcuts = false;
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Escape && Search is { IsOpen: true } search)
        {
            search.Hide();
            e.Handled = true;
            return;
        }
        // Alt+Left and Alt+Right, as in a browser, where nothing on the page wanted them (Files has its own).
        if (!Here.IsMac && !e.Handled && e.KeyModifiers == KeyModifiers.Alt && e.Key is Key.Left or Key.Right && DataContext is MainViewModel { InBeside: false } places)
        {
            e.Handled = e.Key == Key.Left ? places.StepBack() : places.StepForward();
            return;
        }
        // Esc nobody else wanted: closes what is open on the page, e.g. from an invoice to the list.
        if (e.Key == Key.Escape && !e.Handled && DataContext is MainViewModel page && page.GoBack())
        {
            e.Handled = true;
            return;
        }
        // A shortcut that writing uses as well: a link comes first. The window's key bindings take a key before the
        // page sees it, so this one is taken here instead, only once nothing on the page wanted it.
        if (!e.Handled && e.KeyModifiers == Here.MainKey && DataContext is MainViewModel keys)
        {
            if (e.Key == Key.K)
            {
                keys.Search.ShowCommand.Execute(null);
                e.Handled = true;
                return;
            }
            // Bold comes first too, in anything that takes it.
            if (e.Key == Key.B && keys.MenuPart.IsSidebarMenu && FocusManager?.GetFocusedElement() is not TextBox)
            {
                keys.Sidebar.ToggleCommand.Execute(null);
                e.Handled = true;
                return;
            }
            // Ctrl+Z that no box or page took (a box undoes its own typing; Files and Mark-up their own changes):
            // the newest change made anywhere, as the note offered.
            if (e.Key == Key.Z && FocusManager?.GetFocusedElement() is not TextBox && keys.UndoLast())
            {
                e.Handled = true;
                return;
            }
        }
        base.OnKeyDown(e);
    }

    private void OpenSearchHit(object? sender, RoutedEventArgs e) => Search?.OpenChosen();

    private void CloseSearch(object? sender, PointerPressedEventArgs e) => Search?.Hide();

    // Clicks inside the box shouldn't reach the dimmed background and close it.
    private void KeepSearchOpen(object? sender, PointerPressedEventArgs e) => e.Handled = true;

    /// <summary>A note in the bottom corner of the window. It fades after a few seconds; clicking it runs the action.</summary>
    private static readonly TimeSpan NoteShows = TimeSpan.FromSeconds(8);

    // What was said in the corner lately, so the same note raised twice in a row shows once.
    private readonly Dictionary<string, DateTime> lately = [];

    private WindowsNotifier? windowsNotes;

    // From a click on a Windows notification: the window comes back from the taskbar and to the front.
    private void BringForward()
    {
        Front.Bring(this);
    }

    private void ShowNote(string title, string text, Action? onClick)
    {
        var now = DateTime.UtcNow;
        foreach (var gone in lately.Where(n => now - n.Value > NoteShows).Select(n => n.Key).ToList())
            lately.Remove(gone);
        // Each undo is its own, so those always show.
        var key = title + "\n" + text;
        if (onClick is null || text != "Click here to undo.")
        {
            if (lately.ContainsKey(key))
                return;
            lately[key] = now;
        }
        // Kept under the bell as well, to read later and dismiss (not the offers to undo).
        (DataContext as MainViewModel)?.KeepNote(title, text, onClick);
        notes.Show(new Notification(title, text, NotificationType.Information, NoteShows, onClick: () =>
        {
            Front.Bring(this);
            onClick?.Invoke();
        }));
    }

    // Windows: the taskbar button flashes until the window is brought to the front. A Mac's Dock icon bounces once.
    private void Flash()
    {
        if (OperatingSystem.IsMacOS())
            Files.MacDesk.Bounce();
        if (!OperatingSystem.IsWindows() || TryGetPlatformHandle()?.Handle is not { } handle)
            return;
        var info = new FlashInfo
        {
            Size = (uint)Marshal.SizeOf<FlashInfo>(),
            Window = handle,
            Flags = FlashTray | FlashUntilForeground,
            Count = 3,
        };
        FlashWindowEx(ref info);
    }

    private const uint FlashTray = 0x2;
    private const uint FlashUntilForeground = 0xC;

    [StructLayout(LayoutKind.Sequential)]
    private struct FlashInfo
    {
        public uint Size;
        public IntPtr Window;
        public uint Flags;
        public uint Count;
        public uint Timeout;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FlashWindowEx(ref FlashInfo info);
}
