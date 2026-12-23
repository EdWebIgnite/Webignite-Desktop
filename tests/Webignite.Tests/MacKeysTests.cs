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
}
