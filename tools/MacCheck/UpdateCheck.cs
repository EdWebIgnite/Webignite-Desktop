using System.Diagnostics;
using System.Text;
using Velopack;
using Velopack.Sources;
using Webignite.Data;

namespace MacCheck;

/// <summary>
/// Whether an app without Apple's paid signature can update itself: started from the older version it takes the newer
/// one from a folder, puts it in place and starts it; the newer one writes down that it runs. The older one also locks
/// something with Ignis's key, which the newer one has to open without the Mac asking: a question would hang here, as
/// nobody is there to answer it.
/// </summary>
internal static class UpdateCheck
{
    public static int Run(string feed, string said)
    {
        var manager = new UpdateManager(new SimpleFileSource(new DirectoryInfo(feed)));
        File.AppendAllText(said, $"running {manager.CurrentVersion}, installed: {manager.IsInstalled}\n");
        var locked = said + ".locked";
        if (File.Exists(locked))
        {
            var opening = Stopwatch.StartNew();
            var opened = Encoding.UTF8.GetString(VaultKey.Unprotect(File.ReadAllBytes(locked)));
            File.AppendAllText(said, $"{manager.CurrentVersion} opened what {opened} locked, without a question, in {opening.Elapsed.TotalSeconds:0.0} s\n");
        }
        else
        {
            File.WriteAllBytes(locked, VaultKey.Protect(Encoding.UTF8.GetBytes($"{manager.CurrentVersion}")));
        }
        if (!manager.IsInstalled || manager.CheckForUpdates() is not { } newer)
            return 0;
        manager.DownloadUpdates(newer);
        File.AppendAllText(said, $"updating to {newer.TargetFullRelease.Version}\n");
        manager.ApplyUpdatesAndRestart(newer, ["update", feed, said]);
        return 0;
    }
}
