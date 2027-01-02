using Avalonia.Controls;
using Avalonia.Input;
using Webignite.Desktop.Controls;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Views;

/// <summary>The right-click menu on a mail, in a list or open: the short menu first, and the whole one from More options.</summary>
internal sealed class MailMenu(Func<MailViewModel?> page)
{
    public void Opening(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (page() is not { } mail || sender is not ContextMenu menu)
            return;
        var items = mail.MessageMenu();
        if (items.Count == 0)
        {
            e.Cancel = true;
            return;
        }
        // The short menu first, as Windows does; More options opens the whole menu in its place.
        var full = wholeMenu;
        wholeMenu = false;
        Fill(menu.Items, menu.Close, full ? items : MailMenuItem.Short(items, () =>
        {
            var placed = Menus.AttachedTo(menu) ?? menu.PlacementTarget ?? menu.Parent as Control;
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                // Opened from code, Avalonia doesn't raise Opening, so the whole menu goes in first.
                Fill(menu.Items, menu.Close, items);
                if ((Menus.AttachedTo(menu) ?? placed) is not { } target)
                    return;
                wholeMenu = true;
                try
                {
                    menu.Open(target);
                }
                finally
                {
                    wholeMenu = false;
                }
            });
            return Task.CompletedTask;
        }));
    }

    // Set by More options, so the menu that opens next is the whole one.
    private bool wholeMenu;

    /// <summary>Turns the view model's menu lines into menu items.</summary>
    internal static void Fill(ItemCollection target, IReadOnlyList<MailMenuItem> items) => Fill(target, null, items);

    // The quick lines (Reply, Reply all, Forward) go in a row of big buttons along the top, as Windows 11 does.
    private static void Fill(ItemCollection target, Action? close, IReadOnlyList<MailMenuItem> items)
    {
        target.Clear();
        var quick = items.Where(i => i.Quick && i.Run is not null).ToList();
        if (quick.Count > 0)
        {
            target.Add(Menus.QuickRow([.. quick.Select(i => (i.Header, i.Icon, (Action)(() => i.Run!().Forget("Doing something to mail")), i.Gesture))], close));
            target.Add(new Separator());
        }
        foreach (var item in items.Where(i => !(i.Quick && i.Run is not null)))
            if (!item.IsSeparator || target.Count > 0 && target[^1] is not Separator)
                target.Add(Build(item));
    }

    private static Control Build(MailMenuItem item)
    {
        if (item.IsSeparator)
            return new Separator();
        var menuItem = new MenuItem { Header = item.Header, IsEnabled = item.IsEnabled, InputGesture = Gesture(item.Gesture) };
        if (item.Colour is { } colour)
            menuItem.Icon = new CategoryDot { Colour = colour, Size = 10 };
        else if (item.Icon is { } icon && IconConverter.Instance.Convert(icon, typeof(object), null, System.Globalization.CultureInfo.InvariantCulture) is Avalonia.Media.Geometry data)
            menuItem.Icon = new Icon { Data = data, Size = 15 };
        if (item.Checked is { } isChecked)
        {
            menuItem.ToggleType = MenuItemToggleType.CheckBox;
            menuItem.IsChecked = isChecked;
        }
        if (item.Run is { } run)
            menuItem.Click += (_, _) => run().Forget("Doing something to mail");
        foreach (var child in item.Items)
            menuItem.Items.Add(Build(child));
        return menuItem;
    }

    private static KeyGesture? Gesture(string? text)
    {
        if (text is null)
            return null;
        try
        {
            return Here.Keys(text);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }
}
