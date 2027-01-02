using Velopack;
using Velopack.Sources;

namespace Webignite.Desktop;

/// <summary>Where newer versions come from and how one is put in place, apart from the button so that can be tested.</summary>
public interface IUpdateFeed
{
    /// <summary>Installed with Setup, so it can update itself.</summary>
    bool IsInstalled { get; }

    /// <summary>The version running now.</summary>
    string Version { get; }

    /// <summary>Finds the newest version and downloads it, if it isn't here already. Its number, or null when this is the newest.</summary>
    Task<string?> GetNewestAsync(CancellationToken cancel);

    /// <summary>Closes the app, puts the newest version downloaded in place and opens it.</summary>
    void Install();
}

/// <summary>The versions on GitHub, through Velopack.</summary>
/// <param name="early">Whether this Mac gets versions before they go to everyone; asked at every look.</param>
public sealed class GitHubUpdates(Func<bool> early) : IUpdateFeed
{
    public const string Repository = Webignite.Core.Accounts.InvitePackage.Releases;

    /// <summary>
    /// The Mac's versions are kept apart from the ones for Windows, on two releases of their own: a new one goes to
    /// "mac-early" first, for the Macs that ask for it in Settings, and to "mac", for everyone, when Eddie gives it
    /// out (docs/mac.md).
    /// </summary>
    public static string MacVersions(bool early) => $"{Repository}/releases/download/{(early ? "mac-early" : "mac")}";

    private UpdateManager manager = Manager(early());
    private VelopackAsset? downloaded;

    private static UpdateManager Manager(bool early) =>
        new(OperatingSystem.IsMacOS() ? new SimpleWebSource(MacVersions(early)) : new GithubSource(Repository, null, false));

    public bool IsInstalled => manager.IsInstalled;

    public string Version => manager.CurrentVersion?.ToString() ?? "";

    public async Task<string?> GetNewestAsync(CancellationToken cancel)
    {
        manager = Manager(early());
        if (await manager.CheckForUpdatesAsync().WaitAsync(cancel) is not { } update)
            return null;
        await manager.DownloadUpdatesAsync(update, null, cancel);
        downloaded = update.TargetFullRelease;
        return downloaded.Version.ToString();
    }

    // What is really on the disk goes first: a download stopped halfway may have left another version there.
    public void Install() => manager.ApplyUpdatesAndRestart(manager.UpdatePendingRestart ?? downloaded!);
}
