using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.VisualTree;
using Webignite.Desktop.Controls;

namespace Webignite.Desktop;

/// <summary>
/// One line of a right-click menu, made by a view model or a shared helper so the menu can be tested without a
/// window: what it says, what it does, and the lines under it for a submenu. A line with nothing to do and nothing
/// under it shows greyed, as a note.
/// </summary>
public sealed record MenuLine(string Header, Action? Run = null)
{
    public IReadOnlyList<MenuLine> Items { get; init; } = [];
    public string? Tip { get; init; }

    /// <summary>
    /// The key that does the same where the menu was opened, shown in grey on the right ("Enter", "Ctrl+C"). Only give
    /// one that really works there: it is shown, not listened for.
    /// </summary>
    public string? Shortcut { get; init; }
    public bool IsSeparator { get; init; }

    /// <summary>On the short menu that opens first; the rest wait behind More options. A menu with no main line opens whole.</summary>
    public bool Main { get; init; }

    /// <summary>In the row of big buttons along the top, icon over the words; give it an <see cref="Icon"/>.</summary>
    public bool Quick { get; init; }

    /// <summary>The icon's name (as the Icon converter knows it), for a line in the top row.</summary>
    public string? Icon { get; init; }

    public static MenuLine Separator { get; } = new("-") { IsSeparator = true };

    /// <summary>A submenu, or a greyed line saying why there is nothing in it.</summary>
    public static MenuLine Sub(string header, IReadOnlyList<MenuLine> items, string empty) =>
        items.Count > 0 ? new MenuLine(header) { Items = items } : new MenuLine(header) { Items = [new MenuLine(empty)] };
}

/// <summary>
/// Right-click menus made in code as the click comes (<c>ContextRequested</c>), so no row carries a menu of its own
/// until it is asked for. Separators at the ends or side by side are dropped.
/// </summary>
public static class Menus
{
    /// <summary>The header of the line on a short menu that opens the whole menu in its place.</summary>
    public const string MoreOptions = "More options";

    /// <summary>
    /// Opens the menu on a control; true when there was anything to show. When some lines are main, the short menu
    /// opens first, as Windows 11 does, with More options at the end to open the whole menu in its place.
    /// </summary>
    public static bool Show(Control? on, IEnumerable<MenuLine> lines)
    {
        var all = lines.ToList();
        if (on is null || all.All(l => l.IsSeparator))
            return false;
        var menu = new ContextMenu();
        var shortened = Shorten(all, () => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            menu.ItemsSource = Build(all, menu.Close);
            menu.Open(on);
        }));
        menu.ItemsSource = Build(shortened, menu.Close);
        menu.Open(on);
        return true;
    }

    /// <summary>
    /// The short menu: the top row and the main lines, with More options at the end when anything was left out; the
    /// whole menu when no line is main.
    /// </summary>
    public static IReadOnlyList<MenuLine> Shorten(IReadOnlyList<MenuLine> all, Action more)
    {
        if (!all.Any(l => l.Main))
            return all;
        var kept = all.Where(l => l.Main || l.Quick || l.IsSeparator).ToList();
        if (kept.Count(l => !l.IsSeparator) < all.Count(l => !l.IsSeparator))
            kept.AddRange([MenuLine.Separator, new MenuLine(MoreOptions, more) { Icon = "More" }]);
        return kept;
    }

    /// <summary>The menu items for the lines, tidied of loose separators; the top row's buttons call <paramref name="close"/>.</summary>
    public static List<Control> Build(IEnumerable<MenuLine> lines, Action? close = null)
    {
        var items = new List<Control>();
        var list = lines.ToList();
        var quick = list.Where(l => l.Quick && l.Run is not null).ToList();
        if (quick.Count > 0)
        {
            var run = quick.Select(l => (l.Header, l.Icon, l.Run!, l.Shortcut)).ToList();
            items.Add(QuickRow(run, close));
            items.Add(new Separator());
        }
        foreach (var line in list.Where(l => !(l.Quick && l.Run is not null)))
        {
            if (line.IsSeparator)
            {
                if (items.Count > 0 && items[^1] is not Separator)
                    items.Add(new Separator());
                continue;
            }
            var item = new MenuItem { Header = line.Header, IsEnabled = line.Run is not null || line.Items.Count > 0 };
            if (line.Icon is { } iconName && IconData(iconName) is { } data)
                item.Icon = new Icon { Data = data, Size = 15 };
            if (line.Tip is { } tip)
                ToolTip.SetTip(item, tip);
            if (line.Shortcut is { } keys)
                item.InputGesture = KeyGesture.Parse(keys);
            if (line.Run is { } run)
                item.Click += (_, _) => run();
            if (line.Items.Count > 0)
                item.ItemsSource = Build(line.Items);
            items.Add(item);
        }
        while (items.Count > 0 && items[^1] is Separator)
            items.RemoveAt(items.Count - 1);
        return items;
    }

    /// <summary>
    /// The row of big buttons along the top of a menu, icon over the words, as Windows 11 has Cut, Copy, Rename and
    /// Delete. Each button does its job and closes the menu.
    /// </summary>
    public static MenuItem QuickRow(IReadOnlyList<(string Header, string? Icon, Action Run, string? Shortcut)> buttons, Action? close)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, Margin = new Avalonia.Thickness(4, 0) };
        foreach (var (header, icon, run, shortcut) in buttons)
        {
            var face = new StackPanel { Spacing = 3, HorizontalAlignment = HorizontalAlignment.Center };
            if (icon is not null && IconData(icon) is { } data)
                face.Children.Add(new Icon { Data = data, Size = 17, HorizontalAlignment = HorizontalAlignment.Center });
            var words = new TextBlock { Text = header, HorizontalAlignment = HorizontalAlignment.Center };
            words.Bind(TextBlock.FontSizeProperty, words.GetResourceObservable("Text12"));
            face.Children.Add(words);
            var button = new Button { Content = face, Classes = { "menuquick" } };
            if (shortcut is not null)
                ToolTip.SetTip(button, $"{header} ({shortcut})");
            button.Click += (_, _) =>
            {
                close?.Invoke();
                run();
            };
            row.Children.Add(button);
        }
        return new MenuItem { Header = row, Classes = { "quickrow" } };
    }

    /// <summary>
    /// Shortens a menu made of controls (a XAML menu, or one built of menu items): lines with the class "extra" wait
    /// behind More options, lines with the class "quick" (their icon's name in Tag) go in the top row of big buttons.
    /// Separators at the ends or side by side are dropped.
    /// </summary>
    public static List<Control> ShortOf(IReadOnlyList<Control> all, Action more, Action close)
    {
        var shown = new List<Control>();
        var quick = all.OfType<MenuItem>().Where(i => i.Classes.Contains("quick") && i.IsVisible && i.IsEffectivelyEnabled).ToList();
        if (quick.Count > 0)
        {
            shown.Add(QuickRow([.. quick.Select(i => (i.Header as string ?? "", i.Tag as string, (Action)(() => i.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent))),
                i.InputGesture?.ToString()))], close));
            shown.Add(new Separator());
        }
        foreach (var item in all)
        {
            if (item.Classes.Contains("extra") || quick.Contains(item))
                continue;
            if (item is Separator && (shown.Count == 0 || shown[^1] is Separator))
                continue;
            shown.Add(item);
        }
        while (shown.Count > 0 && shown[^1] is Separator)
            shown.RemoveAt(shown.Count - 1);
        if (all.Any(i => i.Classes.Contains("extra") && i.IsVisible))
        {
            shown.Add(new Separator());
            var moreItem = new MenuItem { Header = MoreOptions, Icon = IconData("More") is { } data ? new Icon { Data = data, Size = 15 } : null };
            moreItem.Click += (_, _) => more();
            shown.Add(moreItem);
        }
        return shown;
    }

    /// <summary>Opens a menu of controls short first; More options opens the whole of it in its place.</summary>
    public static void OpenShort(Control on, IReadOnlyList<Control> all)
    {
        var menu = new ContextMenu();
        menu.ItemsSource = ShortOf(all, () => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            menu.ItemsSource = null;
            menu.ItemsSource = all;
            menu.Open(on);
        }), menu.Close);
        menu.Open(on);
    }

    /// <summary>
    /// Set on a ContextMenu written in XAML: it opens short (lines with the class "extra" behind More options, "quick"
    /// lines in the top row), and More options opens it whole.
    /// </summary>
    public static readonly Avalonia.AttachedProperty<bool> ShortProperty =
        Avalonia.AvaloniaProperty.RegisterAttached<ContextMenu, bool>("Short", typeof(Menus));

    public static bool GetShort(ContextMenu menu) => menu.GetValue(ShortProperty);

    public static void SetShort(ContextMenu menu, bool value) => menu.SetValue(ShortProperty, value);

    static Menus()
    {
        ShortProperty.Changed.AddClassHandler<ContextMenu>((menu, e) =>
        {
            if (e.NewValue is not true)
                return;
            List<Control>? all = null;
            var whole = false;
            menu.Opening += (_, _) =>
            {
                all ??= [.. menu.Items.OfType<Control>()];
                var placed = AttachedTo(menu) ?? menu.PlacementTarget ?? menu.Parent as Control;
                menu.Items.Clear();
                if (whole)
                {
                    foreach (var item in all)
                        menu.Items.Add(item);
                    return;
                }
                foreach (var item in ShortOf(all, () => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                {
                    // Opened from code, Avalonia doesn't raise Opening, so the whole menu goes in first.
                    menu.Items.Clear();
                    foreach (var item in all)
                        menu.Items.Add(item);
                    if ((AttachedTo(menu) ?? placed) is not { } on)
                        return;
                    whole = true;
                    try
                    {
                        menu.Open(on);
                    }
                    finally
                    {
                        whole = false;
                    }
                }), menu.Close))
                    menu.Items.Add(item);
            };
        });
    }

    /// <summary>
    /// The control a menu belongs to. Open, a menu sits in a popup placed on whatever was right-clicked (a line's text,
    /// its picture), but it can only be opened again on the control it is set on, so More options looks up from there.
    /// </summary>
    public static Control? AttachedTo(ContextMenu menu)
    {
        Control?[] starts = [menu.PlacementTarget, (menu.Parent as Avalonia.Controls.Primitives.Popup)?.PlacementTarget, menu.Parent as Control];
        foreach (var start in starts)
            for (var at = start; at is not null; at = at.GetVisualParent() as Control ?? at.Parent as Control)
                if (at.ContextMenu == menu)
                    return at;
        return null;
    }

    private static Avalonia.Media.Geometry? IconData(string name) =>
        IconConverter.Instance.Convert(name, typeof(object), null, System.Globalization.CultureInfo.InvariantCulture) as Avalonia.Media.Geometry;

    /// <summary>The headers of the lines that can be clicked or opened, for tests: submenus as "Due/Today".</summary>
    public static IReadOnlyList<string> Headers(IEnumerable<MenuLine> lines, string prefix = "")
    {
        var headers = new List<string>();
        foreach (var line in lines.Where(l => !l.IsSeparator))
        {
            headers.Add(prefix + line.Header);
            headers.AddRange(Headers(line.Items, prefix + line.Header + "/"));
        }
        return headers;
    }
}
