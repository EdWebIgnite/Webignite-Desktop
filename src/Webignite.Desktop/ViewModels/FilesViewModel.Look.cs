using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Files;
using Webignite.Desktop.Files;

namespace Webignite.Desktop.ViewModels;

// The look taken from the Files app (files-community/Files): Windows' own icons, the toolbar's state (what can be
// done to what is picked), the search that opens inside the address bar, the sort marks on the column headings,
// and the side list's folding headings and the place you're in.
public sealed partial class FilesViewModel
{
    /// <summary>Windows' icons and thumbnails for this page, let go with it.</summary>
    internal FileIconBook Icons { get; } = new();

    /// <summary>Something is picked, so Cut, Copy, Rename, Delete, Mail and Properties can be used.</summary>
    public bool HasPick => Selected.Count > 0;

    /// <summary>Windows' Properties box, for what is picked; only on Windows.</summary>
    public bool CanShowProperties => HasPick && OperatingSystem.IsWindows();

    private void PickStateChanged()
    {
        OnPropertyChanged(nameof(HasPick));
        OnPropertyChanged(nameof(CanShowProperties));
    }

    /// <summary>The search box shows in place of the address, from the magnifier at its end or Ctrl+F.</summary>
    [ObservableProperty] public partial bool IsSearchOpen { get; set; }

    [RelayCommand]
    private void OpenSearch() => IsSearchOpen = true;

    /// <summary>Leaving the box empty puts the address back.</summary>
    public void SearchLeft()
    {
        if (!IsSearching)
            IsSearchOpen = false;
    }

    /// <summary>The house at the start of the address: where Files starts, the client folders or Documents.</summary>
    [RelayCommand]
    private void GoHome() => GoTo(DefaultStart());

    /// <summary>Settings at the foot of the side list, opened at Files (folders, tags).</summary>
    [RelayCommand]
    private void OpenSettings() => services.Go.Settings("files");

    // The column headings show which one the list is sorted by, and which way.
    public bool SortedByName => Sort == FileSort.Name;
    public bool SortedByModified => Sort == FileSort.Modified;
    public bool SortedByKind => Sort == FileSort.Kind;
    public bool SortedBySize => Sort == FileSort.Size;
    public string SortMark => Descending ? "ChevronDown" : "ChevronUp";

    private void SortMarksChanged()
    {
        OnPropertyChanged(nameof(SortedByName));
        OnPropertyChanged(nameof(SortedByModified));
        OnPropertyChanged(nameof(SortedByKind));
        OnPropertyChanged(nameof(SortedBySize));
        OnPropertyChanged(nameof(SortMark));
    }

    public bool IsGrouped => Grouping != FileGrouping.None;

    /// <summary>A line icon's size in the thumbnails view, in step with the thumbnails' size.</summary>
    public double GridIconSize => Math.Round(ThumbnailSize * 0.55);

    /// <summary>The View button's icon: the layout in use.</summary>
    public string ViewIcon => View switch
    {
        FileView.Thumbnails => "Tiles",
        FileView.List => "Bullets",
        FileView.Columns => "Columns",
        _ => "Table",
    };

    [RelayCommand]
    private void SortDirection(string which) => Descending = which == "down";

    // The side list

    /// <summary>A heading folded or opened, kept for next time.</summary>
    internal void Fold(string heading, bool fold) =>
        services.Settings.Files = services.Settings.Files with { FoldedPlaces = PlaceFolding.Set(services.Settings.Files.FoldedPlaces, heading, fold) };

    internal bool IsFolded(string heading) => PlaceFolding.IsFolded(services.Settings.Files.FoldedPlaces, heading);

    /// <summary>The place you're in shows as picked in the side list.</summary>
    private void MarkPlace()
    {
        var here = Location;
        foreach (var place in Places.SelectMany(g => g.Places))
            place.IsCurrent = string.Equals(place.Path.TrimEnd('\\', '/'), here.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>On Windows, the usual folders and the drives take Windows' own icons, as in Explorer.</summary>
    private void FetchPlaceIcons()
    {
        if (!OperatingSystem.IsWindows())
            return;
        foreach (var place in Places.Where(g => g.Title is FolderHeading or DrivesHeading).SelectMany(g => g.Places))
            Icons.Fetch(FileIcons.ShellKey(place.Path, true, 32), place.Path, 32, thumbnail: false, icon => place.ShellIcon = icon);
    }

    internal const string ClientsHeading = "Clients";
    internal const string FavouritesHeading = "Favourites";
    internal const string TagsHeading = "Tags";
    internal const string FolderHeading = "Folders";
    internal const string DrivesHeading = "This PC";

    /// <summary>The line icon and its colour for one of the usual folders, where Windows' icon isn't there.</summary>
    internal static (string Icon, string Tone) UsualFolderLook(string name) => name switch
    {
        "Desktop" => ("Monitor", "FileIconDoc"),
        "Documents" => ("Quotes", "FileIconDoc"),
        "Downloads" => ("Download", "FileIconSheet"),
        "Pictures" => ("Picture", "FileIconPicture"),
        "Home" => ("Home", "FileIconDoc"),
        _ => ("Folder", "FolderIconLine"),
    };
}

/// <summary>
/// Windows' icons and thumbnails for one Files page: small icons for the lists, larger ones for the thumbnails
/// view, each kept in a small cache that lets go of the oldest when full (<see cref="BoundedCache{TKey, TValue}"/>),
/// fetched off the screen's thread only for rows on screen, and let go with the page. Nothing happens off Windows.
/// </summary>
internal sealed class FileIconBook : IDisposable
{
    // Small icons are about a kilobyte each; larger ones up to a quarter of a megabyte, so fewer are kept.
    private readonly BoundedCache<string, Bitmap> small;
    private readonly BoundedCache<string, Bitmap> large;
    private readonly Dictionary<string, List<Action<Bitmap>>> waiting = [];
    private bool disposed;

    public FileIconBook()
    {
        small = new(400, Dropped);
        large = new(60, Dropped);
    }

    // One the cache lets go of while the page is open may still be on screen in a row, so it is left for the
    // garbage collector; when the page goes, the rows have gone first and each picture is freed.
    private void Dropped(Bitmap picture)
    {
        if (disposed)
            Avalonia.Threading.Dispatcher.UIThread.Post(picture.Dispose, Avalonia.Threading.DispatcherPriority.Background);
    }

    public int Count => small.Count + large.Count;

    /// <summary>Calls <paramref name="ready"/> with the picture, at once when it is kept, else once Windows hands it over.</summary>
    public void Fetch(string key, string path, int pixels, bool thumbnail, Action<Bitmap> ready)
    {
        if (disposed || !OperatingSystem.IsWindows())
            return;
        var cache = pixels > 48 ? large : small;
        if (cache.TryGet(key, out var kept))
        {
            ready(kept);
            return;
        }
        if (waiting.TryGetValue(key, out var others))
        {
            others.Add(ready);
            return;
        }
        waiting[key] = [ready];
        FetchAsync(key, path, pixels, thumbnail, cache).Forget("Getting Windows' icon for a file");
    }

    private async Task FetchAsync(string key, string path, int pixels, bool thumbnail, BoundedCache<string, Bitmap> cache)
    {
        if (!OperatingSystem.IsWindows())
            return;
        var bitmap = await ShellIcons.GetAsync(path, pixels, thumbnail);
        var calls = waiting.Remove(key, out var found) ? found : [];
        if (bitmap is null)
            return;
        if (disposed)
        {
            bitmap.Dispose();
            return;
        }
        cache.Add(key, bitmap);
        foreach (var call in calls)
            call(bitmap);
    }

    /// <summary>Lets every picture go, once the rows showing them are gone.</summary>
    public void Dispose()
    {
        disposed = true;
        waiting.Clear();
        small.Clear();
        large.Clear();
    }
}
