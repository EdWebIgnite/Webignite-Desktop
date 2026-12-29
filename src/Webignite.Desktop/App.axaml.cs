using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Webignite.Data;
using Webignite.Desktop.ViewModels;
using Webignite.Desktop.Views;

namespace Webignite.Desktop;

public partial class App : Application
{
    /// <summary>Set before start-up to use another database, e.g. by the screenshot tool.</summary>
    public static AppServices? Services { get; set; }

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        if (Here.IsMac)
            MacMenu.Fill(this);
        // The words on a page can be picked with the mouse and copied.
        Controls.TextPick.Watch();
        // A button that shows only an icon has no words for a screen reader, so its tooltip is read out as its name.
        Avalonia.Controls.ToolTip.TipProperty.Changed.AddClassHandler<Avalonia.Controls.Button>((button, e) =>
        {
            if (e.NewValue is not string tip || tip.Length == 0 || button.Content is string)
                return;
            var name = Avalonia.Automation.AutomationProperties.GetName(button);
            if (string.IsNullOrEmpty(name) || name == e.OldValue as string)
                Avalonia.Automation.AutomationProperties.SetName(button, tip);
        });
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            Front.Watch();
            if (Services is null)
            {
                if (StartWalkthrough)
                {
                    // The walkthrough plays on the web studio, in a throwaway folder.
                    Services = TourDemo();
                    DemoLoader.LoadStudio(Services, DateOnly.FromDateTime(DateTime.Today), DateTimeOffset.Now);
                }
                else
                {
                    ApplyRestoredBackup();
                    // The demo data switch went with the personal assistant tools: a PC left on it opens on its own data again.
                    if (DataPaths.IsDemo())
                        DataPaths.UseDemo(false);
                    Services = new AppServices(OpenData());
                    if (RestoredAtStart && Services.MaySync)
                        Services.SyncHeld = true;
                }
            }
            // Amounts show in the currency picked in Settings, Quotes and invoices.
            Webignite.Core.Documents.Money.Currency = Services.Settings.Documents.Currency;
            // Cards the person coloured are painted as they come on screen, and a right-click on a card colours it.
            Controls.TileColours.Watch();
            // When Ignis was last used, for the workspace owner's Your organisation.
            AppUse.Watch();
            Services.Settings.MoveToMenuPlaces();
            Services.Settings.MoveToWebigniteLook();
            Services.Settings.MoveToWebigniteDark();
            ViewModels.MainWhatsNewPart.OfferAtStart = true;
            MainWelcomePart.AskToSignInAtStart = true;
            var main = new MainViewModel(Services);
            var window = new MainWindow { DataContext = main };
            main.WatchMail();
            desktop.MainWindow = window;
            var services = Services;
            if (OperatingSystem.IsMacOS())
                OpenFromFinder(window, services);
            // Once: closing that is called off shows the window again, which isn't a start.
            var started = false;
            window.Opened += (_, _) =>
            {
                if (started)
                    return;
                started = true;
                // Started from a picture in Explorer: show it. Later starts hand theirs over here.
                if (StartPicture is { } picture)
                    services.Go.Picture(picture);
                // Started from Settings, Help and what's new: a copy of its own, apart from the one already running.
                if (StartWalkthrough)
                {
                    window.PlayTour(services, main, Showcase.TourClock.Real, countdown: false);
                    return;
                }
                if (services.MaySync && services.SyncHeld)
                    services.ShowNote?.Invoke("Syncing is waiting", AppServices.SyncHeldText, () => main.GoTo(Page.Settings));
                SingleCopy.Listen(opening => OpenedAgain(window, services, opening));
            };
            desktop.Exit += (_, _) =>
            {
                if (!StartWalkthrough)
                    SingleCopy.Release();
                Services.Dispose();
                Webignite.Services.TemporaryFiles.ClearOpened();
                ForgetTourDemo();
                if (AfterExit is { } last)
                {
                    last();
                    return;
                }
                // The database is closed now, so the new copy of the app can swap in a restored backup.
                if (RestartAfterExit && Environment.ProcessPath is { } exe)
                    System.Diagnostics.Process.Start(exe);
            };
        }
        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>A picture the app was started with, e.g. double-clicked in Explorer, shown once the window is up.</summary>
    public static string? StartPicture { get; set; }

    /// <summary>The command-line switch that opens the demo walkthrough, in a copy of Ignis of its own.</summary>
    public const string WalkthroughSwitch = "--walkthrough";

    /// <summary>
    /// Started with --walkthrough (Settings, Help and what's new): a fresh web studio demo in a throwaway folder,
    /// with the walkthrough over it, beside the copy already running. Closing it throws the demo away.
    /// </summary>
    public static bool StartWalkthrough { get; set; }

    /// <summary>Opens the demo walkthrough: Ignis again, as a copy of its own (see <see cref="StartWalkthrough"/>).</summary>
    public static bool OpenWalkthrough()
    {
        if (Environment.ProcessPath is not { } exe)
            return false;
        try
        {
            System.Diagnostics.Process.Start(exe, WalkthroughSwitch);
            return true;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            AppLog.Write("The demo walkthrough couldn't start", e);
            return false;
        }
    }

    /// <summary>Started with --walkthrough --clean: the keys aren't shown, for a clean recording.</summary>
    public static bool CleanTour { get; set; }

    private static string? tourFolder;

    // The walkthrough's own demo, loaded today in a throwaway folder, so its dates are always fresh and nothing the
    // person keeps is touched.
    private static AppServices TourDemo()
    {
        tourFolder = Path.Combine(Path.GetTempPath(), "Webignite tour", Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tourFolder);
        Environment.SetEnvironmentVariable(DataPaths.EnvironmentVariable, tourFolder);
        var key = System.Security.Cryptography.RandomNumberGenerator.GetBytes(32);
        var services = AppServices.ForDemo(new LocalStore(Path.Combine(tourFolder, "tour.db"), new Vault(key)));
        services.Settings.TourShowsKeys = !CleanTour;
        return services;
    }

    private static void ForgetTourDemo()
    {
        if (tourFolder is null)
            return;
        try
        {
            Directory.Delete(tourFolder, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // It's in the temp folder, which Windows tidies anyway.
        }
    }

    // On a Mac a picture opened with Ignis, and a click on its Dock icon, come to the copy already running.
    private void OpenFromFinder(MainWindow window, AppServices services)
    {
        if (this.TryGetFeature<IActivatableLifetime>() is not { } activated)
            return;
        activated.Activated += (_, e) =>
        {
            var file = (e as FileActivatedEventArgs)?.Files.Select(f => Avalonia.Platform.Storage.StorageProviderExtensions.TryGetLocalPath(f)).FirstOrDefault(p => p is not null);
            if (file is null && e.Kind != ActivationKind.Reopen)
                return;
            if (window.IsVisible)
                OpenedAgain(window, services, file ?? "");
            else
                StartPicture = file;
        };
    }

    // Webignite started again while running: come to the front, and show the picture it was opened with.
    private static void OpenedAgain(MainWindow window, AppServices services, string opening)
    {
        Front.Bring(window);
        if (Webignite.Core.Files.PictureAssociation.PictureFrom([opening], File.Exists) is { } picture)
            services.Go.Picture(picture);
    }

    /// <summary>Starts the app again once this copy has closed its database.</summary>
    public static bool RestartAfterExit { get; set; }

    /// <summary>What to do once everything is saved and closed, in place of that: hand over to the updater.</summary>
    public static Action? AfterExit { get; set; }

    /// <summary>Set when a backup was swapped in at start-up, so Settings can say so.</summary>
    public static bool RestoredAtStart { get; private set; }

    // A restore is staged by Settings and only swapped in here, before the database is opened.
    // Data that can't be unlocked would stop Ignis here, and restoring a backup is only inside Ignis: so it can be put
    // aside, whole, and Ignis started empty to restore into.
    private static LocalStore OpenData()
    {
        try
        {
            return LocalStore.OpenDefault();
        }
        catch (DataLockedException e) when (Program.AskToStartEmpty(e))
        {
            var aside = LockedData.PutAside(DataPaths.Root(), DateTimeOffset.Now,
                withPasswords: OperatingSystem.IsMacOS() && !LockedSecretStore.OnThisMac().Opens());
            AppLog.Write($"The data couldn't be opened and was put aside in {aside}", e);
            return LocalStore.OpenDefault();
        }
    }

    private static void ApplyRestoredBackup()
    {
        if (!VaultKey.CanLock)
            return;
        var root = DataPaths.Root();
        try
        {
            RestoredAtStart = Backups.ApplyPending(root, key => { if (VaultKey.CanLock) VaultKey.Save(root, key); }, DateTimeOffset.Now, VaultKey.Unprotect);
        }
        catch (Exception e)
        {
            // The restore stays staged and the current data is untouched, so start as normal and say why. The note
            // is posted now and shown once the window is up.
            Background.Report("Finishing the restore", e);
        }
    }
}
