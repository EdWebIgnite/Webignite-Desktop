using Webignite.Data;

namespace Webignite.Services;

/// <summary>
/// What Ignis keeps in Windows' temporary folder for a while, so an Undo can bring it back: pictures as they were
/// before a change, and recordings closed without saving. Once a day whatever is older than <see cref="Keeps"/> goes,
/// and with it the copy of the database behind a backup that never finished. So do the PDFs and attachments opened from
/// mail and from quotes, which are plain copies of what the database holds locked: the app takes its own off as it
/// closes (<see cref="ClearOpened"/>), and this catches what was left behind.
/// </summary>
public static class TemporaryFiles
{
    public static readonly TimeSpan Keeps = TimeSpan.FromDays(1);

    /// <summary>What the folders holding a picture as it was start with.</summary>
    public const string Pictures = "webignite-undo-";

    public const string Recordings = "Webignite recordings";

    /// <summary>The folder PDFs opened from mail or a quote are put in, each in a folder of its own.</summary>
    public const string Pdfs = "Webignite PDFs";

    /// <summary>The folder pictures of web pages are put in on their way to Mark-up.</summary>
    public static readonly string Pages = Path.Combine("Webignite", "pages");

    /// <summary>What the folder of an attachment opened from a mail starts with.</summary>
    public const string Attachments = "webignite-attachment-";

    private static readonly System.Collections.Concurrent.ConcurrentBag<string> Opened = [];

    /// <summary>A new folder for something opened from the app, to be taken off as the app closes.</summary>
    public static string ForOpening(string temporary, bool pdf)
    {
        var folder = pdf ? Path.Combine(temporary, Pdfs, Guid.NewGuid().ToString("N")[..8]) : Path.Combine(temporary, Attachments + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(folder);
        Opened.Add(folder);
        return folder;
    }

    /// <summary>
    /// Takes off what this copy of the app opened, as it closes. One still open in another program stays for
    /// <see cref="Clear"/>. One changed there since is never taken off, so nothing typed in Word is lost.
    /// </summary>
    public static void ClearOpened()
    {
        while (Opened.TryTake(out var folder))
            if (Directory.Exists(folder) && !Changed(folder))
                Try(() => Directory.Delete(folder, recursive: true));
    }

    private static bool IsOpened(string folder) =>
        Path.GetFileName(folder).StartsWith(Attachments, StringComparison.Ordinal) || Path.GetFileName(Path.GetDirectoryName(folder)) == Pdfs;

    // Typed in and saved after it was opened from here: the person's own work now, so it is left alone.
    private static bool Changed(string folder) =>
        List(() => Directory.EnumerateFiles(folder)).Any(f => File.GetLastWriteTimeUtc(f) - Directory.GetCreationTimeUtc(folder) > TimeSpan.FromMinutes(1));

    /// <summary>Clears the old ones. Returns how many files and folders went. Never throws for one still in use.</summary>
    public static int Clear(string temporary, DateTime utcNow)
    {
        var before = utcNow - Keeps;
        var gone = 0;
        foreach (var folder in List(() => new[] { Pictures, Backups.WorkFolder, Attachments }.SelectMany(name => Directory.EnumerateDirectories(temporary, name + "*"))
                     .Concat(Directory.Exists(Path.Combine(temporary, Pdfs)) ? Directory.EnumerateDirectories(Path.Combine(temporary, Pdfs)) : [])))
            if (Directory.GetLastWriteTimeUtc(folder) < before && !(IsOpened(folder) && Changed(folder)))
                gone += Try(() => Directory.Delete(folder, recursive: true));
        foreach (var (name, files) in new[] { (Recordings, "*.mp4"), (Pages, "*.png") })
        {
            var folder = Path.Combine(temporary, name);
            if (Directory.Exists(folder))
                foreach (var file in List(() => Directory.EnumerateFiles(folder, files)))
                    if (File.GetLastWriteTimeUtc(file) < before)
                        gone += Try(() => File.Delete(file));
        }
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
