using Avalonia.Controls;
using Avalonia.Input;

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
    /// <summary>Opens the menu on a control; true when there was anything to show.</summary>
    public static bool Show(Control? on, IEnumerable<MenuLine> lines)
    {
        var items = Build(lines);
        if (on is null || items.Count == 0)
            return false;
        new ContextMenu { ItemsSource = items }.Open(on);
        return true;
    }

    /// <summary>The menu items for the lines, tidied of loose separators.</summary>
    public static List<Control> Build(IEnumerable<MenuLine> lines)
    {
        var items = new List<Control>();
        foreach (var line in lines)
        {
            if (line.IsSeparator)
            {
                if (items.Count > 0 && items[^1] is not Separator)
                    items.Add(new Separator());
                continue;
            }
            var item = new MenuItem { Header = line.Header, IsEnabled = line.Run is not null || line.Items.Count > 0 };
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
