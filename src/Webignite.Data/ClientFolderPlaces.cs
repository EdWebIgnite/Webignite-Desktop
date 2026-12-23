using Webignite.Core.Files;

namespace Webignite.Data;

/// <summary>
/// Where client folders are on this PC: the main client folder and the folders in it. Shared by the Files page and
/// the connector, so Claude and ChatGPT find a client's folder where Eddie does.
/// </summary>
public static class ClientFolderPlaces
{
    /// <summary>The main client folder: the one chosen in Settings if it is there, else C:\Projects\Clients or C:\Projects (in the home folder on a Mac).</summary>
    public static string? Root(FileSettings settings)
    {
        if (!string.IsNullOrWhiteSpace(settings.ClientRoot) && Directory.Exists(settings.ClientRoot))
            return settings.ClientRoot;
        var projects = OperatingSystem.IsWindows() ? @"C:\Projects"
            : OperatingSystem.IsMacOS() ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Projects")
            : null;
        if (projects is null)
            return null;
        var clients = Path.Combine(projects, "Clients");
        return Directory.Exists(clients) ? clients : Directory.Exists(projects) ? projects : null;
    }

    /// <summary>The folders a client's could be: those in the main client folder, and those kept together for direct clients.</summary>
    public static IReadOnlyList<string> Choices(FileSettings settings)
    {
        if (Root(settings) is not { } root)
            return [];
        var direct = WorkFolders.DirectPath(root, settings);
        return direct is not null && Directory.Exists(direct) ? [.. Folders(root), .. Folders(direct)] : Folders(root);
    }

    /// <summary>The folders directly in a folder, or none when it can't be read.</summary>
    public static IReadOnlyList<string> Folders(string folder)
    {
        try
        {
            return [.. Directory.EnumerateDirectories(folder)];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}
