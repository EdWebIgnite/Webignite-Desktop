using System.IO.Enumeration;

namespace Webignite.Core.Files;

/// <summary>
/// Going through everything in a folder without going round in circles: many website projects and some programs keep
/// links to other folders inside a folder, and one of them may lead back up to where it is.
/// </summary>
public static class FolderWalk
{
    private static readonly EnumerationOptions Here = new() { IgnoreInaccessible = false, AttributesToSkip = 0 };

    /// <summary>Everything below a folder that may be read. A link to another folder is given, not gone into.</summary>
    public static IEnumerable<FileSystemInfo> Below(string folder, FileAttributes skip = 0) =>
        new FileSystemEnumerable<FileSystemInfo>(folder, (ref FileSystemEntry entry) => entry.ToFileSystemInfo(),
            new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = skip })
        {
            // Files kept online by OneDrive carry the same mark as a link, and lead nowhere: only one that leads somewhere is a link.
            ShouldRecursePredicate = (ref FileSystemEntry entry) =>
                (entry.Attributes & FileAttributes.ReparsePoint) == 0 || new DirectoryInfo(entry.ToFullPath()).LinkTarget is null,
        };

    /// <summary>Whether this only points at a file or folder kept somewhere else.</summary>
    public static bool IsLink(FileSystemInfo item) => (item.Attributes & FileAttributes.ReparsePoint) != 0 && item.LinkTarget is not null;

    /// <summary>
    /// The folders and files in a folder, for a copy of it. What a link to another folder holds is copied too, as Explorer
    /// does, but not that of one that leads back to a folder it is in. Links whose file or folder can't be found (gone, or on a
    /// drive that isn't plugged in) are given apart, as there is nothing to copy.
    /// </summary>
    public static (IReadOnlyList<string> Folders, IReadOnlyList<string> Files, IReadOnlyList<string> Lost) ToCopy(string folder)
    {
        var (folders, files, lost) = (new List<string>(), new List<string>(), new List<string>());
        Walk(folder, [Path.GetFullPath(folder)]);
        return (folders, files, lost);

        // The last place is where the folder really is; those before it are the ones it was come to through links.
        void Walk(string at, IReadOnlyList<string> places)
        {
            var inside = new DirectoryInfo(at);
            foreach (var file in inside.EnumerateFiles("*", Here))
                (IsLink(file) && Target(file) is null ? lost : files).Add(file.FullName);
            foreach (var next in inside.EnumerateDirectories("*", Here))
            {
                var really = Path.Combine(places[^1], next.Name);
                if (!IsLink(next))
                {
                    folders.Add(next.FullName);
                    Walk(next.FullName, [.. places.SkipLast(1), really]);
                    continue;
                }
                if (Target(next) is not { } target)
                {
                    lost.Add(next.FullName);
                    continue;
                }
                if (places.Append(really).Any(p => Holds(target, p)))
                    continue;
                folders.Add(next.FullName);
                Walk(next.FullName, [.. places, target]);
            }
        }
    }

    private static string? Target(FileSystemInfo link)
    {
        try
        {
            return link.ResolveLinkTarget(returnFinalTarget: true) is { Exists: true } target ? Path.GetFullPath(target.FullName) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null; // one that leads round to itself
        }
    }

    private static bool Holds(string folder, string path) =>
        (path.TrimEnd('\\', '/') + Path.DirectorySeparatorChar).StartsWith(folder.TrimEnd('\\', '/') + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
}
