using System.Runtime.InteropServices;
using Avalonia;
using Velopack;
using Webignite.Data;

namespace Webignite.Desktop;

internal sealed class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // Lets the installer and updater do their part (shortcuts, clean upgrades) before the window opens. After an
        // update, Ignis pinned to the taskbar is given the new version's icon (Windows would keep the old one).
        var velopack = VelopackApp.Build();
        if (OperatingSystem.IsWindows())
            velopack = velopack.OnAfterUpdateFastCallback(_ =>
            {
                if (OperatingSystem.IsWindows() && Environment.ProcessPath is { } exe && Path.GetDirectoryName(Path.GetDirectoryName(exe)) is { } root)
                    TaskbarPin.Refresh(root, exe);
            });
        velopack.Run();
        // The demo walkthrough is a copy of its own, beside the one running, on a throwaway demo.
        App.StartWalkthrough = args.Contains(App.WalkthroughSwitch, StringComparer.OrdinalIgnoreCase);
        // A second start hands over to the copy already running (and what it was asked to open) and stops here.
        if (AssistantSetup.CanRunPrograms && !App.StartWalkthrough && !SingleCopy.Claim(args))
            return;
        App.CleanTour = args.Contains("--clean", StringComparer.OrdinalIgnoreCase);
        App.StartPicture = Webignite.Core.Files.PictureAssociation.PictureFrom(args, File.Exists);
        WatchForCrashes();
        try
        {
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        catch (Exception e)
        {
            ReportCrash("Ignis stopped", e);
            throw;
        }
    }

    // Also used by the visual designer.
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
#if DEBUG
            .WithDeveloperTools()
#endif
            .WithInterFont()
            .LogToTrace()
            .AfterSetup(_ => Avalonia.Logging.Logger.Sink = new AvaloniaLog(Avalonia.Logging.Logger.Sink));

    /// <summary>
    /// Anything that would otherwise close the app without a word is written to the log, and the person is told
    /// where to look. Background tasks nobody awaited are logged too, so a failed check leaves a trace. Errors on
    /// the screen's thread don't close the app at all: see <see cref="Background.CatchUnhandled"/>.
    /// </summary>
    private static void WatchForCrashes()
    {
        AppLog.Trim(DateTimeOffset.Now);
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception error)
                ReportCrash("Ignis stopped", error);
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            AppLog.Write("A background task failed and nobody was waiting for it", e.Exception);
            e.SetObserved();
        };
        // An error on the screen's thread (a button, a timer, a handler) is logged and shown, and the app carries on.
        // Only an error outside it, or before the window exists, still closes the app with the message below.
        Background.CatchUnhandled();
    }

    private static bool crashReported;

    private static void ReportCrash(string what, Exception error)
    {
        if (crashReported)
            return;
        crashReported = true;
        AppLog.Write(what, error);
        var text = $"Something went wrong and Ignis has to close.\n\nWhat happened is written in\n{AppLog.CurrentFile(DateTimeOffset.Now)}\n\n{error.GetType().Name}: {error.Message}";
        if (OperatingSystem.IsWindows() && MessageBoxW(IntPtr.Zero, text, "Ignis", 0x10 /* MB_ICONERROR */) == 0)
            AppLog.Write("The crash message couldn't be shown", error);
        if (OperatingSystem.IsMacOS())
            Files.MacDesk.Alert("Ignis has to close", text);
    }

    /// <summary>Something to know before there is a window to say it in.</summary>
    internal static void Tell(string text)
    {
        AppLog.Write(text);
        if (OperatingSystem.IsWindows() && MessageBoxW(IntPtr.Zero, text, "Ignis", 0x40 /* MB_ICONINFORMATION */) == 0)
            AppLog.Write("That message couldn't be shown");
        if (OperatingSystem.IsMacOS())
            Files.MacDesk.Alert("Ignis", text);
    }

    /// <summary>
    /// Asked when the data on this PC can't be unlocked: start empty, with the old data kept, so a backup can be restored
    /// from Settings? False leaves everything as it is, and Ignis closes saying why.
    /// </summary>
    internal static bool AskToStartEmpty(DataLockedException error)
    {
        AppLog.Write("The data couldn't be opened", error);
        var text = error.Message + "\n\nStart Ignis empty now, so you can restore a backup? Then open Settings, Backups and pick Restore a backup.\n\n"
            + "What is on this PC isn't deleted: it is moved to a folder of its own in\n" + DataPaths.Root();
        if (OperatingSystem.IsMacOS())
            return Files.MacDesk.Ask("Ignis can't open its data", text, yes: "Start empty", no: "Close Ignis");
        return OperatingSystem.IsWindows() && MessageBoxW(IntPtr.Zero, text, "Ignis", 0x34 /* MB_YESNO | MB_ICONWARNING */) == 6 /* IDYES */;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBoxW(IntPtr owner, string text, string caption, uint type);
}
