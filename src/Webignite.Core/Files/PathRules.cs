namespace Webignite.Core.Files;

/// <summary>When two paths are the same place, which differs between Windows, a Mac and Linux.</summary>
public static class PathRules
{
    /// <summary>Windows and Macs take REPORT.pdf and report.pdf for one file; Linux doesn't.</summary>
    public static StringComparison Case => CaseOn(OperatingSystem.IsWindows() || OperatingSystem.IsMacOS());

    internal static StringComparison CaseOn(bool ignoresCase) => ignoresCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    /// <summary>
    /// A full path written the one way a Mac would. Its disk takes é as one letter or as e with an accent, and shows
    /// everything under /Users again under /System/Volumes/Data, so without this one folder has several names.
    /// </summary>
    public static string OneName(string fullPath) => OperatingSystem.IsMacOS() ? OneNameOnMac(fullPath) : fullPath;

    internal static string OneNameOnMac(string fullPath)
    {
        const string again = "/System/Volumes/Data";
        var name = fullPath.Normalize();
        if (!name.StartsWith(again, StringComparison.OrdinalIgnoreCase))
            return name;
        return name.Length == again.Length ? "/" : name[again.Length] == '/' ? name[again.Length..] : name;
    }
}
