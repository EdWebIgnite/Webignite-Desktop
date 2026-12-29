using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Views;

/// <summary>
/// One page in a window of its own. Dragging its header moves the window; letting go over the main window's
/// tabs puts the page back there. Closing the window closes the page, or puts it back when it has work open.
/// </summary>
public partial class PageWindow : Window
{
    private readonly MainViewModel? main;
    private readonly Func<PixelPoint, bool>? overMainTabs;
    private PixelPoint dragFrom;
    private PixelPoint windowFrom;
    private bool dragging;

    /// <summary>Set when the window is closed because the page went back or the app is closing, not by the person.</summary>
    internal bool ClosingQuietly { get; set; }

    /// <summary>Already closed, so it isn't closed a second time when its page is let go.</summary>
    internal bool IsClosed { get; private set; }

    public PageWindow()
    {
        InitializeComponent();
        AddHandler(PointerPressedEvent, MouseBack, RoutingStrategies.Tunnel);
    }

    public PageWindow(PageHost host, MainViewModel main, Func<PixelPoint, bool> overMainTabs) : this()
    {
        DataContext = host;
        this.main = main;
        this.overMainTabs = overMainTabs;
        Header.PointerPressed += HeaderPressed;
        Header.PointerMoved += HeaderMoved;
        Header.PointerReleased += HeaderReleased;
    }

    public PageHost? Host => DataContext as PageHost;

    /// <summary>Ctrl+K here: the search is over the main window, which comes forward with it.</summary>
    internal event Action? SearchAsked;

    // The keys that work on the page in the main window work here too, once nothing on the page wanted them. Ctrl+W
    // closes this window, as it closes a tab in the main one.
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || Host is not { } host || main is null)
            return;
        var ctrl = e.KeyModifiers == Here.MainKey;
        if (e.Key == Key.Escape && e.KeyModifiers == KeyModifiers.None)
            e.Handled = host.GoBack();
        else if (e.Key == Key.F5)
        {
            main.RefreshAsync(host).Forget("Reading the page again", tell: true);
            e.Handled = true;
        }
        else if (ctrl && e.Key == Key.W)
        {
            Close();
            e.Handled = true;
        }
        else if (ctrl && e.Key == Key.N)
        {
            MainViewModel.New(host);
            e.Handled = true;
        }
        else if (ctrl && e.Key == Key.K)
        {
            SearchAsked?.Invoke();
            e.Handled = true;
        }
        else if (ctrl && e.Key == Key.Z && FocusManager?.GetFocusedElement() is not TextBox)
            e.Handled = main.UndoLast();
        else if (e.KeyModifiers == (Here.MainKey | KeyModifiers.Shift) && e.Key is >= Key.D1 and <= Key.D4)
        {
            MainViewModel.TogglePane(host, e.Key - Key.D0);
            e.Handled = true;
        }
    }

    private void GoBack(object? sender, RoutedEventArgs e) => Host?.GoBack();

    // The mouse's back button, wherever it is pressed.
    private void MouseBack(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.PointerUpdateKind == PointerUpdateKind.XButton1Pressed && Host?.GoBack() == true)
            e.Handled = true;
    }

    private void PutBack(object? sender, RoutedEventArgs e)
    {
        if (Host is { } host)
            main?.DockBack(host);
    }

    // The header moves the window by hand, so where it is let go is known and can put the page back.
    private void HeaderPressed(object? sender, PointerPressedEventArgs e)
    {
        // The buttons on the header do their own thing.
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || WindowState != WindowState.Normal
            || (e.Source as Avalonia.Visual)?.FindAncestorOfType<Button>(includeSelf: true) is not null)
            return;
        dragging = true;
        dragFrom = this.PointToScreen(e.GetPosition(this));
        windowFrom = Position;
        e.Pointer.Capture(Header);
    }

    private void HeaderMoved(object? sender, PointerEventArgs e)
    {
        if (!dragging)
            return;
        var now = this.PointToScreen(e.GetPosition(this));
        Position = windowFrom + (now - dragFrom);
    }

    private void HeaderReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!dragging)
            return;
        dragging = false;
        e.Pointer.Capture(null);
        var at = this.PointToScreen(e.GetPosition(this));
        if (Host is { } host && overMainTabs?.Invoke(at) == true)
            main?.DockBack(host);
    }

    protected override void OnClosed(EventArgs e)
    {
        IsClosed = true;
        base.OnClosed(e);
        if (!ClosingQuietly && Host is { } host)
            main?.PoppedOutClosed(host);
        DataContext = null;
    }
}
