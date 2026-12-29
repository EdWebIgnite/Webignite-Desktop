using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop;

/// <summary>
/// The Ignis menu at the top of a Mac's screen. The Mac adds Hide and Quit under these itself; everything else in
/// the app is reached in its window, as on Windows.
/// </summary>
public static class MacMenu
{
    public static void Fill(Application app)
    {
        app.Name = "Ignis";
        var about = new NativeMenuItem("About Ignis");
        about.Click += (_, _) => Open("help");
        var settings = new NativeMenuItem("Settings…") { Gesture = new KeyGesture(Key.OemComma, KeyModifiers.Meta) };
        settings.Click += (_, _) => Open(null);
        NativeMenu.SetMenu(app, new NativeMenu { Items = { about, new NativeMenuItemSeparator(), settings } });
    }

    private static void Open(string? section)
    {
        if (App.Services is not { } services || Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime { MainWindow: { } window })
            return;
        Front.Bring(window);
        services.Go.Settings(section ?? "organisation");
    }
}
