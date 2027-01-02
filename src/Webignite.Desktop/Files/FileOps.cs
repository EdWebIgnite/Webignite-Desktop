using System.Diagnostics;
using Webignite.Core.Files;

namespace Webignite.Desktop.Files;

/// <summary>
/// What the file explorer does to files on disk: reading folders, copying, moving, renaming, new folders and
/// the Recycle Bin. Nothing here is undone silently; every change the explorer makes is recorded so Ctrl+Z
/// can put it back.
/// </summary>
public static class FileOps
{
    /// <summary>A folder's files and folders. Hidden and system ones are left out, as Explorer does by default.</summary>
    public static IReadOnlyList<FileEntry> List(string folder)
    {
        var entries = new List<FileEntry>();
        var directory = new DirectoryInfo(folder);
        foreach (var item in directory.EnumerateFileSystemInfos("*", new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System }))
        {
            try
            {
                entries.Add(item is FileInfo file
                    ? new FileEntry(file.FullName, file.Name, false, file.Length, file.LastWriteTime)
                    : new FileEntry(item.FullName, item.Name, true, null, item.LastWriteTime));
            }
            catch (IOException)
            {
                // A file that vanished while the folder was being read.
            }
        }
        return entries;
    }

    /// <summary>One file or folder as the list shows it, or null when it isn't there.</summary>
    public static FileEntry? Entry(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                var file = new FileInfo(path);
                return new FileEntry(file.FullName, file.Name, false, file.Length, file.LastWriteTime);
            }
            if (Directory.Exists(path))
            {
                var folder = new DirectoryInfo(path);
                return new FileEntry(folder.FullName, folder.Name, true, null, folder.LastWriteTime);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
        return null;
    }

    /// <summary>Where client folders live: the one set in Settings, else C:\Projects when it exists.</summary>
    public static string? ClientRoot(FileSettings settings) => Webignite.Data.ClientFolderPlaces.Root(settings);

    /// <summary>The folders a client's could be: those in the main client folder, and those kept together for direct clients.</summary>
    public static IReadOnlyList<string> ClientFolderChoices(FileSettings settings) => Webignite.Data.ClientFolderPlaces.Choices(settings);

    /// <summary>Copies everything in one folder into another, for a new project folder started from a template.</summary>
    public static void CopyContents(string from, string into)
    {
        Directory.CreateDirectory(into);
        Copy([.. Directory.EnumerateFileSystemEntries(from)], into);
    }

    /// <summary>The folders directly in a folder, or none when it can't be read.</summary>
    public static IReadOnlyList<string> Folders(string folder) => Webignite.Data.ClientFolderPlaces.Folders(folder);

    /// <summary>The usual folders, in the order the side list shows them.</summary>
    public static IReadOnlyList<(string Name, string Path)> UsualFolders()
    {
        var home = Webignite.Data.OwnPlaces.Folder(Environment.SpecialFolder.UserProfile);
        (string, string)[] folders =
        [
            ("Desktop", Webignite.Data.OwnPlaces.Folder(Environment.SpecialFolder.DesktopDirectory)),
            ("Documents", Webignite.Data.OwnPlaces.Folder(Environment.SpecialFolder.MyDocuments)),
            ("Downloads", Path.Combine(home, "Downloads")),
            ("Pictures", Webignite.Data.OwnPlaces.Folder(Environment.SpecialFolder.MyPictures)),
            ("Home", home),
        ];
        return [.. folders.Where(f => f.Item2.Length > 0 && Directory.Exists(f.Item2)).DistinctBy(f => f.Item2)];
    }

    /// <summary>Every drive that is ready: "Local Disk (C:)", "USB (E:)".</summary>
    public static IReadOnlyList<(string Name, string Path)> Drives()
    {
        var drives = new List<(string, string)>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                // One on the network isn't asked anything: switched off, it can take most of a minute to say so.
                if (OperatingSystem.IsWindows() && drive.DriveType == DriveType.Network)
                {
                    drives.Add(($"Network drive ({drive.Name.TrimEnd('\\')})", drive.Name));
                    continue;
                }
                if (!drive.IsReady || drive.DriveType is DriveType.Ram or DriveType.Unknown)
                    continue;
                // A Mac's other disks (a USB stick, a shared drive) are under /Volumes; the rest there is its own housekeeping.
                var root = drive.RootDirectory.FullName;
                if (OperatingSystem.IsMacOS() && root.StartsWith("/Volumes/", StringComparison.Ordinal))
                {
                    drives.Add((Path.GetFileName(root.TrimEnd('/')), root));
                    continue;
                }
                if (!OperatingSystem.IsWindows() && root != "/")
                    continue;
                var label = string.IsNullOrWhiteSpace(drive.VolumeLabel) ? drive.DriveType == DriveType.Removable ? "USB drive" : "Local disk" : drive.VolumeLabel;
                drives.Add(OperatingSystem.IsWindows() ? ($"{label} ({drive.Name.TrimEnd('\\')})", drive.Name) : ("Computer", "/"));
            }
            catch (IOException)
            {
                // A drive that went away while being read.
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
        return drives;
    }

    /// <summary>
    /// Copies files and folders into a folder. A name already there gets "(2)", or "- Copy" when copying into its own folder.
    /// When one fails, <paramref name="done"/> still says which were copied before it, and where to.
    /// </summary>
    public static IReadOnlyList<string> Copy(IEnumerable<string> paths, string into, ICollection<(string From, string To)>? done = null)
    {
        var made = new List<string>();
        foreach (var path in paths)
        {
            var isFolder = Directory.Exists(path);
            var name = Path.GetFileName(path.TrimEnd('\\', '/'));
            var existing = Names(into);
            var sameFolder = FilePaths.IsIn(path, into);
            var target = Path.Combine(into, sameFolder ? FileNames.CopyOf(name, isFolder, existing) : FileNames.Unique(name, isFolder, existing));
            if (isFolder)
            {
                if (IsInside(into, path))
                    throw new IOException($"{name} can't be copied into itself.");
                CopyFolder(path, target);
            }
            else
            {
                File.Copy(path, target);
            }
            made.Add(target);
            done?.Add((path, target));
        }
        return made;
    }

    /// <summary>
    /// Moves files and folders into a folder, each to a free name. Returns where each went. When one fails,
    /// <paramref name="done"/> still says which went before it.
    /// </summary>
    public static IReadOnlyList<(string From, string To)> Move(IEnumerable<string> paths, string into, ICollection<(string From, string To)>? done = null)
    {
        var moved = new List<(string, string)>();
        foreach (var path in paths)
        {
            var isFolder = Directory.Exists(path);
            var name = Path.GetFileName(path.TrimEnd('\\', '/'));
            if (FilePaths.IsIn(path, into))
                continue; // already there
            if (isFolder && IsInside(into, path))
                throw new IOException($"{name} can't be moved into itself.");
            var target = Path.Combine(into, FileNames.Unique(name, isFolder, Names(into)));
            MoveOne(path, target);
            moved.Add((path, target));
            done?.Add((path, target));
        }
        return moved;
    }

    // EXDEV: what Linux and macOS say when a folder can't simply be renamed onto another disk.
    private const int CrossDevice = 18;

    private static void CopyAcross(string from, string to)
    {
        CopyFolder(from, to);
        using var letGo = FolderWatch.LetGoIn([from]);
        Directory.Delete(from, recursive: true);
    }

    /// <summary>
    /// Whether two places are on one drive, where a move is only a new name. A Mac's other disks (a USB stick) sit in the
    /// same tree as its own, so there it is where the disks are that tells.
    /// </summary>
    public static bool SameDrive(string a, string b)
    {
        if (OperatingSystem.IsWindows())
            return string.Equals(Path.GetPathRoot(a), Path.GetPathRoot(b), StringComparison.OrdinalIgnoreCase);
        try
        {
            var disks = DriveInfo.GetDrives().Select(d => d.Name).ToList();
            return CopyRules.DiskOf(Path.GetFullPath(a), disks) == CopyRules.DiskOf(Path.GetFullPath(b), disks);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    /// <summary>
    /// Gives a folder its new place on the same drive. Panes and widgets of ours watching a folder in it let go first,
    /// as Windows refuses while anything in it is open.
    /// </summary>
    public static void MoveFolder(string from, string to)
    {
        using var letGo = FolderWatch.LetGoIn([from]);
        Directory.Move(from, to);
    }

    /// <summary>Moves one file or folder to exactly this path, across drives too.</summary>
    public static void MoveOne(string from, string to)
    {
        if (Directory.Exists(from))
        {
            if (!string.Equals(Path.GetPathRoot(from), Path.GetPathRoot(to), StringComparison.OrdinalIgnoreCase))
            {
                CopyAcross(from, to);
                return;
            }
            try
            {
                MoveFolder(from, to);
            }
            catch (IOException e) when (e.HResult == CrossDevice && !OperatingSystem.IsWindows())
            {
                // Outside Windows every path starts at /, so another disk only shows here, e.g. /tmp on its own
                // disk and the Trash in the home folder.
                CopyAcross(from, to);
            }
        }
        else
        {
            File.Move(from, to);
        }
    }

    /// <summary>Renames in place. Returns the new path.</summary>
    public static string Rename(string path, string newName)
    {
        if (FileNames.Problem(newName) is { } problem)
            throw new IOException(problem);
        var folder = Path.GetDirectoryName(path.TrimEnd('\\', '/'))!;
        var target = Path.Combine(folder, newName.Trim());
        if (string.Equals(path, target, StringComparison.Ordinal))
            return path;
        // Only the case changes: Windows needs a step through another name.
        if (string.Equals(path, target, StringComparison.OrdinalIgnoreCase))
        {
            var step = target + ".renaming";
            MoveOne(path, step);
            MoveOne(step, target);
            return target;
        }
        if (File.Exists(target) || Directory.Exists(target))
            throw new IOException($"There is already something called {newName.Trim()} here.");
        MoveOne(path, target);
        return target;
    }

    /// <summary>
    /// Renames several at once. Each goes to a passing name first, so names can swap ("Page 1" and "Page 2") without
    /// one getting in the other's way. If one fails, those done so far are put back.
    /// </summary>
    public static void RenameMany(IReadOnlyList<(string From, string To)> renames)
    {
        var steps = renames.Select(r => (r.From, Step: r.From.TrimEnd('\\', '/') + "." + Guid.NewGuid().ToString("N")[..8] + ".renaming", r.To)).ToList();
        var done = new List<(string From, string To)>();
        try
        {
            foreach (var (from, step, _) in steps)
            {
                MoveOne(from, step);
                done.Add((from, step));
            }
            foreach (var (_, step, to) in steps)
            {
                MoveOne(step, to);
                done.Add((step, to));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Each by itself, so one that won't go back doesn't keep the rest under their passing names.
            var stuck = new List<string>();
            for (var i = done.Count - 1; i >= 0; i--)
            {
                try
                {
                    MoveOne(done[i].To, done[i].From);
                }
                catch (Exception back) when (back is IOException or UnauthorizedAccessException)
                {
                    Webignite.Data.AppLog.Write("Putting back a rename that failed part way", back);
                    stuck.Add(Path.GetFileName(done[i].To.TrimEnd('\\', '/')));
                }
            }
            if (stuck.Count > 0)
                throw new RenameStuckException($"{e.Message} These couldn't be put back and are now called: {string.Join(", ", stuck)}.", e);
            throw;
        }
    }

    public static string NewFolder(string into)
    {
        var path = Path.Combine(into, FileNames.NewFolder(Names(into)));
        Directory.CreateDirectory(path);
        return path;
    }

    /// <summary>
    /// Deletes files and folders: to the Recycle Bin, so they can be got back from there. Where there is no bin (a
    /// network folder, a USB stick) Windows asks first, as they go for good, and says so. Returns what became of them.
    /// On a Mac they go to its Bin, and on Linux (for the screenshot tool) to the desktop's Trash folder.
    /// </summary>
    public static Deleted Delete(IEnumerable<string> paths)
    {
        var all = paths.ToList();
        if (all.Count == 0)
            return Deleted.Kept;
        using var letGo = FolderWatch.LetGoIn(all);
        if (OperatingSystem.IsWindows())
        {
            var binned = all.Where(HasBin).ToList();
            var forGood = all.Except(binned).ToList();
            // In one go each, so Windows asks once for the lot.
            var wentToBin = binned.Count > 0 && WindowsDelete.Run(binned, askFirst: false);
            var went = forGood.Count > 0 && WindowsDelete.Run(forGood, askFirst: true);
            return went ? Deleted.ForGood : wentToBin ? Deleted.InBin : Deleted.Kept;
        }
        foreach (var path in all)
        {
            if (OperatingSystem.IsMacOS())
            {
                MacFiles.Bin(path);
                continue;
            }
            var trash = Path.Combine(Webignite.Data.OwnPlaces.Folder(Environment.SpecialFolder.UserProfile), ".local", "share", "Trash", "files");
            Directory.CreateDirectory(trash);
            var name = Path.GetFileName(path.TrimEnd('/'));
            MoveOne(path, Path.Combine(trash, FileNames.Unique(name, Directory.Exists(path), Names(trash))));
        }
        return Deleted.InBin;
    }

    /// <summary><see cref="Delete"/> on a thread of its own, of the kind Windows' delete wants.</summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public static Task<Deleted> DeleteAsync(IReadOnlyList<string> paths)
    {
        var done = new TaskCompletionSource<Deleted>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                done.SetResult(Delete(paths));
            }
            catch (Exception e)
            {
                done.SetException(e);
            }
        })
        { IsBackground = true, Name = "Deleting files" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return done.Task;
    }

    /// <summary>A shared folder or a drive on the network, which can take seconds to answer, or not answer at all.</summary>
    public static bool OnNetwork(string path)
    {
        if (!OperatingSystem.IsWindows())
            return false;
        if (path.StartsWith(@"\\", StringComparison.Ordinal) && !path.StartsWith(@"\\?\", StringComparison.Ordinal))
            return true;
        try
        {
            return Path.GetPathRoot(path) is { Length: > 0 } root && new DriveInfo(root).DriveType == DriveType.Network;
        }
        catch (Exception e) when (e is ArgumentException or IOException)
        {
            return false;
        }
    }

    /// <summary>Whether the path is on a drive with a Recycle Bin (<see cref="Deleting.HasBin"/>).</summary>
    public static bool HasBin(string path) => !OperatingSystem.IsWindows() || Deleting.HasBin(Path.GetFullPath(path), full =>
    {
        try
        {
            return new DriveInfo(Path.GetPathRoot(full)!).DriveType;
        }
        catch (Exception e) when (e is ArgumentException or IOException)
        {
            return null;
        }
    });

    /// <summary>Opens a file in its usual program, or a folder in Explorer.</summary>
    public static void Open(string path) => Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });

    /// <summary>Every name in a folder, hidden ones too, as none of them can be given to another file.</summary>
    public static IReadOnlyList<string> AllNames(string folder) => [.. Directory.EnumerateFileSystemEntries(folder).Select(p => Path.GetFileName(p))];

    private static IEnumerable<string> Names(string folder) =>
        Directory.Exists(folder) ? Directory.EnumerateFileSystemEntries(folder).Select(p => Path.GetFileName(p)) : [];

    internal static bool IsInside(string folder, string maybeParent)
    {
        var a = Path.GetFullPath(folder).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
        var b = Path.GetFullPath(maybeParent).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
        return a.StartsWith(b, StringComparison.OrdinalIgnoreCase);
    }

    private static void CopyFolder(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.EnumerateFiles(from))
            File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
        foreach (var folder in Directory.EnumerateDirectories(from))
            CopyFolder(folder, Path.Combine(to, Path.GetFileName(folder)));
    }
}

/// <summary>A rename of several that failed and couldn't all be put back; the message says what they are called now.</summary>
public sealed class RenameStuckException(string message, Exception inner) : IOException(message, inner);

/// <summary>A change the explorer made, kept so Ctrl+Z can put it back.</summary>
public abstract record FileChange(string What)
{
    public sealed record Renamed(string From, string To) : FileChange($"Renamed {Path.GetFileName(From)}");
    public sealed record Moved(IReadOnlyList<(string From, string To)> Items) : FileChange(Items.Count == 1 ? $"Moved {Path.GetFileName(Items[0].From)}" : $"Moved {Items.Count} items");
    public sealed record Made(IReadOnlyList<string> Paths) : FileChange(Paths.Count == 1 ? $"Made {Path.GetFileName(Paths[0])}" : $"Made {Paths.Count} items");
    public sealed record RenamedMany(IReadOnlyList<(string From, string To)> Items) : FileChange($"Renamed {Items.Count} items");
    public sealed record Rotated(IReadOnlyList<(string Path, string Copy)> Were) : FileChange(Were.Count == 1 ? $"Turned {System.IO.Path.GetFileName(Were[0].Path)}" : $"Turned {Were.Count} pictures");

    /// <summary>
    /// Puts it back: a rename or move the other way; anything made (a copy, a new folder) to the Recycle Bin. False when
    /// nothing was: where there is no bin Windows asks before deleting, and the person said no.
    /// </summary>
    public bool Undo()
    {
        switch (this)
        {
            case Renamed r:
                FileOps.MoveOne(r.To, r.From);
                break;
            case Moved m:
                // Those that went back in an earlier try are left out, so trying again does the rest.
                foreach (var (from, to) in m.Items.Reverse().Where(i => Exists(i.To) || !Exists(i.From)))
                    FileOps.MoveOne(to, from);
                break;
            case RenamedMany many:
                FileOps.RenameMany([.. many.Items.Select(i => (i.To, i.From))]);
                break;
            case Rotated rotated:
                foreach (var (path, copy) in rotated.Were)
                    File.Copy(copy, path, overwrite: true);
                break;
            case Made made:
                var there = made.Paths.Where(Exists).ToList();
                return there.Count == 0 || FileOps.Delete(there) != Deleted.Kept;
        }
        return true;
    }

    /// <summary>After an Undo that failed: whether trying again could work, as what it needs is still there.</summary>
    public bool CanTryAgain => this switch
    {
        Renamed r => Exists(r.To),
        Moved m => m.Items.Any(i => Exists(i.To)),
        RenamedMany many => many.Items.All(i => Exists(i.To)),
        Rotated rotated => rotated.Were.All(w => Exists(w.Copy)),
        Made made => made.Paths.Any(Exists),
        _ => false,
    };

    private static bool Exists(string path) => File.Exists(path) || Directory.Exists(path);
}

/// <summary>What was copied or cut in Files. Copying also puts the files on Windows' clipboard, for pasting elsewhere.</summary>
public sealed class FileClipboard
{
    private bool shared;

    public IReadOnlyList<string> Paths { get; private set; } = [];
    public bool Cut { get; private set; }

    public void Set(IReadOnlyList<string> paths, bool cut)
    {
        Paths = paths;
        Cut = cut;
        shared = false;
    }

    /// <summary>These are on Windows' clipboard too now.</summary>
    public void Shared(IReadOnlyList<string> paths) => shared |= paths.Count > 0 && paths.SequenceEqual(Paths);

    /// <summary>
    /// Lets go of what was copied here when something else was copied since: other files, or, with ours put on Windows'
    /// clipboard and no longer there, a line of text say. <paramref name="files"/> are those on Windows' clipboard now.
    /// </summary>
    public void Check(IReadOnlyList<string> files)
    {
        if (files.Count == 0 ? shared : !files.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(Paths))
            Clear();
    }

    public void Clear() => Set([], false);

    public bool IsCut(string path) => Cut && Paths.Contains(path, StringComparer.OrdinalIgnoreCase);
}
