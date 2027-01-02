namespace Webignite.Data;

/// <summary>
/// The places on this computer that are the person's own: Documents, Downloads, OneDrive, the client folders in
/// Projects, other programs' settings, and with them the saved passwords (<see cref="SecretStores"/>). Everything
/// that looks for one asks here, so that tests and the screenshot tool, which may run on a PC Ignis is used on, get
/// empty ones in a throwaway folder and can't read or change what is really there. Kept in an environment variable,
/// so a program started from a test gets the same.
/// </summary>
public static class OwnPlaces
{
    public const string EnvironmentVariable = "WEBIGNITE_STAND_IN_DIR";

    /// <summary>The folder that stands in for the person's own, or null in the app as people use it.</summary>
    public static string? StandIn => Environment.GetEnvironmentVariable(EnvironmentVariable) is { Length: > 0 } folder ? folder : null;

    /// <summary>One of the person's folders, as <see cref="Environment.GetFolderPath(Environment.SpecialFolder)"/> gives it.</summary>
    public static string Folder(Environment.SpecialFolder which)
    {
        if (StandIn is not { } standIn)
            return Environment.GetFolderPath(which);
        return Directory.CreateDirectory(which == Environment.SpecialFolder.UserProfile ? standIn : Path.Combine(standIn, which.ToString())).FullName;
    }

    /// <summary>The OneDrive folder when it's set up on this PC.</summary>
    public static string? OneDrive() =>
        StandIn is null && Environment.GetEnvironmentVariable("OneDrive") is { Length: > 0 } folder && Directory.Exists(folder) ? folder : null;

    /// <summary>Where client work is usually kept, whether or not it is there: C:\Projects, or Projects in the home folder on a Mac.</summary>
    public static string? Projects() =>
        StandIn is { } standIn ? Path.Combine(standIn, "Projects")
        : OperatingSystem.IsWindows() ? @"C:\Projects"
        : OperatingSystem.IsMacOS() ? Path.Combine(Folder(Environment.SpecialFolder.UserProfile), "Projects")
        : null;

    /// <summary>
    /// For tests and tools, before anything else: from here on this program has a data folder and a person's places of
    /// its own, both empty and deleted when it ends. Returns the folder they are in.
    /// </summary>
    public static string UseThrowaway(string name)
    {
        var folder = Directory.CreateTempSubdirectory(name).FullName;
        Environment.SetEnvironmentVariable(EnvironmentVariable, Directory.CreateDirectory(Path.Combine(folder, "pc")).FullName);
        Environment.SetEnvironmentVariable(DataPaths.EnvironmentVariable, Directory.CreateDirectory(Path.Combine(folder, "data")).FullName);
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            try
            {
                Directory.Delete(folder, recursive: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // A file in it is still open; it is in the temp folder either way.
            }
        };
        return folder;
    }
}
