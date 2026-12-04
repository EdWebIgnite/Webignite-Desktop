using Webignite.Desktop;

namespace Webignite.Desktop.Tests;

/// <summary>After an update only Ignis's own taskbar pin is given the new icon.</summary>
public sealed class TaskbarPinTests
{
    private const string Root = @"C:\Users\Eddie\AppData\Local\WebigniteDesktop";

    [Theory]
    [InlineData(@"C:\Users\Eddie\AppData\Local\WebigniteDesktop\Webignite.exe")]
    [InlineData(@"C:\Users\Eddie\AppData\Local\WebigniteDesktop\current\Webignite.exe")]
    [InlineData(@"c:\users\eddie\appdata\local\webignitedesktop\CURRENT\webignite.EXE")]
    public void Ignis_in_this_install_is_ours(string target) =>
        Assert.True(TaskbarPin.IsOurs(target, Root + @"\", "Webignite.exe"));

    [Theory]
    [InlineData(@"C:\Program Files\Microsoft Office\root\Office16\OUTLOOK.EXE")]
    [InlineData(@"C:\Users\Eddie\AppData\Local\WebigniteDesktop\current\Update.exe")]
    [InlineData(@"C:\Users\Eddie\Downloads\Webignite.exe")]
    [InlineData(@"C:\Users\Eddie\AppData\Local\WebigniteDesktopOld\current\Webignite.exe")]
    [InlineData("")]
    [InlineData(null)]
    public void Anything_else_is_left_alone(string? target) =>
        Assert.False(TaskbarPin.IsOurs(target, Root, "Webignite.exe"));
}
