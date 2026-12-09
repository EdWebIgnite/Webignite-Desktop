using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;

namespace Webignite.Desktop.Tests;

/// <summary>A key or a click in any of Ignis's windows counts as using it, for Your organisation's last used time.</summary>
public sealed class AppUseTests
{
    [Fact]
    public Task A_key_or_a_click_in_a_window_counts_as_using_Ignis() => Ui.Run(() =>
    {
        AppUse.Watch();
        var box = new TextBox();
        var window = new Window { Content = new StackPanel { Children = { box, new Button { Content = "Go" } } }, Width = 300, Height = 200 };
        window.Show();
        box.Focus();
        var before = AppUse.LastUsed;
        Thread.Sleep(20);
        window.KeyPressQwerty(PhysicalKey.A, RawInputModifiers.None);
        var afterKey = AppUse.LastUsed;
        Assert.NotNull(afterKey);
        Assert.True(before is null || afterKey > before, $"key: {before} -> {afterKey}");
        Thread.Sleep(20);
        window.MouseDown(new Avalonia.Point(20, 60), MouseButton.Left);
        window.MouseUp(new Avalonia.Point(20, 60), MouseButton.Left);
        var afterClick = AppUse.LastUsed;
        Assert.True(afterClick > afterKey, $"click: {afterKey} -> {afterClick}");
        Thread.Sleep(20);
        window.MouseDown(new Avalonia.Point(20, 60), MouseButton.Left);
        window.MouseUp(new Avalonia.Point(20, 60), MouseButton.Left);
        Assert.True(AppUse.LastUsed > afterClick, $"second click: {afterClick} -> {AppUse.LastUsed}");
        window.Close();
    });
}
