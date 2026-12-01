using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Webignite.Desktop.Controls;

namespace Webignite.Desktop.Tests;

/// <summary>The colour picker: dragging, arrow keys and typing all move the colour, and say when it is picked.</summary>
public sealed class ColourPickerTests
{
    private static readonly Color Teal = Color.FromRgb(0x39, 0xC4, 0xBB);

    private static (Window Window, SimpleColourPicker Picker) Shown(SimpleColourPicker picker)
    {
        var window = new Window { Width = 400, Height = 520, Content = picker };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, picker);
    }

    private static Point On(Control part, Window window, double x, double y) =>
        part.TranslatePoint(new Point(x * part.Bounds.Width, y * part.Bounds.Height), window)!.Value;

    private static void Press(Control on, Key key, bool down, KeyModifiers modifiers = KeyModifiers.None) =>
        on.RaiseEvent(new KeyEventArgs { RoutedEvent = down ? InputElement.KeyDownEvent : InputElement.KeyUpEvent, Key = key, KeyModifiers = modifiers, Source = on });

    [Fact]
    public Task Dragging_on_the_square_tries_colours_and_letting_go_picks_one() => Ui.Run(() =>
    {
        var (window, picker) = Shown(new SimpleColourPicker { Colour = Teal });
        var picks = new List<(Color Colour, bool Done)>();
        picker.Picked += (colour, done) => picks.Add((colour, done));

        window.MouseDown(On(picker.Square, window, 0.02, 0.02), MouseButton.Left);
        window.MouseMove(On(picker.Square, window, 0.5, 0.5));
        Assert.All(picks, p => Assert.False(p.Done));
        window.MouseUp(On(picker.Square, window, 1, 0), MouseButton.Left);
        Dispatcher.UIThread.RunJobs();

        Assert.True(picks.Count >= 2);
        Assert.True(picks[^1].Done);
        // Top right is the hue itself at full strength: teal's hue, as bright and strong as it goes.
        var c = picker.Colour;
        Assert.Equal(255, Math.Max(c.R, Math.Max(c.G, c.B)));
        Assert.Equal(0, Math.Min(c.R, Math.Min(c.G, c.B)));
        Assert.Equal(picks[^1].Colour, c);
        Assert.Equal(Webignite.Core.Tools.ColourCodes.Write(new(c.R, c.G, c.B, c.A), Webignite.Core.Tools.ColourFormat.Hex, alpha: true), picker.CodeBox.Text);
        window.Close();
    });

    [Fact]
    public Task Arrow_keys_move_the_markers_and_letting_the_key_go_picks() => Ui.Run(() =>
    {
        var (window, picker) = Shown(new SimpleColourPicker { Colour = Color.FromRgb(128, 64, 64) });
        var picks = new List<bool>();
        picker.Picked += (_, done) => picks.Add(done);
        var was = picker.Square.Brightness;

        Press(picker.Square, Key.Up, down: true);
        Press(picker.Square, Key.Up, down: true, KeyModifiers.Shift);
        Assert.Equal(was + 0.11, picker.Square.Brightness, 3);
        Assert.Equal([false, false], picks);
        Press(picker.Square, Key.Up, down: false);
        Assert.True(picks[^1]);

        var hue = picker.HueBar.Hue;
        Press(picker.HueBar, Key.Right, down: true);
        Assert.Equal(hue + 1, picker.HueBar.Hue, 3);
        Press(picker.AlphaBar, Key.Left, down: true, KeyModifiers.Shift);
        Assert.Equal(0.9, picker.AlphaBar.Alpha, 3);
        Assert.Equal(230, picker.Colour.A);
        Assert.Equal("90", picker.OpacityBox.Text);
        window.Close();
    });

    [Fact]
    public Task Typing_a_code_moves_the_square_and_the_bars_and_a_wrong_one_is_put_back() => Ui.Run(() =>
    {
        var (window, picker) = Shown(new SimpleColourPicker { Colour = Teal });
        var done = 0;
        picker.Picked += (_, d) => done += d ? 1 : 0;

        picker.CodeBox.Text = "#FF0000";
        picker.TakeCode();
        Assert.Equal(Color.FromRgb(255, 0, 0), picker.Colour);
        Assert.Equal(0, picker.HueBar.Hue, 3);
        Assert.Equal(1, picker.Square.Saturation, 3);
        Assert.Equal(1, picker.Square.Brightness, 3);
        Assert.Equal(1, done);
        Assert.Equal(new Point(picker.Square.Bounds.Width, 0), picker.Square.Marker);

        picker.Format = Webignite.Core.Tools.ColourFormat.Rgb;
        Assert.Equal("255, 0, 0", picker.CodeBox.Text);
        picker.CodeBox.Text = "0, 0, 255";
        picker.TakeCode();
        Assert.Equal(Color.FromRgb(0, 0, 255), picker.Colour);

        picker.CodeBox.Text = "not a colour";
        picker.TakeCode();
        Assert.Equal("0, 0, 255", picker.CodeBox.Text);
        Assert.Equal(2, done);
        window.Close();
    });

    [Fact]
    public Task Without_transparency_the_colour_is_solid_and_the_bar_and_percent_are_hidden() => Ui.Run(() =>
    {
        var (window, picker) = Shown(new SimpleColourPicker { ShowAlpha = false, Colour = Color.FromArgb(80, 10, 20, 30) });
        Assert.Equal(255, picker.Colour.A);
        Assert.False(picker.AlphaBar.IsVisible);
        Assert.False(picker.OpacityBox.IsVisible);
        Assert.Equal("0A141E", picker.CodeBox.Text);
        window.Close();
    });

    [Fact]
    public Task The_hue_stays_put_when_the_colour_is_dragged_to_black() => Ui.Run(() =>
    {
        var (window, picker) = Shown(new SimpleColourPicker { Colour = Teal });
        var hue = picker.HueBar.Hue;
        window.MouseDown(On(picker.Square, window, 0.5, 0.999), MouseButton.Left);
        window.MouseUp(On(picker.Square, window, 0.5, 0.999), MouseButton.Left);
        Assert.Equal(Color.FromRgb(0, 0, 0), picker.Colour);
        Assert.Equal(hue, picker.HueBar.Hue, 3);
        window.Close();
    });

    [Fact]
    public Task Pastel_keeps_the_square_to_soft_colours_and_a_recent_colour_is_picked_with_a_click() => Ui.Run(() =>
    {
        var red = Color.FromRgb(0xE0, 0x31, 0x31);
        var (window, picker) = Shown(new SimpleColourPicker { ShowAlpha = false, ShowPastel = true, Colour = Teal, Recent = [red, Teal] });
        picker.Pastel = true;
        Assert.True(picker.Square.Pastel);
        var soft = Webignite.Core.Tools.ColourCodes.ToHsv(new(picker.Colour.R, picker.Colour.G, picker.Colour.B));
        Assert.True(soft.S <= Webignite.Core.Tools.ColourCodes.PastelMostStrength + 0.01 && soft.V >= Webignite.Core.Tools.ColourCodes.PastelLeastBrightness - 0.01);

        var picked = new List<(Color, bool)>();
        picker.Picked += (c, d) => picked.Add((c, d));
        var dot = window.GetVisualDescendantsOf<Button>().First(b => b.Classes.Contains("pickerdot"));
        dot.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.Equal((red, true), picked.Single());
        Assert.Equal(red, picker.Colour);
        window.Close();
    });

    [Fact]
    public Task The_colour_button_shows_the_code_starts_from_a_category_name_and_hands_back_the_kept_colour() => Ui.Run(() =>
    {
        string? kept = null;
        var button = new ColourButton { ShowAlpha = false, MarkOwn = true, PickCommand = new CommunityToolkit.Mvvm.Input.RelayCommand<string>(k => kept = k) };
        var window = new Window { Content = button };
        window.Show();
        button.Code = "#39C5BB";
        Assert.Equal(Color.FromRgb(0x39, 0xC5, 0xBB), button.Colour);
        Assert.Contains("chosen", button.Classes);
        Assert.Equal("#39C5BB", button.Kept);

        // A category's name starts from the palette's colour for it, and isn't a colour of its own.
        button.Code = "blue";
        Assert.DoesNotContain("chosen", button.Classes);
        Assert.NotEqual(Color.FromRgb(0x39, 0xC5, 0xBB), button.Colour);

        var picker = button.Picture();
        picker.CodeBox.Text = "123456";
        picker.TakeCode();
        Assert.Equal(Color.FromRgb(0x12, 0x34, 0x56), button.Colour);
        Assert.Null(kept); // handed back when the picker closes, not while it moves
        window.Close();
    });
}

internal static class Visuals
{
    public static IEnumerable<T> GetVisualDescendantsOf<T>(this Visual root) => Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(root).OfType<T>();
}
