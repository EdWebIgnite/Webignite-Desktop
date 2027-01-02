using Webignite.Core.Tools;

namespace Webignite.Desktop.Files;

/// <summary>
/// The programs on this computer, as its own menu has them: the Start menu's shortcuts on Windows, the Applications
/// folders on a Mac. Only names and places are read; nothing is opened. Read when a program is being added, never at start-up.
/// </summary>
public static class InstalledPrograms
{
    public static IReadOnlyList<FoundProgram> Find() => Launcher.Offered(OperatingSystem.IsWindows() ? StartMenu() : OperatingSystem.IsMacOS() ? Applications() : []);

    private static readonly EnumerationOptions Everywhere = new() { RecurseSubdirectories = true, IgnoreInaccessible = true, MaxRecursionDepth = 4 };

    private static IEnumerable<FoundProgram> StartMenu() =>
        ((Environment.SpecialFolder[])[Environment.SpecialFolder.Programs, Environment.SpecialFolder.CommonPrograms])
            .Select(Webignite.Data.OwnPlaces.Folder).Where(Directory.Exists)
            .SelectMany(folder => Directory.EnumerateFiles(folder, "*.*", Everywhere))
            .Where(f => f.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".appref-ms", StringComparison.OrdinalIgnoreCase))
            .Select(f => new FoundProgram(Launcher.NameOf(f, LaunchKind.Program), f));

    // An application on a Mac is a folder ending in .app; what is inside one isn't another program.
    private static IEnumerable<FoundProgram> Applications() =>
        ((string[])["/Applications", "/Applications/Utilities", "/System/Applications", "/System/Applications/Utilities",
            Path.Combine(Webignite.Data.OwnPlaces.Folder(Environment.SpecialFolder.UserProfile), "Applications")])
            .Where(Directory.Exists).SelectMany(folder => Directory.EnumerateDirectories(folder, "*.app"))
            .Select(f => new FoundProgram(Launcher.NameOf(f, LaunchKind.Program), f));
}
