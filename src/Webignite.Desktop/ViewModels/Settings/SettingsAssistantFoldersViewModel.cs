using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Mail;
using Webignite.Data;

namespace Webignite.Desktop.ViewModels;

// Settings, Claude and ChatGPT: the folders they may attach files from and save attachments into.
public sealed partial class SettingsAssistantFoldersViewModel(AppServices services) : ViewModelBase
{
    public ObservableCollection<AssistantFolderRow> Rows { get; } = [];

    [ObservableProperty] public partial bool HasNone { get; set; } = true;

    [ObservableProperty] public partial string Message { get; set; } = "";

    /// <summary>What the main client folder adds: it always counts, so a client's files can be attached.</summary>
    [ObservableProperty] public partial string ClientFolderNote { get; set; } = "";

    public void Load()
    {
        Rows.Clear();
        foreach (var folder in services.Settings.AssistantFolders.Folders)
            Rows.Add(new AssistantFolderRow(folder, this));
        HasNone = Rows.Count == 0;
        ClientFolderNote = Files.FileOps.ClientRoot(services.Settings.Files) is { } root
            ? $"Your client folders ({root}) always count, so they can use a client's files too."
            : "Once client folders are set up (Files, above), those count too.";
    }

    /// <summary>Adds a folder picked in Settings, unless it lets in too much or holds Ignis's own data.</summary>
    public void Add(string folder)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (AssistantFiles.WhyNotFolder(folder, home, DataPaths.Home()) is { } problem)
        {
            Message = problem;
            return;
        }
        var full = Path.GetFullPath(folder.Trim());
        var now = services.Settings.AssistantFolders;
        if (AssistantFiles.IsInside(full, now.Folders))
        {
            Message = "That folder is already in, or inside one that is.";
            return;
        }
        // A folder that takes in ones already listed stands for them.
        services.Settings.AssistantFolders = now with { Folders = [.. now.Folders.Where(f => !AssistantFiles.IsInside(f, [full])), full] };
        Message = "";
        Load();
    }

    internal void Remove(AssistantFolderRow row)
    {
        var now = services.Settings.AssistantFolders;
        services.Settings.AssistantFolders = now with { Folders = [.. now.Folders.Where(f => !string.Equals(f, row.Folder, StringComparison.OrdinalIgnoreCase))] };
        Message = "";
        Load();
    }
}

/// <summary>One folder assistants may use, with a way to take it off.</summary>
public sealed partial class AssistantFolderRow(string folder, SettingsAssistantFoldersViewModel owner) : ViewModelBase
{
    public string Folder => folder;

    [RelayCommand]
    private void Remove() => owner.Remove(this);
}
