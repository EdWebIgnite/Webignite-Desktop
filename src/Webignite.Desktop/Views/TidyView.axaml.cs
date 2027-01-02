using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Webignite.Desktop.Files;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Views;

/// <summary>Folder tidy-up: loose files, each with the folder it looks to belong in, and the person's own rules.</summary>
public partial class TidyView : UserControl
{
    public TidyView() => InitializeComponent();

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        // After whoever opened it has had the chance to name a folder.
        Avalonia.Threading.Dispatcher.UIThread.Post(() => (DataContext as TidyToolViewModel)?.Start());
    }

    private void BrowseFolder(object? sender, RoutedEventArgs e) => PickAsync("The folder to tidy", folder => (DataContext as TidyToolViewModel)?.StartTidy(folder))
        .Forget("Picking a folder to tidy", tell: true);

    private void PickRuleFolder(object? sender, RoutedEventArgs e) => PickAsync("The folder they go to", folder =>
    {
        if (DataContext is TidyToolViewModel model)
            model.RuleFolder = folder;
    }).Forget("Picking a folder for a rule", tell: true);

    private void PickPlace(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: TidyFileView file })
            PickAsync($"Where {file.Name} goes", file.Pick).Forget("Picking a folder for a file", tell: true);
    }

    private async Task PickAsync(string title, Action<string> picked)
    {
        if (await Picker.Folder(this, title) is { } folder)
            picked(folder);
    }
}
