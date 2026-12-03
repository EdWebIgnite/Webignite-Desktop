using Webignite.Core.Tools;

namespace Webignite.Tests;

public class ScreenRulerTests
{
    private const uint White = 0xFFFFFFFF;
    private const uint Black = 0xFF000000;
    private const uint Orange = 0xFFE8590C;

    [Fact]
    public void Pointing_at_a_gap_measures_from_one_edge_to_the_other()
    {
        uint[] line = [Black, Black, White, White, White, White, Orange, Orange];
        Assert.Equal(new PixelRun(2, 5), ScreenRuler.Reach(line, 3));
        Assert.Equal(4, ScreenRuler.Reach(line, 3).Length);
        Assert.Equal(new PixelRun(0, 1), ScreenRuler.Reach(line, 0));
        Assert.Equal(new PixelRun(6, 7), ScreenRuler.Reach(line, 7));
    }

    [Fact]
    public void A_stretch_runs_to_the_edge_of_the_screen_when_nothing_stops_it()
    {
        uint[] line = [White, White, White];
        Assert.Equal(new PixelRun(0, 2), ScreenRuler.Reach(line, 1));
        Assert.Equal(new PixelRun(0, 2), ScreenRuler.Reach(line, 99));
        Assert.Equal(new PixelRun(0, 0), ScreenRuler.Reach([], 0));
    }

    [Fact]
    public void A_slightly_different_shade_is_the_same_stretch_and_a_clearly_different_one_ends_it()
    {
        // The smoothing at the edge of a letter drifts a little; a border doesn't.
        uint[] line = [0xFFFFFFFF, 0xFFFAFAFA, 0xFFF8F8F8, 0xFFE0E0E0, 0xFFFFFFFF];
        Assert.Equal(new PixelRun(0, 2), ScreenRuler.Reach(line, 0));
        // The see-through byte at the top is ignored.
        Assert.Equal(new PixelRun(0, 1), ScreenRuler.Reach([0xFFFFFFFF, 0x00FFFFFF, 0xFF000000], 0));
    }

    [Fact]
    public void A_box_is_the_same_whichever_way_it_was_dragged()
    {
        Assert.Equal((100, 100, new Measured(201, 121)), ScreenRuler.Box(100, 100, 300, 220));
        Assert.Equal((100, 100, new Measured(201, 121)), ScreenRuler.Box(300, 220, 100, 100));
        Assert.Equal((5, 5, new Measured(1, 1)), ScreenRuler.Box(5, 5, 5, 5));
    }

    [Fact]
    public void The_size_is_said_in_pixels_and_at_100_percent_on_an_enlarged_screen()
    {
        Assert.Equal("480 × 270", ScreenRuler.Plain(new Measured(480, 270)));
        Assert.Equal("480 × 270 px", ScreenRuler.Words(new Measured(480, 270), 1));
        Assert.Equal("480 × 270 px (320 × 180 at 100%)", ScreenRuler.Words(new Measured(480, 270), 1.5));
        Assert.Equal("480 × 270 px (384 × 216 at 100%)", ScreenRuler.Words(new Measured(480, 270), 1.25));
    }

    [Fact]
    public void A_width_or_a_height_can_be_measured_on_its_own()
    {
        Assert.Equal(new Measured(480, 0), ScreenRuler.In(RulerMode.Width, new Measured(480, 270)));
        Assert.Equal(new Measured(0, 270), ScreenRuler.In(RulerMode.Height, new Measured(480, 270)));
        Assert.Equal("480", ScreenRuler.Plain(new Measured(480, 0)));
        Assert.Equal("480 px wide", ScreenRuler.Words(new Measured(480, 0), 1));
        Assert.Equal("270 px high (180 at 100%)", ScreenRuler.Words(new Measured(0, 270), 1.5));
    }

    [Fact]
    public void Point_to_point_keeps_only_the_way_being_measured()
    {
        // In Width mode the two points can be at different heights: only the distance across counts.
        Assert.Equal(new Measured(201, 0), ScreenRuler.Between(100, 40, 300, 90, RulerMode.Width));
        Assert.Equal(new Measured(0, 51), ScreenRuler.Between(100, 40, 300, 90, RulerMode.Height));
        Assert.Equal(new Measured(201, 51), ScreenRuler.Between(300, 90, 100, 40, RulerMode.Both));
        Assert.Equal(5, ScreenRuler.Straight(0, 0, 3, 4));
    }

    [Fact]
    public void A_straight_line_stays_dead_level_or_plumb_when_the_hand_drifts()
    {
        // Both ways allowed: the way moved further wins, so a two pixel wobble down still measures only across.
        Assert.Equal(new Measured(301, 0), ScreenRuler.Line(100, 300, 400, 302, RulerLine.Straight, RulerMode.Both));
        Assert.Equal(new Measured(0, 201), ScreenRuler.Line(50, 100, 47, 300, RulerLine.Straight, RulerMode.Both));
        // A mode set by hand wins over the way moved.
        Assert.Equal(new Measured(0, 3), ScreenRuler.Line(100, 300, 400, 302, RulerLine.Straight, RulerMode.Height));
        Assert.Equal("301 px wide", ScreenRuler.Words(ScreenRuler.Line(100, 300, 400, 302, RulerLine.Straight, RulerMode.Both), 1));
    }

    [Fact]
    public void A_diagonal_line_measures_its_own_length_and_ignores_the_mode()
    {
        var line = ScreenRuler.Line(0, 0, 30, 40, RulerLine.Diagonal, RulerMode.Width);
        Assert.Equal(51, line.Diagonal);
        Assert.Equal(new Measured(31, 41) { Diagonal = 51 }, line);
        Assert.Equal("51", ScreenRuler.Plain(line));
        Assert.Equal("51 px diagonal", ScreenRuler.Words(line, 1));
        Assert.Equal("51 px diagonal (34 at 100%)", ScreenRuler.Words(line, 1.5));
        // Laid flat, a diagonal is as long as the straight line between the same points.
        Assert.Equal(301, ScreenRuler.Line(100, 300, 400, 300, RulerLine.Diagonal, RulerMode.Both).Diagonal);
    }

    [Fact]
    public void The_colour_under_the_pointer_reads_as_a_code_and_tab_goes_round_the_modes()
    {
        Assert.Equal("#E8590C", ScreenRuler.Hex(Orange));
        Assert.Equal(RulerMode.Width, ScreenRuler.Next(RulerMode.Both));
        Assert.Equal(RulerMode.Height, ScreenRuler.Next(RulerMode.Width));
        Assert.Equal(RulerMode.Both, ScreenRuler.Next(RulerMode.Height));
    }

    [Fact]
    public void The_rulers_shortcut_cant_take_another_shortcuts_keys()
    {
        var shots = new ScreenshotSettings();
        Assert.Equal("Ctrl+Alt+M", shots.RulerShortcut);
        var (colour, _) = Hotkey.Parse(shots.ColourShortcut);
        Assert.Equal(GlobalShortcut.ColourPicker, GlobalShortcuts.TakenBy(colour!, shots, "Ctrl+Alt+N", GlobalShortcut.Ruler));
        var (ruler, _) = Hotkey.Parse(shots.RulerShortcut);
        Assert.Equal(GlobalShortcut.Ruler, GlobalShortcuts.TakenBy(ruler!, shots, "Ctrl+Alt+N", GlobalShortcut.Screenshot));
        Assert.Null(GlobalShortcuts.TakenBy(ruler!, shots, "Ctrl+Alt+N", GlobalShortcut.Ruler));
        Assert.Equal("That's the screen ruler shortcut already. Pick other keys for screenshots.", GlobalShortcuts.Clash(GlobalShortcut.Ruler, GlobalShortcut.Screenshot));
    }
}
