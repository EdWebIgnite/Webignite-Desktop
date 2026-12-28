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
public sealed class GitHubUpdates : IUpdateFeed
{
    public const string Repository = Webignite.Core.Accounts.InvitePackage.Releases;

    /// <summary>
    /// The Mac's versions are kept apart, all on one release tagged "mac", as they come out less often than the ones
    /// for Windows: each may make the Mac ask about the Keychain again (docs/mac.md).
    /// </summary>
    public const string MacVersions = Repository + "/releases/download/mac";

    private readonly UpdateManager manager = new(OperatingSystem.IsMacOS() ? new SimpleWebSource(MacVersions) : new GithubSource(Repository, null, false));
    private VelopackAsset? downloaded;

    public bool IsInstalled => manager.IsInstalled;

    public string Version => manager.CurrentVersion?.ToString() ?? "";

    public async Task<string?> GetNewestAsync(CancellationToken cancel)
    {
        if (await manager.CheckForUpdatesAsync().WaitAsync(cancel) is not { } update)
            return null;
        await manager.DownloadUpdatesAsync(update, null, cancel);
        downloaded = update.TargetFullRelease;
        return downloaded.Version.ToString();
    }

    // What is really on the disk goes first: a download stopped halfway may have left another version there.
    public void Install() => manager.ApplyUpdatesAndRestart(manager.UpdatePendingRestart ?? downloaded!);
}
