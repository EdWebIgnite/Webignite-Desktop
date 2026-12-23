using Velopack;
using Velopack.Sources;

namespace MacCheck;

/// <summary>
/// Whether an app without Apple's paid signature can update itself: started from the older version it takes the newer
/// one from a folder, puts it in place and starts it; the newer one writes down that it runs.
/// </summary>
internal static class UpdateCheck
{
    public static int Run(string feed, string said)
    {
        var manager = new UpdateManager(new SimpleFileSource(new DirectoryInfo(feed)));
        File.AppendAllText(said, $"running {manager.CurrentVersion}, installed: {manager.IsInstalled}\n");
        if (!manager.IsInstalled || manager.CheckForUpdates() is not { } newer)
            return 0;
        manager.DownloadUpdates(newer);
        File.AppendAllText(said, $"updating to {newer.TargetFullRelease.Version}\n");
        manager.ApplyUpdatesAndRestart(newer, ["update", feed, said]);
        return 0;
    }
}
