namespace Webignite.Desktop.Files;

/// <summary>
/// What Explorer keeps with a copied file beside its contents: its dates, whether it is read-only or hidden, and on
/// Windows the "from the internet" mark, which is what makes Windows ask before a downloaded program runs.
/// </summary>
public static class FileMarks
{
    private const FileAttributes Kept = FileAttributes.ReadOnly | FileAttributes.Hidden | FileAttributes.System | FileAttributes.Archive;

    /// <summary>Puts them on the copy. One that a drive can't keep (a USB stick has no such mark) is left out.</summary>
    public static void Copy(string from, string to)
    {
        var folder = Directory.Exists(from);
        if (OperatingSystem.IsWindows() && !folder)
            Try(() =>
            {
                // Kept beside the contents in the same file, under this name.
                const string mark = ":Zone.Identifier";
                if (File.Exists(from + mark))
                    File.WriteAllBytes(to + mark, File.ReadAllBytes(from + mark));
            });
        // Dates after the mark, as writing it changes them, and read-only last, as nothing can be written after it.
        Try(() =>
        {
            FileSystemInfo source = folder ? new DirectoryInfo(from) : new FileInfo(from);
            FileSystemInfo copy = folder ? new DirectoryInfo(to) : new FileInfo(to);
            if (OperatingSystem.IsWindows())
                copy.CreationTimeUtc = source.CreationTimeUtc;
            copy.LastWriteTimeUtc = source.LastWriteTimeUtc;
        });
        Try(() => File.SetAttributes(to, (File.GetAttributes(to) & ~Kept) | (File.GetAttributes(from) & Kept)));
    }

    private static void Try(Action action)
    {
        try
        {
            action();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            Webignite.Data.AppLog.Write("Keeping a copied file's dates and marks", e);
        }
    }
}
