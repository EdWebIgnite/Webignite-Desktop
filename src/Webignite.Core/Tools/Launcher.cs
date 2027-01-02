using Webignite.Core.Projects;

namespace Webignite.Core.Tools;

public enum LaunchKind { Program, Folder, Website }

/// <summary>Something the person opens from Ignis: a program or file, a folder or a website, with the name they gave it.</summary>
public sealed record LaunchItem(string Id, string Name, string Target, LaunchKind Kind);

/// <summary>The launcher's list, in the person's order. Kept on this PC, as programs and folders differ from one to the next.</summary>
public sealed record LauncherSettings
{
    public IReadOnlyList<LaunchItem> Items { get; init; } = [];
}

/// <summary>A program found on the computer, to pick from.</summary>
public sealed record FoundProgram(string Name, string Path);

/// <summary>The launcher's rules: what can be added, what it's called, and the order.</summary>
public static class Launcher
{
    public static (LauncherSettings? Changed, string Problem) AddWebsite(LauncherSettings list, string typed, string id)
    {
        if (ProjectOverview.Address(typed) is not { } address)
            return (null, "That isn't a web address. Try something like fnb.co.za.");
        var host = new Uri(address).Host;
        return Add(list, new LaunchItem(id, host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? host[4..] : host, address, LaunchKind.Website));
    }

    public static (LauncherSettings? Changed, string Problem) AddPath(LauncherSettings list, string path, LaunchKind kind, string id) =>
        Add(list, new LaunchItem(id, NameOf(path, kind), path, kind));

    private static (LauncherSettings? Changed, string Problem) Add(LauncherSettings list, LaunchItem item) =>
        list.Items.FirstOrDefault(i => i.Kind == item.Kind && string.Equals(i.Target.TrimEnd('/', '\\'), item.Target.TrimEnd('/', '\\'), StringComparison.OrdinalIgnoreCase)) is { } there
            ? (null, $"It's already here, as {there.Name}.")
            : (list with { Items = [.. list.Items, item] }, "");

    /// <summary>"C:\Program Files\Figma\Figma.exe" is Figma; a folder is its own name, and a whole drive its letter.</summary>
    public static string NameOf(string path, LaunchKind kind)
    {
        var trimmed = path.TrimEnd('/', '\\');
        var name = trimmed[(trimmed.LastIndexOfAny(['/', '\\']) + 1)..];
        if (kind == LaunchKind.Program)
            foreach (var ending in (string[])[".exe", ".lnk", ".app", ".url", ".appref-ms"])
                if (name.Length > ending.Length && name.EndsWith(ending, StringComparison.OrdinalIgnoreCase))
                    return name[..^ending.Length];
        return name.Length > 0 ? name : path;
    }

    /// <summary>A new name; an empty one keeps the old.</summary>
    public static LauncherSettings Rename(LauncherSettings list, string id, string name) => string.IsNullOrWhiteSpace(name) ? list
        : list with { Items = [.. list.Items.Select(i => i.Id == id ? i with { Name = name.Trim() } : i)] };

    public static LauncherSettings Remove(LauncherSettings list, string id) => list with { Items = [.. list.Items.Where(i => i.Id != id)] };

    /// <summary>One removed put back where it was; one that is there already stays as it is.</summary>
    public static LauncherSettings PutBack(LauncherSettings list, LaunchItem item, int at)
    {
        if (list.Items.Any(i => i.Id == item.Id))
            return list;
        var items = list.Items.ToList();
        items.Insert(Math.Clamp(at, 0, items.Count), item);
        return list with { Items = items };
    }

    /// <summary>Moves one a place up (-1) or down (+1); at the end it stays.</summary>
    public static LauncherSettings Move(LauncherSettings list, string id, int by)
    {
        var items = list.Items.ToList();
        var at = items.FindIndex(i => i.Id == id);
        if (at < 0 || at + by < 0 || at + by >= items.Count)
            return list;
        (items[at], items[at + by]) = (items[at + by], items[at]);
        return list with { Items = items };
    }

    // What a program's menu folder holds beside the program itself.
    private static readonly string[] NotPrograms = ["uninstall", "readme", "read me", "release notes", "documentation", "manual", "licence", "license", "website", "web site"];

    /// <summary>The programs worth offering, by name, each once: uninstallers, readmes and links to websites left out.</summary>
    public static IReadOnlyList<FoundProgram> Offered(IEnumerable<FoundProgram> found) =>
        [.. found.Where(p => p.Name.Length > 0 && !NotPrograms.Any(n => p.Name.Contains(n, StringComparison.OrdinalIgnoreCase)))
            .DistinctBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)];
}
