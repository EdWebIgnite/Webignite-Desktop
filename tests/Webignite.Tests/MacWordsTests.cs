using Webignite.Core.Mac;

namespace Webignite.Tests;

/// <summary>What the Mac app says where the Windows one names something of Windows'.</summary>
public sealed class MacWordsTests
{
    [Theory]
    [InlineData("Close tab (Ctrl+W)", "Close tab (Cmd+W)")]
    [InlineData("Ctrl+C, Ctrl+X, Ctrl+V", "Cmd+C, Cmd+X, Cmd+V")]
    [InlineData("Ctrl+T, Ctrl+W, Ctrl+Tab", "Cmd+T, Cmd+W, Ctrl+Tab")]
    [InlineData("Ctrl+Shift+Tab", "Ctrl+Shift+Tab")]
    [InlineData("Ctrl+Shift+T", "Cmd+Shift+T")]
    [InlineData("Ctrl+Shift+1 to 4", "Ctrl+Shift+1 to 4")]
    [InlineData("Ctrl+Shift+D3", "Ctrl+Shift+D3")]
    [InlineData("Ctrl+Shift+7", "Cmd+Shift+7")]
    [InlineData("Ctrl+1 to Ctrl+9", "Cmd+1 to Cmd+9")]
    [InlineData("Ctrl+D1", "Cmd+D1")]
    [InlineData("Ctrl+F1", "Ctrl+F1")]
    [InlineData("Ctrl+F", "Cmd+F")]
    [InlineData("Ctrl+Space", "Ctrl+Space")]
    [InlineData("Press Ctrl+Alt+N in any program.", "Press Ctrl+Option+N in any program.")]
    [InlineData("Back (Alt+Left)", "Back (Option+Left)")]
    [InlineData("HotKey=\"Alt+Left\" ToolTip.Tip=\"Back (Alt+Left)\"", "HotKey=\"Alt+Left\" ToolTip.Tip=\"Back (Option+Left)\"")]
    [InlineData("InputGesture=\"Alt+Enter\"", "InputGesture=\"Alt+Enter\"")]
    [InlineData("Alt+Left and Alt+Right and the mouse's side buttons do the same, and Esc", "The mouse's side buttons do the same, and Esc")]
    [InlineData("It is in the Recycle Bin.", "It is in the Bin.")]
    [InlineData("kept in Windows Credential Manager on this PC", "kept in the Mac's Keychain on this Mac")]
    [InlineData("restore on a new PC", "restore on a new computer")]
    [InlineData("the other PC", "the other PC")]
    [InlineData("Windows can't open the key that unlocks Ignis's data on this PC. That happens after a Windows password was reset, ",
        "The Mac can't open the key that unlocks Ignis's data on this Mac. That happens when Ignis's key in the Keychain was replaced, ")]
    [InlineData("{Binding ShowInExplorerCommand}", "{Binding ShowInExplorerCommand}")]
    public void Says_it_as_a_mac_does(string windows, string mac) => Assert.Equal(mac, MacWords.Say(windows));
}
