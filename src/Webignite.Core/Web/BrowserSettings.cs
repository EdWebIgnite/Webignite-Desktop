namespace Webignite.Core.Web;

/// <summary>A site kept in the Browser's bookmarks: its name as shown, and its address.</summary>
public sealed record Bookmark(string Title, string Address);

/// <summary>
/// What the Browser keeps between windows: the bookmarks, in the order the person left them, and whether the tabs
/// down the side are put away. Setting <c>browser</c>.
/// </summary>
public sealed record BrowserSettings
{
    public IReadOnlyList<Bookmark> Bookmarks { get; init; } = [];

    /// <summary>The tabs down the side are hidden, leaving the page the whole width.</summary>
    public bool TabsHidden { get; init; }

    /// <summary>The most bookmarks kept.</summary>
    public const int MostBookmarks = 200;

    /// <summary>Whether this page is in the bookmarks: the same address, ignoring case in the host and a slash at the end.</summary>
    public bool Has(string? address) => address is not null && Key(address) is { } key && Bookmarks.Any(b => Key(b.Address) == key);

    /// <summary>
    /// The page added at the end of the bookmarks, named by its title (or its host when it has none). One already
    /// there keeps its place and takes the new name. Only web pages can be kept.
    /// </summary>
    public BrowserSettings Keep(string? title, string address)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
            return this;
        var name = string.IsNullOrWhiteSpace(title) ? Host(uri) : title.Trim();
        var key = Key(address);
        if (Bookmarks.Any(b => Key(b.Address) == key))
            return this with { Bookmarks = [.. Bookmarks.Select(b => Key(b.Address) == key ? b with { Title = name } : b)] };
        if (Bookmarks.Count >= MostBookmarks)
            return this;
        return this with { Bookmarks = [.. Bookmarks, new Bookmark(name, uri.AbsoluteUri)] };
    }

    /// <summary>There is no room for another bookmark.</summary>
    public bool IsFull => Bookmarks.Count >= MostBookmarks;

    /// <summary>Where a page is among the bookmarks, or -1.</summary>
    public int PlaceOf(string address) => Bookmarks.ToList().FindIndex(b => Key(b.Address) == Key(address));

    /// <summary>A bookmark taken out put back where it was.</summary>
    public BrowserSettings PutBack(Bookmark bookmark, int place)
    {
        if (Has(bookmark.Address))
            return this;
        var all = Bookmarks.ToList();
        all.Insert(Math.Clamp(place, 0, all.Count), bookmark);
        return this with { Bookmarks = all };
    }

    /// <summary>The page taken out of the bookmarks.</summary>
    public BrowserSettings Drop(string address)
    {
        var key = Key(address);
        return this with { Bookmarks = [.. Bookmarks.Where(b => Key(b.Address) != key)] };
    }

    /// <summary>A bookmark renamed; an empty name puts its host back.</summary>
    public BrowserSettings Rename(string address, string title)
    {
        var key = Key(address);
        return this with
        {
            Bookmarks = [.. Bookmarks.Select(b => Key(b.Address) != key ? b
                : b with { Title = string.IsNullOrWhiteSpace(title) && Uri.TryCreate(b.Address, UriKind.Absolute, out var uri) ? Host(uri) : title.Trim() })],
        };
    }

    // "karoocoffee.co.za" for https://www.karoocoffee.co.za/.
    private static string Host(Uri uri) => uri.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? uri.Host[4..] : uri.Host;

    // The same page whatever the case of its host and a slash at its end; the path and query stay as they are.
    private static string? Key(string address) =>
        Uri.TryCreate(address, UriKind.Absolute, out var uri)
            ? $"{uri.Scheme}://{uri.Host.ToLowerInvariant()}{(uri.IsDefaultPort ? "" : ":" + uri.Port.ToString(System.Globalization.CultureInfo.InvariantCulture))}{uri.PathAndQuery.TrimEnd('/')}"
            : null;
}
