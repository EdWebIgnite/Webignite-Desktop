using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;

namespace Webignite.Desktop.Views;

/// <summary>
/// The small pop-up for New shop name…: a box with the name to give the shop (the spend's cleaned text to start
/// from) and Add. Enter adds, Esc or a click away gives null.
/// </summary>
public static class ShopNameFlyout
{
    public static Task<string?> Ask(Control at, string start)
    {
        var done = new TaskCompletionSource<string?>();
        var flyout = new Flyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
        flyout.Content = Build(start, name =>
        {
            done.TrySetResult(name);
            flyout.Hide();
        });
        flyout.Closed += (_, _) => done.TrySetResult(null);
        flyout.ShowAt(at);
        return done.Task;
    }

    /// <summary>What the pop-up shows. Also for the screenshot tool, which can't draw pop-ups.</summary>
    public static Control Build(string start, Action<string?> finish)
    {
        var box = new TextBox { Text = start, Width = 240, PlaceholderText = "The shop's name, e.g. Pret A Manger" };
        var add = new Button { Content = "Add", Classes = { "primary" } };
        add.Click += (_, _) => finish(box.Text?.Trim() is { Length: > 0 } name ? name : null);
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                finish(box.Text?.Trim() is { Length: > 0 } name ? name : null);
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                finish(null);
                e.Handled = true;
            }
        };
        box.AttachedToVisualTree += (_, _) =>
        {
            box.Focus();
            box.SelectAll();
        };
        var label = new TextBlock { Text = "New shop name", Classes = { "label" } };
        var tip = new TextBlock { Text = "This spend's text becomes one of its spellings.", Classes = { "muted" }, TextWrapping = Avalonia.Media.TextWrapping.Wrap, MaxWidth = 300 };
        tip.Bind(TextBlock.FontSizeProperty, tip.GetResourceObservable("Text12"));
        return new StackPanel
        {
            Spacing = 8,
            Margin = new Avalonia.Thickness(4),
            Children = { label, new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { box, add } }, tip },
        };
    }
}
