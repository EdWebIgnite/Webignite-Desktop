namespace Webignite.Core.Files;

/// <summary>A file as it was when it was copied.</summary>
public sealed record CopiedFile(string From, long Size, DateTime Written);

/// <summary>
/// The end of a big move, once everything is copied: the originals go, but only those that were copied and are still
/// as they were then. A file saved or changed there meanwhile is left where it is, and so is its folder.
/// </summary>
public static class FileMoves
{
    /// <summary>Removes a moved file or folder. True when all of it is gone, false when something stayed.</summary>
    public static bool RemoveMoved(string path, IReadOnlyDictionary<string, CopiedFile> copied)
    {
        if (Directory.Exists(path))
            return RemoveFolder(new DirectoryInfo(path), copied);
        return !File.Exists(path) || RemoveFile(new FileInfo(path), copied);
    }

    private static bool RemoveFolder(DirectoryInfo folder, IReadOnlyDictionary<string, CopiedFile> copied)
    {
        // A link to a folder elsewhere: only the link goes, never what it points at.
        if (folder.LinkTarget is not null)
        {
            folder.Delete();
            return true;
        }
        var all = true;
        foreach (var file in folder.GetFiles())
            all &= RemoveFile(file, copied);
        foreach (var inner in folder.GetDirectories())
            all &= RemoveFolder(inner, copied);
        if (!all || folder.EnumerateFileSystemInfos().Any())
            return false;
        folder.Delete();
        return true;
    }

    private static bool RemoveFile(FileInfo file, IReadOnlyDictionary<string, CopiedFile> copied)
    {
        if (!copied.TryGetValue(file.FullName, out var was)
            || (file.LinkTarget is null && (file.Length != was.Size || file.LastWriteTimeUtc != was.Written)))
            return false;
        // Windows won't delete a read-only file until the mark is off.
        if (file.IsReadOnly && file.LinkTarget is null)
            file.IsReadOnly = false;
        file.Delete();
        return true;
    }
}
