using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Controls.Presenters;
using EmojiList = Webignite.Core.Writing.EmojiList;

namespace Webignite.Desktop.Controls;

/// <summary>
/// The standard emoji to pick from (<see cref="EmojiList"/>): a search box, a tab per group with Lately first, and the
/// group's emoji below. Only the group on show is made, so it opens quickly. A click raises <see cref="Picked"/>.
/// </summary>
public sealed class EmojiPicker : UserControl
{
    private const int Lately = -1;
    private readonly TextBox search;
    private readonly WrapPanel grid;
    private readonly ScrollViewer scroller;
    private readonly TextBlock heading;
    private readonly List<Button> tabs = [];
    private readonly Func<IReadOnlyList<string>> recent;
    private int group = Lately;

    public EmojiPicker(Func<IReadOnlyList<string>> recent)
    {
        this.recent = recent;
        Width = 352;
        // Emoji sit loose, lit up only under the pointer and on the group showing.
        Styles.Add(new Style(x => x.OfType<Button>().Class("emoji"))
        {
            Setters =
            {
                new Setter(Button.BackgroundProperty, Brushes.Transparent),
                new Setter(Button.BorderThicknessProperty, new Thickness(0)),
                new Setter(Button.CornerRadiusProperty, new CornerRadius(6)),
            },
        });
        Styles.Add(new Style(x => x.OfType<Button>().Class("emoji").Class("on"))
        {
            Setters = { new Setter(Button.BackgroundProperty, new DynamicResourceExtension("Surface2")) },
        });
        Styles.Add(new Style(x => x.OfType<Button>().Class("emoji").Class(":pointerover").Template().OfType<ContentPresenter>().Name("PART_ContentPresenter"))
        {
            Setters = { new Setter(ContentPresenter.BackgroundProperty, new DynamicResourceExtension("Surface2")) },
        });
        search = new TextBox { PlaceholderText = "Search emoji", Margin = new Thickness(0, 0, 0, 6) };
        search.TextChanged += (_, _) => Show();
        var tabRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, Margin = new Thickness(0, 0, 0, 4) };
        tabRow.Children.Add(Tab(Lately, "🕘", "Used lately"));
        foreach (var g in EmojiList.Groups)
            tabRow.Children.Add(Tab(g.Id, g.Tab, g.Name));
        heading = new TextBlock { Classes = { "muted" }, Margin = new Thickness(2, 2, 0, 4) };
        heading.Bind(TextBlock.FontSizeProperty, heading.GetResourceObservable("Text12"));
        grid = new WrapPanel();
        scroller = new ScrollViewer { Height = 248, Content = grid, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        var panel = new DockPanel();
        DockPanel.SetDock(search, Dock.Top);
        DockPanel.SetDock(tabRow, Dock.Top);
        DockPanel.SetDock(heading, Dock.Top);
        panel.Children.Add(search);
        panel.Children.Add(tabRow);
        panel.Children.Add(heading);
        panel.Children.Add(scroller);
        Content = panel;
        Show();
    }

    /// <summary>An emoji was clicked.</summary>
    public event Action<string>? Picked;

    /// <summary>Ready to search as soon as it opens.</summary>
    public void FocusSearch() => search.Focus();

    private Button Tab(int id, string emoji, string name)
    {
        var tab = new Button
        {
            Classes = { "emoji" }, Content = new TextBlock { Text = emoji, FontSize = 16, FontFamily = EmojiFont }, Padding = new Thickness(5, 2), Tag = id,
        };
        ToolTip.SetTip(tab, name);
        tab.Click += (_, _) =>
        {
            group = id;
            search.Text = "";
            Show();
            scroller.Offset = default;
        };
        tabs.Add(tab);
        return tab;
    }

    private void Show()
    {
        var typed = search.Text?.Trim() ?? "";
        IEnumerable<(string Text, string Name)> shown;
        if (typed.Length > 0)
        {
            var found = EmojiList.Find(typed);
            heading.Text = found.Count == 0 ? "No emoji go by that name." : "Found";
            shown = found.Select(e => (e.Text, e.Name));
        }
        else if (group == Lately)
        {
            heading.Text = "Used lately";
            var names = EmojiList.All.GroupBy(e => e.Text).ToDictionary(g => g.Key, g => g.First().Name);
            shown = recent().Select(e => (e, names.GetValueOrDefault(e, "")));
        }
        else
        {
            heading.Text = EmojiList.Groups.First(g => g.Id == group).Name;
            shown = EmojiList.InGroup(group).Select(e => (e.Text, e.Name));
        }
        foreach (var tab in tabs)
            tab.Classes.Set("on", typed.Length == 0 && (int)tab.Tag! == group);
        grid.Children.Clear();
        foreach (var (text, name) in shown)
        {
            var button = new Button
            {
                Classes = { "emoji" }, Width = 38, Height = 38, Padding = new Thickness(0),
                HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
                Content = new TextBlock { Text = text, FontSize = 22, FontFamily = EmojiFont },
            };
            if (name.Length > 0)
                ToolTip.SetTip(button, name);
            button.Click += (_, _) => Picked?.Invoke(text);
            grid.Children.Add(button);
        }
    }

    // Windows' colour emoji first; the font the app uses otherwise has none.
    private static readonly FontFamily EmojiFont = new("Segoe UI Emoji, Noto Color Emoji, $Default");
}
