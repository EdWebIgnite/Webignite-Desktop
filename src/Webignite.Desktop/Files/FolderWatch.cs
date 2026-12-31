namespace Webignite.Desktop.Files;

/// <summary>
/// Watches one folder for changes made elsewhere (a download landing, a save from Word). Windows won't rename, move or
/// bin a folder while anything in it is held open, a watched folder further in included, so the app lets go of the ones
/// in the way first (<see cref="LetGoIn"/>).
/// </summary>
public sealed class FolderWatch : IDisposable
{
    private static readonly Lock Gate = new();
    private static readonly List<FolderWatch> All = [];

    private readonly FileSystemWatcher watcher;
    private readonly Action<string> changed;
    private int letGo;

    /// <param name="changed">Told the path that changed, on any thread.</param>
    /// <param name="lost">Told when watching stopped by itself: too many changes at once, or the folder gone.</param>
    /// <remarks>Throws when the folder can't be watched: see <see cref="CantWatch"/>.</remarks>
    public FolderWatch(string folder, Action<string> changed, Action<Exception>? lost = null)
    {
        Folder = folder;
        this.changed = changed;
        watcher = new FileSystemWatcher(folder)
        {
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
            IncludeSubdirectories = false,
        };
        watcher.Created += (_, e) => changed(e.FullPath);
        watcher.Deleted += (_, e) => changed(e.FullPath);
        watcher.Renamed += (_, e) => changed(e.FullPath);
        watcher.Changed += (_, e) => changed(e.FullPath);
        if (lost is not null)
            watcher.Error += (_, e) => lost(e.GetException());
        try
        {
            lock (Gate)
            {
                watcher.EnableRaisingEvents = true;
                All.Add(this);
            }
        }
        catch
        {
            watcher.Dispose();
            throw;
        }
    }

    /// <summary>What a folder that can't be watched gives: gone, not allowed, or on a drive that doesn't tell.</summary>
    public static bool CantWatch(Exception e) => e is IOException or ArgumentException or UnauthorizedAccessException or PlatformNotSupportedException;

    public string Folder { get; }

    /// <summary>Whether it is watching now, for tests.</summary>
    internal bool IsOn => watcher.EnableRaisingEvents;

    /// <summary>
    /// Stops watching the folders in these, and these themselves, until what is returned is disposed. One that is still
    /// where it was is then watched again, and read again as something may have changed meanwhile.
    /// </summary>
    public static IDisposable LetGoIn(IEnumerable<string> folders)
    {
        var going = folders.ToList();
        lock (Gate)
        {
            var held = All.Where(w => going.Any(f => FileOps.IsInside(w.Folder, f))).ToList();
            foreach (var watch in held)
            {
                watch.letGo++;
                watch.watcher.EnableRaisingEvents = false;
            }
            return new Held(held);
        }
    }

    public void Dispose()
    {
        lock (Gate)
            All.Remove(this);
        watcher.Dispose();
    }

    private sealed class Held(List<FolderWatch> watches) : IDisposable
    {
        public void Dispose()
        {
            var again = new List<FolderWatch>();
            lock (Gate)
            {
                foreach (var watch in watches)
                {
                    if (--watch.letGo > 0 || !All.Contains(watch) || !Directory.Exists(watch.Folder))
                        continue;
                    try
                    {
                        watch.watcher.EnableRaisingEvents = true;
                        again.Add(watch);
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                    {
                        Webignite.Data.AppLog.Write("Watching a folder again", e);
                    }
                }
            }
            watches.Clear();
            foreach (var watch in again)
                watch.changed(watch.Folder);
        }
    }
}
