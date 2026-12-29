namespace Webignite.Core.Mail;

/// <summary>A mailbox's folders as they are told apart in a list to pick from: by name, and two with one name by the folder each is in.</summary>
public static class FolderLabels
{
    public static string Of(MailFolder folder, IReadOnlyCollection<MailFolder> all)
    {
        if (!all.Any(f => f.Path != folder.Path && f.Name.Equals(folder.Name, StringComparison.OrdinalIgnoreCase)))
            return folder.Name;
        var parent = FolderNames.Parent(folder.Path, folder.Separator);
        return parent.Length == 0 ? $"{folder.Name} (at the top)" : $"{folder.Name} (in {all.FirstOrDefault(f => f.Path == parent)?.Name ?? parent})";
    }

    /// <summary>The label for a path, or the path itself when no such folder is kept here.</summary>
    public static string Of(string path, IReadOnlyCollection<MailFolder> all) => all.FirstOrDefault(f => f.Path == path) is { } folder ? Of(folder, all) : path;
}
