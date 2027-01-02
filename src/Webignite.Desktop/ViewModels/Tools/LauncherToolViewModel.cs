using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Tools;
using Webignite.Desktop.Files;

namespace Webignite.Desktop.ViewModels;

/// <summary>
/// Programs, folders and websites the person opens often, a click each. Programs and files open as from the desktop,
/// folders on Files in Ignis, websites in their own browser. The list is this PC's; the rules are <see cref="Launcher"/>.
/// </summary>
public sealed partial class LauncherToolViewModel : ViewModelBase, IDisposable
{
    private readonly AppServices services;

    public LauncherToolViewModel(AppServices services)
    {
        this.services = services;
        services.LauncherChanged += Show;
        Show();
    }

    public ObservableCollection<LaunchRow> Items { get; } = [];
    public bool IsEmpty => Items.Count == 0;

    [ObservableProperty] public partial string NewSite { get; set; } = "";
    [ObservableProperty] public partial string Message { get; private set; } = "";

    /// <summary>Programs found on this PC, while one is being picked.</summary>
    [ObservableProperty] public partial bool IsPicking { get; set; }
    [ObservableProperty] public partial string Search { get; set; } = "";
    [ObservableProperty] public partial string PickingText { get; private set; } = "";
    public ObservableCollection<FoundProgram> Programs { get; } = [];

    private IReadOnlyList<FoundProgram> found = [];

    private void Show()
    {
        var items = services.Settings.Launcher.Items;
        // A row whose name is being typed stays as it is.
        if (Items.Select(r => r.Item).SequenceEqual(items))
            return;
        foreach (var row in Items)
            row.Dispose();
        Items.Clear();
        foreach (var item in items)
            Items.Add(new LaunchRow(item, this));
        OnPropertyChanged(nameof(IsEmpty));
    }

    private void Change(Func<LauncherSettings, LauncherSettings> change)
    {
        services.Settings.Launcher = change(services.Settings.Launcher);
        services.TellLauncherChanged();
    }

    private bool Take((LauncherSettings? Changed, string Problem) result)
    {
        Message = result.Problem;
        if (result.Changed is not { } changed)
            return false;
        Change(_ => changed);
        return true;
    }

    [RelayCommand]
    private void AddSite()
    {
        if (Take(Launcher.AddWebsite(services.Settings.Launcher, NewSite, NewId())))
            NewSite = "";
    }

    public void AddFolder(string path) => Take(Launcher.AddPath(services.Settings.Launcher, path, LaunchKind.Folder, NewId()));

    public void AddProgram(string path)
    {
        if (Take(Launcher.AddPath(services.Settings.Launcher, path, LaunchKind.Program, NewId())))
            StopPicking();
    }

    private static string NewId() => Guid.NewGuid().ToString("N")[..12];

    /// <summary>Lists the programs on this PC to pick from, read off the screen's thread.</summary>
    [RelayCommand]
    private async Task PickProgram()
    {
        IsPicking = true;
        Message = Search = "";
        PickingText = "Looking for your programs…";
        found = await Task.Run(InstalledPrograms.Find);
        PickingText = found.Count == 0 ? "No programs were found. Browse for one instead." : "";
        OnSearchChanged("");
    }

    partial void OnSearchChanged(string value)
    {
        Programs.Clear();
        foreach (var program in found.Where(p => p.Name.Contains(value.Trim(), StringComparison.CurrentCultureIgnoreCase)))
            Programs.Add(program);
    }

    [RelayCommand]
    private void AddFound(FoundProgram program) => AddProgram(program.Path);

    [RelayCommand]
    private void StopPicking()
    {
        IsPicking = false;
        found = [];
        Programs.Clear();
    }

    internal void Open(LaunchItem item)
    {
        Message = "";
        try
        {
            switch (item.Kind)
            {
                case LaunchKind.Website:
                    AppServices.OpenInBrowser(new Uri(item.Target)).Forget("Opening a website", tell: true);
                    break;
                case LaunchKind.Folder when !Directory.Exists(item.Target):
                case LaunchKind.Program when !File.Exists(item.Target) && !Directory.Exists(item.Target):
                    Message = $"{item.Name} isn't there any more. Remove it, or add it again from its new place.";
                    break;
                case LaunchKind.Folder:
                    services.Go.Folder(item.Target);
                    services.Go.MainToFront();
                    break;
                default:
                    FileOps.Open(item.Target);
                    break;
            }
        }
        // Windows' own "no" (the person said no to running it as administrator, nothing opens such a file).
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or UriFormatException)
        {
            Message = $"{item.Name} didn't open: {e.Message}";
        }
    }

    internal void Rename(LaunchItem item, string name) => Change(l => Launcher.Rename(l, item.Id, name));

    internal void Move(LaunchItem item, int by) => Change(l => Launcher.Move(l, item.Id, by));

    internal void Remove(LaunchItem item)
    {
        var at = services.Settings.Launcher.Items.ToList().FindIndex(i => i.Id == item.Id);
        Change(l => Launcher.Remove(l, item.Id));
        services.OfferUndo($"Removed {item.Name}", () => Change(l => Launcher.PutBack(l, item, at)));
    }

    public void Dispose()
    {
        services.LauncherChanged -= Show;
        foreach (var row in Items)
            row.Dispose();
    }
}

/// <summary>One of the launcher's buttons: its own icon where Windows has one, else a line icon for its kind.</summary>
public sealed partial class LaunchRow : ViewModelBase, IDisposable
{
    private readonly LauncherToolViewModel owner;
    private bool gone;

    public LaunchRow(LaunchItem item, LauncherToolViewModel owner)
    {
        Item = item;
        this.owner = owner;
        Name = item.Name;
        if (OperatingSystem.IsWindows() && item.Kind == LaunchKind.Program)
            ReadIcon().Forget("Reading a program's icon");
    }

    public LaunchItem Item { get; }
    public string Target => Item.Target;
    public bool IsProgram => Item.Kind == LaunchKind.Program;
    public bool IsFolder => Item.Kind == LaunchKind.Folder;
    public bool IsWebsite => Item.Kind == LaunchKind.Website;

    [ObservableProperty] public partial string Name { get; set; }
    [ObservableProperty] public partial bool IsRenaming { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPicture))]
    public partial WriteableBitmap? Picture { get; private set; }

    public bool HasPicture => Picture is not null;

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private async Task ReadIcon()
    {
        var picture = await ShellIcons.GetAsync(Item.Target, 48, thumbnail: false);
        if (gone)
            picture?.Dispose();
        else
            Picture = picture;
    }

    [RelayCommand]
    private void Open() => owner.Open(Item);

    [RelayCommand]
    private void Rename() => IsRenaming = true;

    /// <summary>The new name kept, as typed; an empty one leaves the old.</summary>
    [RelayCommand]
    private void Renamed()
    {
        if (!IsRenaming)
            return;
        IsRenaming = false;
        if (string.IsNullOrWhiteSpace(Name))
            Name = Item.Name;
        else if (Name.Trim() != Item.Name)
            owner.Rename(Item, Name);
    }

    [RelayCommand]
    private void MoveUp() => owner.Move(Item, -1);

    [RelayCommand]
    private void MoveDown() => owner.Move(Item, +1);

    [RelayCommand]
    private void Remove() => owner.Remove(Item);

    public void Dispose()
    {
        gone = true;
        Picture?.Dispose();
        Picture = null;
    }
}
