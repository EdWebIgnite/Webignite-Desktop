using Webignite.Data;

namespace Webignite.Services;

/// <summary>
/// What Ignis keeps in Windows' temporary folder for a while, so an Undo can bring it back: pictures as they were
/// before a change, and recordings closed without saving. Once a day whatever is older than <see cref="Keeps"/> goes,
/// and with it the copy of the database behind a backup that never finished.
/// </summary>
public static class TemporaryFiles
{
    public static readonly TimeSpan Keeps = TimeSpan.FromDays(1);

    /// <summary>What the folders holding a picture as it was start with.</summary>
    public const string Pictures = "webignite-undo-";

    public const string Recordings = "Webignite recordings";

    /// <summary>Clears the old ones. Returns how many files and folders went. Never throws for one still in use.</summary>
    public static int Clear(string temporary, DateTime utcNow)
    {
        var before = utcNow - Keeps;
        var gone = 0;
        foreach (var folder in List(() => Directory.EnumerateDirectories(temporary, Pictures + "*").Concat(Directory.EnumerateDirectories(temporary, Backups.WorkFolder + "*"))))
            if (Directory.GetLastWriteTimeUtc(folder) < before)
                gone += Try(() => Directory.Delete(folder, recursive: true));
        var recordings = Path.Combine(temporary, Recordings);
        if (Directory.Exists(recordings))
            foreach (var file in List(() => Directory.EnumerateFiles(recordings, "*.mp4")))
                if (File.GetLastWriteTimeUtc(file) < before)
                    gone += Try(() => File.Delete(file));
        return gone;
    }

    private static List<string> List(Func<IEnumerable<string>> read)
    {
        try
        {
            return [.. read()];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            AppLog.Write("Looking through the temporary files", e);
            return [];
        }
    }

    private static int Try(Action delete)
    {
        try
        {
            delete();
            return 1;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            AppLog.Write("Clearing old temporary files", e);
            return 0;
        }
    }
}
