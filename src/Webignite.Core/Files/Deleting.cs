namespace Webignite.Core.Files;

/// <summary>What became of files that were deleted.</summary>
public enum Deleted
{
    /// <summary>In the Recycle Bin, to be got back from there.</summary>
    InBin,

    /// <summary>Gone for good: where they were has no Recycle Bin, and the person said yes to that.</summary>
    ForGood,

    /// <summary>Not deleted: the person said no when Windows asked.</summary>
    Kept,
}

/// <summary>Deleting files: only a drive inside the PC has a Recycle Bin. What is said about it, in one place.</summary>
public static class Deleting
{
    /// <summary>
    /// Whether files at the path go to a Recycle Bin. Network folders, USB sticks and discs have none, so there Windows
    /// deletes for good. <paramref name="kindOf"/> gives the drive's kind, or null when it isn't a drive.
    /// </summary>
    public static bool HasBin(string path, Func<string, DriveType?> kindOf)
    {
        if (path.StartsWith(@"\\", StringComparison.Ordinal) && !path.StartsWith(@"\\?\", StringComparison.Ordinal))
            return false;
        return kindOf(path) is DriveType.Fixed;
    }

    /// <summary>"Plan.pdf is in the Recycle Bin." and what is said when it isn't.</summary>
    public static string Said(string name, int count, Deleted how) => (how, count) switch
    {
        (Deleted.Kept, _) => "Nothing was deleted.",
        (Deleted.InBin, 1) => $"{name} is in the Recycle Bin.",
        (Deleted.InBin, _) => $"{count} items are in the Recycle Bin.",
        (_, 1) => $"{name} is deleted for good. This place has no Recycle Bin.",
        _ => $"{count} items are deleted for good. This place has no Recycle Bin.",
    };
}
