namespace Webignite.Core.Files;

/// <summary>The colour an icon takes when Windows can't give its own: one per kind of file, never red or green.</summary>
public enum IconTone
{
    Folder,
    Picture,
    Document,
    Pdf,
    Sheet,
    Slides,
    Media,
    Archive,
    Code,
    Plain,
}

/// <summary>
/// The line icon (a name in Styles/Icons.axaml) and colour a file or folder shows with, when Windows' own icon
/// isn't there (on another system, or while it is still being fetched).
/// </summary>
public static class FileIcons
{
    public static (string Icon, IconTone Tone) For(string name, bool isFolder) => FileKinds.Of(name, isFolder) switch
    {
        "Folder" => ("Folder", IconTone.Folder),
        "Picture" or "Design" => ("Picture", IconTone.Picture),
        "PDF" => ("PdfFile", IconTone.Pdf),
        "Word document" or "Mail" => ("Quotes", IconTone.Document),
        "Spreadsheet" => ("Table", IconTone.Sheet),
        "Presentation" => ("Reports", IconTone.Slides),
        "Video" => ("Camera", IconTone.Media),
        "Music" => ("Play", IconTone.Media),
        "Zip" => ("Archive", IconTone.Archive),
        "Code" or "Web page" => ("Code", IconTone.Code),
        "Text" => ("Notes", IconTone.Plain),
        "Shortcut" => ("Link", IconTone.Plain),
        "Program" => ("Tools", IconTone.Plain),
        _ => ("Quotes", IconTone.Plain),
    };

    /// <summary>The palette brush for a tone, e.g. FileIconPdf.</summary>
    public static string Brush(IconTone tone) => tone switch
    {
        IconTone.Folder => "FolderIconLine",
        IconTone.Picture => "FileIconPicture",
        IconTone.Document => "FileIconDoc",
        IconTone.Pdf => "FileIconPdf",
        IconTone.Sheet => "FileIconSheet",
        IconTone.Slides => "FileIconSlides",
        IconTone.Media => "FileIconMedia",
        IconTone.Archive => "FileIconArchive",
        IconTone.Code => "FileIconCode",
        _ => "Muted",
    };

    /// <summary>
    /// What Windows' icon for a file is kept under, so files that look the same share one picture: most files of a
    /// kind have the same icon, so their ending is enough; programs, shortcuts, icons and folders (which can carry an
    /// icon of their own, such as Downloads) are kept one by one. Pixels are part of the key, as each size is a picture.
    /// </summary>
    public static string ShellKey(string path, bool isFolder, int pixels)
    {
        var size = pixels.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (isFolder)
            return "folder|" + path.TrimEnd('\\', '/').ToUpperInvariant() + "|" + size;
        var ending = System.IO.Path.GetExtension(path).ToUpperInvariant();
        return ending is "" or ".EXE" or ".LNK" or ".ICO" or ".URL" or ".MSI" or ".APPREF-MS"
            ? "file|" + path.ToUpperInvariant() + "|" + size
            : "kind|" + ending + "|" + size;
    }

    /// <summary>The key for a picture's own thumbnail, which changes when the file does.</summary>
    public static string ThumbnailKey(string path, DateTime modified, int pixels) =>
        "thumb|" + path.ToUpperInvariant() + "|" + modified.Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture)
        + "|" + pixels.ToString(System.Globalization.CultureInfo.InvariantCulture);
}

/// <summary>
/// A small store that keeps at most a set number of things, letting go of the one used longest ago when full. What
/// is let go is handed to <c>dropped</c>, e.g. to free a picture. Not for sharing between threads.
/// </summary>
public sealed class BoundedCache<TKey, TValue>(int capacity, Action<TValue>? dropped = null) where TKey : notnull
{
    private readonly Dictionary<TKey, LinkedListNode<(TKey Key, TValue Value)>> index = [];
    private readonly LinkedList<(TKey Key, TValue Value)> order = new();

    public int Capacity { get; } = capacity > 0 ? capacity : throw new ArgumentOutOfRangeException(nameof(capacity));

    public int Count => index.Count;

    public bool TryGet(TKey key, out TValue value)
    {
        if (index.TryGetValue(key, out var node))
        {
            order.Remove(node);
            order.AddFirst(node);
            value = node.Value.Value;
            return true;
        }
        value = default!;
        return false;
    }

    public void Add(TKey key, TValue value)
    {
        if (index.TryGetValue(key, out var old))
        {
            order.Remove(old);
            index.Remove(key);
            if (!EqualityComparer<TValue>.Default.Equals(old.Value.Value, value))
                dropped?.Invoke(old.Value.Value);
        }
        index[key] = order.AddFirst((key, value));
        while (index.Count > Capacity && order.Last is { } last)
        {
            order.RemoveLast();
            index.Remove(last.Value.Key);
            dropped?.Invoke(last.Value.Value);
        }
    }

    /// <summary>Lets go of everything.</summary>
    public void Clear()
    {
        var all = order.Select(n => n.Value).ToList();
        order.Clear();
        index.Clear();
        if (dropped is not null)
            foreach (var value in all)
                dropped(value);
    }
}

/// <summary>Which headings in Files' side list are folded up, kept in <see cref="FileSettings.FoldedPlaces"/>.</summary>
public static class PlaceFolding
{
    public static bool IsFolded(IReadOnlyList<string> folded, string heading) =>
        folded.Contains(heading, StringComparer.OrdinalIgnoreCase);

    /// <summary>The list with the heading folded or opened, each heading at most once.</summary>
    public static IReadOnlyList<string> Set(IReadOnlyList<string> folded, string heading, bool fold)
    {
        var rest = folded.Where(h => !string.Equals(h, heading, StringComparison.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase);
        return fold ? [.. rest, heading] : [.. rest];
    }
}
