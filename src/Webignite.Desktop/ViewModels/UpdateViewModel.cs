using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Webignite.Desktop.ViewModels;

/// <summary>
/// Looks for a newer version on GitHub when the app starts and then every hour (or at once from Check for
/// updates under the version), downloads it quietly, and offers a restart. It keeps looking while one is ready, and
/// looks once more when the restart is clicked, so one restart always ends on the newest version.
/// Your data lives in a separate folder, so updating never touches it.
/// </summary>
public partial class UpdateViewModel : ViewModelBase
{
    /// <summary>How long a restart may wait for a version newer than the one already downloaded.</summary>
    public static readonly TimeSpan LastLook = TimeSpan.FromSeconds(45);

    private readonly Func<IUpdateFeed> connect;
    private IUpdateFeed? feed;
    private Task<Found>? looking;

    public UpdateViewModel()
        : this(() => new GitHubUpdates())
    {
    }

    public UpdateViewModel(Func<IUpdateFeed> connect) => this.connect = connect;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsReady), nameof(RestartText))]
    [NotifyCanExecuteChangedFor(nameof(CheckNowCommand))]
    public partial string? ReadyVersion { get; set; }

    public bool IsReady => ReadyVersion is not null;

    /// <summary>The restart was clicked, and it is looking for anything newer before it closes.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RestartText))]
    public partial bool Restarting { get; private set; }

    /// <summary>The words on the update button.</summary>
    public string RestartText => Restarting ? "Getting the newest version…" : $"Update to {ReadyVersion}: restart";

    public string VersionText { get; private set; } = "Test build";

    /// <summary>What the last check found, shown under the version for a few seconds after Check for updates.</summary>
    [ObservableProperty] public partial string CheckNote { get; private set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CheckNowCommand))]
    public partial bool Checking { get; private set; }

    /// <summary>When it last looked; the background look runs once an hour after the one at start.</summary>
    public DateTimeOffset LastCheck { get; private set; } = DateTimeOffset.MinValue;

    public static readonly TimeSpan CheckEvery = TimeSpan.FromHours(1);

    /// <summary>Never looks and never offers: the demo walkthrough, which runs beside the real copy.</summary>
    public bool IsOff { get; set; }

    public bool CheckDue(DateTimeOffset now) => !IsOff && !Checking && !Restarting && now - LastCheck >= CheckEvery;

    /// <summary>Installed with Setup, so it can update itself; a test build or unzipped copy can't, and hides the link.</summary>
    [ObservableProperty] public partial bool CanUpdate { get; private set; }

    private enum Found { Nothing, Ready, NotInstalled, Unreachable }

    /// <summary>Looks for a newer version and downloads it quietly, saying nothing if it can't (tried again within the hour).</summary>
    public async Task CheckAsync() => await Look();

    // One look at a time: whoever asks while one is going waits for that one.
    private Task<Found> Look(CancellationToken cancel = default)
    {
        if (IsOff)
            return Task.FromResult(Found.NotInstalled);
        return looking is { IsCompleted: false } going ? going.WaitAsync(cancel) : looking = LookNow(cancel);
    }

    private async Task<Found> LookNow(CancellationToken cancel)
    {
        Checking = true;
        LastCheck = DateTimeOffset.Now;
        try
        {
            feed ??= connect();
            if (!feed.IsInstalled)
                return Found.NotInstalled; // Running from an unzipped folder or in development: nothing to update.
            CanUpdate = true;
            VersionText = "Version " + feed.Version;
            OnPropertyChanged(nameof(VersionText));
            if (await feed.GetNewestAsync(cancel) is not { } newest)
                return Found.Nothing;
            ReadyVersion = newest;
            return Found.Ready;
        }
        catch (Exception e) // whatever it was (an answer that can't be read, a folder Windows won't let it write to): said, and tried again within the hour
        {
            Webignite.Data.AppLog.Write("Checking for an update", e);
            return Found.Unreachable;
        }
        finally
        {
            Checking = false;
        }
    }

    /// <summary>Check for updates, from the link under the version: says what it found.</summary>
    [RelayCommand(CanExecute = nameof(CanCheckNow))]
    private async Task CheckNow()
    {
        CheckNote = "Checking…";
        CheckNote = await Look() switch
        {
            Found.Ready => "",
            Found.NotInstalled => "This copy isn't installed, so it can't update itself.",
            Found.Unreachable => "Couldn't reach the update server. Check the internet connection and try again.",
            _ => "You have the newest version.",
        };
    }

    private bool CanCheckNow() => !Checking && !IsReady;

    /// <summary>
    /// Runs just before the update is put in place: whatever runs from the install's folder (the connector Claude
    /// Desktop keeps open, ChatGPT's tunnel) is stopped, or Windows won't let the files be replaced and the old
    /// version opens again.
    /// </summary>
    public Action? BeforeRestart { get; set; }

    [RelayCommand]
    private async Task Restart()
    {
        if (feed is null || !IsReady)
            return;
        Restarting = true;
        try
        {
            // Another version may have come out since this one was downloaded.
            using var limit = new CancellationTokenSource(LastLook);
            await Look(limit.Token);
        }
        catch (Exception e)
        {
            // Whatever went wrong, the version already downloaded still goes in.
            Webignite.Data.AppLog.Write("Looking for a newer version before restarting", e);
        }
        finally
        {
            Restarting = false;
        }
        // The usual way out first, so open work is saved and a mail on its way goes; then the updater takes over.
        void HandOver()
        {
            BeforeRestart?.Invoke();
            feed.Install();
        }
        if (Avalonia.Application.Current?.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime { MainWindow: { } window })
        {
            App.AfterExit = HandOver;
            window.Close();
        }
        else
        {
            HandOver();
        }
    }
}
