using Webignite.Core.Mac;

namespace Webignite.Tests;

public sealed class MacKeysTests
{
    [Fact]
    public void Copy_and_paste_work_in_a_page_and_plain_typing_is_left_alone()
    {
        Assert.Equal("copy:", MacKeys.Edit("C", command: true, commandShift: false));
        Assert.Equal("redo:", MacKeys.Edit("Z", command: false, commandShift: true));
        Assert.Null(MacKeys.Edit("C", command: false, commandShift: false));
    }

    [Fact]
    public void The_browsers_shortcuts_reach_its_window()
    {
        Assert.Equal("Ctrl+W", MacKeys.Window("W", command: true, commandShift: false, control: false, controlShift: false));
        Assert.Equal("Ctrl+Shift+T", MacKeys.Window("T", command: false, commandShift: true, control: false, controlShift: false));
        Assert.Equal("Ctrl+Tab", MacKeys.Window("Tab", command: false, commandShift: false, control: true, controlShift: false));
        Assert.Null(MacKeys.Window("W", command: false, commandShift: false, control: true, controlShift: false));
    }

    [Theory]
    [InlineData("N", 45u)]
    [InlineData("T", 17u)]
    [InlineData("M", 46u)]
    [InlineData("0", 29u)]
    [InlineData("F1", 122u)]
    [InlineData("F20", 90u)]
    [InlineData("F24", null)]
    [InlineData("PrintScreen", null)]
    public void A_key_has_the_number_the_mac_gives_it(string key, uint? code) => Assert.Equal(code, MacKeys.Code(key));

    [Fact]
    public void Every_letter_and_digit_has_its_own_number()
    {
        var codes = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789".Select(c => MacKeys.Code(c.ToString())).ToList();
        Assert.DoesNotContain(null, codes);
        Assert.Equal(36, codes.Distinct().Count());
    }

    [Fact]
    public void Alt_is_option_and_the_windows_key_is_command()
    {
        Assert.Equal(0x1000u | 0x800u, MacKeys.Held(Webignite.Core.Tools.Hotkey.Parse("Ctrl+Alt+N").Hotkey!));
        Assert.Equal(0x100u | 0x200u, MacKeys.Held(Webignite.Core.Tools.Hotkey.Parse("Shift+Win+N").Hotkey!));
        Assert.Equal("Ctrl+Option+N", MacWords.Keys("Ctrl+Alt+N"));
        Assert.Equal("Shift+Cmd+N", MacWords.Keys("Shift+Win+N"));
    }

    [Fact]
    public void Keys_of_a_tool_a_mac_doesnt_have_are_free_there()
    {
        var shots = new Webignite.Core.Tools.ScreenshotSettings();
        var keys = Webignite.Core.Tools.Hotkey.Parse(shots.Shortcut).Hotkey!;
        var here = Webignite.Core.Tools.GlobalShortcuts.All.Where(s => s.Shortcut is Webignite.Core.Tools.GlobalShortcut.QuickNote or Webignite.Core.Tools.GlobalShortcut.Snippets).ToList();
        Assert.Equal(Webignite.Core.Tools.GlobalShortcut.Screenshot, Webignite.Core.Tools.GlobalShortcuts.TakenBy(keys, shots, "Ctrl+Alt+N", Webignite.Core.Tools.GlobalShortcut.Snippets));
        Assert.Null(Webignite.Core.Tools.GlobalShortcuts.TakenBy(keys, shots, "Ctrl+Alt+N", Webignite.Core.Tools.GlobalShortcut.Snippets, here));
    }
}
