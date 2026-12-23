using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using Webignite.Core.Web;
using Webignite.Tools.Web;

namespace MacBrowserTrial;

/// <summary>The page as WebKit draws it, in a pane of the window.</summary>
internal sealed class PagePane : NativeControlHost
{
    public MacWebCore Core { get; } = new();

    protected override IPlatformHandle CreateNativeControlCore(IPlatformHandle parent) => new PlatformHandle(Core.View, "NSView");

    protected override void DestroyNativeControlCore(IPlatformHandle control) => Core.Dispose();
}

/// <summary>An address bar, a list of devices, and the page shown as the one picked.</summary>
internal sealed class TrialWindow : Window
{
    private readonly TextBox address = new() { PlaceholderText = "Web address" };
    private readonly ComboBox devices = new() { MinWidth = 220 };
    private readonly CheckBox sideways = new() { Content = "Sideways" };
    private readonly TextBlock note = new() { Margin = new Thickness(12, 4), TextWrapping = TextWrapping.Wrap };
    private readonly Panel room = new() { Background = Brushes.Gainsboro };

    public TrialWindow()
    {
        Title = "Ignis browser trial";
        Width = 1200;
        Height = 860;
        address.Text = "https://www.webignite.co.za";
        devices.ItemsSource = Devices.All.Select(d => d.Name).Prepend("Fit the window").ToList();
        devices.SelectedIndex = 0;
        var back = new Button { Content = "Back" };
        var forward = new Button { Content = "Forward" };
        var again = new Button { Content = "Reload" };
        var go = new Button { Content = "Open" };
        back.Click += (_, _) => Page.Core.Step(-1);
        forward.Click += (_, _) => Page.Core.Step(1);
        again.Click += (_, _) => Page.Core.Reload();
        go.Click += (_, _) => Go();
        address.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
                Go();
        };
        devices.SelectionChanged += (_, _) => ShowAs(reload: true);
        sideways.IsCheckedChanged += (_, _) => ShowAs(reload: false);
        room.SizeChanged += (_, _) => ShowAs(reload: false);

        var left = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { back, forward, again } };
        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { go, devices, sideways } };
        DockPanel.SetDock(left, Dock.Left);
        DockPanel.SetDock(right, Dock.Right);
        address.Margin = new Thickness(8, 0);
        var bar = new DockPanel { Margin = new Thickness(12, 10, 12, 4), Children = { left, right, address } };
        DockPanel.SetDock(bar, Dock.Top);
        DockPanel.SetDock(note, Dock.Top);
        room.Children.Add(Page);
        Content = new DockPanel { Children = { bar, note, room } };

        Page.Core.Loading += _ => note.Text = "Opening…";
        Page.Core.Titled += title => Title = title + " - Ignis browser trial";
        Page.Core.Opened += page =>
        {
            note.Text = page.Ok ? SizeNow : $"{page.Address}: {page.Problem}";
            if (page.Ok)
                address.Text = page.Address.AbsoluteUri;
        };
        if (Program.CheckInto is null)
            Opened += (_, _) => Go();
    }

    public PagePane Page { get; } = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };

    /// <summary>The size of the page and how far it was shrunk, as Ignis words it.</summary>
    public string SizeNow { get; private set; } = "";

    private void Go()
    {
        if (PageCapture.Address(address.Text ?? "") is { } where)
            Page.Core.Open(where);
        else
            note.Text = "That isn't a web address.";
    }

    public void Pick(string? device, bool turned)
    {
        sideways.IsChecked = turned;
        devices.SelectedIndex = device is null ? 0 : Devices.All.Select(d => d.Name).ToList().IndexOf(device) + 1;
        ShowAs(reload: false);
    }

    private void ShowAs(bool reload)
    {
        if (devices.SelectedIndex <= 0)
        {
            (Page.Width, Page.Height) = (room.Bounds.Width, room.Bounds.Height);
            Page.Core.CallItself("");
            Page.Core.Scale(1);
            SizeNow = "";
        }
        else
        {
            var device = Devices.All[devices.SelectedIndex - 1];
            var (width, height) = device.Screen(sideways.IsChecked == true);
            var fit = Devices.Fit(width, height, room.Bounds.Width, room.Bounds.Height);
            (Page.Width, Page.Height) = (Math.Round(width * fit), Math.Round(height * fit));
            Page.Core.CallItself(device.UserAgent);
            Page.Core.Scale(fit);
            SizeNow = $"{device.Name}, {Devices.SizeWords(width, height, fit)}";
        }
        note.Text = SizeNow;
        if (reload)
            Page.Core.Reload();
    }
}
