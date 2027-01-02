using Avalonia.Controls;
using Avalonia.Interactivity;
using Webignite.Desktop.Files;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Views;

/// <summary>Programs, folders and websites to open from Ignis, and adding to them.</summary>
public partial class LauncherView : UserControl
{
    public LauncherView() => InitializeComponent();

    private LauncherToolViewModel? Tool => DataContext as LauncherToolViewModel;

    private void NameLeft(object? sender, RoutedEventArgs e) => ((sender as Control)?.DataContext as LaunchRow)?.RenamedCommand.Execute(null);

    private void AddFolder(object? sender, RoutedEventArgs e) => PickFolder().Forget("Picking a folder to open", tell: true);

    private void BrowseProgram(object? sender, RoutedEventArgs e) => PickFile().Forget("Picking a program to open", tell: true);

    private async Task PickFolder()
    {
        if (await Picker.Folder(this, "Pick a folder to open from here") is { } folder)
            Tool?.AddFolder(folder);
    }

    private async Task PickFile()
    {
        if (await Picker.Files(this, "Pick a program or a file to open from here") is [var file, ..])
            Tool?.AddProgram(file);
    }
}
