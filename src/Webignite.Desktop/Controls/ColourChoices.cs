using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Webignite.Core.Layout;

namespace Webignite.Desktop.Controls;

/// <summary>
/// What a <see cref="ColourButton"/> opens: the picker straight away, and under it one small row of the person's own
/// colours (one click picks one) with "Save colour" to keep the one in the picker. The presets are only the starting
/// colours things are given; they aren't laid out as dots, which took room. Made when the button opens and let go
/// when it closes.
/// </summary>
public sealed class ColourChoices : UserControl
{
    private readonly ColourButton button;
    private readonly WrapPanel dots = new() { ItemSpacing = 4, LineSpacing = 4, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock mineLabel = new() { Text = "Your colours", VerticalAlignment = VerticalAlignment.Center };
    private readonly Button add = new() { Content = "Save colour" };
    private readonly TextBlock added = new() { Text = "Saved", VerticalAlignment = VerticalAlignment.Center };

    public ColourChoices(ColourButton button)
    {
        this.button = button;
        Classes.Add("colourchoices");
        Width = SimpleColourPicker.Wide;
        mineLabel.Classes.Add("muted");
        add.Classes.Add("link");
        add.HorizontalAlignment = HorizontalAlignment.Left;
        add.Click += (_, _) => AddMine();
        added.Classes.Add("muted");
        ToolTip.SetTip(add, "Keep this colour in your colours, offered everywhere a colour is picked, on both PCs");
        Avalonia.Automation.AutomationProperties.SetName(dots, "Your colours");
        var picker = button.Picture();
        picker.Picked += (_, _) => ShowAdd();
        var row = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(add, Dock.Right);
        DockPanel.SetDock(added, Dock.Right);
        DockPanel.SetDock(mineLabel, Dock.Left);
        mineLabel.Margin = new Thickness(0, 0, 8, 0);
        row.Children.Add(add);
        row.Children.Add(added);
        row.Children.Add(mineLabel);
        row.Children.Add(dots);
        Content = new StackPanel { Spacing = 8, Children = { picker, row } };
        ShowDots();
        ShowAdd();
    }

    /// <summary>The dots as shown, for tests and the screenshot tool.</summary>
    public IReadOnlyList<Button> Dots => [.. dots.Children.OfType<Button>()];

    /// <summary>The picker always shows first now.</summary>
    public bool ShowsPicker => true;

    private static ColourLibrarySettings Library => App.Services?.Settings.ColourLibrary ?? new ColourLibrarySettings();

    private static bool InList(string colour) => ColourLibrary.Hex(colour) is { } hex && ColourLibrary.All(Library).Any(c => c.Hex == hex);

    private void ShowDots()
    {
        dots.Children.Clear();
        var now = ColourLibrary.Hex(button.Kept);
        var mine = ColourLibrary.All(Library).Where(c => !ColourLibrary.IsPreset(c.Hex)).ToList();
        mineLabel.IsVisible = mine.Count > 0;
        foreach (var colour in mine)
        {
            var rgb = Webignite.Core.Tools.Colours.Parse(colour.Hex)!.Value;
            var dot = new Button { Tag = colour.Hex, Content = new ColourSwatch { Colour = Color.FromRgb(rgb.R, rgb.G, rgb.B), Width = 16, Height = 16, Corner = 8 } };
            dot.Classes.Add("pickerdot");
            dot.Classes.Set("on", colour.Hex == now);
            ToolTip.SetTip(dot, colour.Name);
            Avalonia.Automation.AutomationProperties.SetName(dot, colour.Name);
            dot.Click += (_, _) => Pick(colour.Hex);
            dots.Children.Add(dot);
        }
    }

    /// <summary>Picks a colour from the list and closes, as one click on a dot does.</summary>
    public void Pick(string hex)
    {
        var rgb = Webignite.Core.Tools.Colours.Parse(hex)!.Value;
        button.SetCurrentValue(ColourButton.ColourProperty, Color.FromRgb(rgb.R, rgb.G, rgb.B));
        button.Close();
    }

    private void ShowAdd()
    {
        var mine = InList(button.Kept);
        add.IsVisible = !mine && App.Services is not null && ColourLibrary.Hex(button.Kept) is not null;
        added.IsVisible = mine;
    }

    /// <summary>Adds the colour in the picker to the person's own, as "Add to my colours" does.</summary>
    public void AddMine()
    {
        if (App.Services is { } services && MyColours.Add(services, button.Kept, ShowDots))
            ShowAdd();
    }
}
