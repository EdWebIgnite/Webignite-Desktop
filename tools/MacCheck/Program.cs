using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Themes.Fluent;
using Velopack;

[assembly: SupportedOSPlatform("macos")]

namespace MacCheck;

internal static class Program
{
    /// <summary>Where the self-check writes what it found, or null when a person is trying it.</summary>
    public static string? CheckInto { get; private set; }

    [STAThread]
    public static int Main(string[] args)
    {
        // An update being put in place comes through here first.
        VelopackApp.Build().Run();
        if (args is ["update", var feed, var said])
            return UpdateCheck.Run(feed, said);
        if (args is ["check", var folder, ..])
            CheckInto = folder;
        return AppBuilder.Configure<TrialApp>().UsePlatformDetect().WithInterFont().LogToTrace().StartWithClassicDesktopLifetime([]);
    }
}

internal sealed class TrialApp : Application
{
    public override void Initialize()
    {
        Name = "Ignis Mac check";
        Styles.Add(new FluentTheme());
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var window = new TrialWindow();
            desktop.MainWindow = window;
            desktop.ShutdownMode = ShutdownMode.OnMainWindowClose;
            if (Program.CheckInto is { } folder)
                window.Opened += async (_, _) => desktop.Shutdown(await SelfCheck.RunAsync(window, folder));
        }
        base.OnFrameworkInitializationCompleted();
    }
}
