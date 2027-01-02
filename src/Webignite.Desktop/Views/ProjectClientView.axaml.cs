using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Webignite.Desktop.Files;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Views;

/// <summary>The Client tab of a project (<see cref="ProjectClientPart"/>).</summary>
public partial class ProjectClientView : UserControl
{
    public ProjectClientView()
    {
        InitializeComponent();
        // A file dropped on something that was needed is what came in.
        NeedsCard.AddHandler(DragDrop.DragOverEvent, (_, e) =>
        {
            if (!e.DataTransfer.Contains(DataFormat.File))
                return;
            e.DragEffects = NeedAt(e.Source) is null ? DragDropEffects.None : DragDropEffects.Copy;
            e.Handled = true;
        });
        NeedsCard.AddHandler(DragDrop.DropEvent, (_, e) =>
        {
            if (NeedAt(e.Source) is { } need && e.DataTransfer.TryGetFiles() is { } files)
            {
                need.Attach([.. files.Select(f => f.TryGetLocalPath()).OfType<string>()]);
                e.Handled = true;
            }
        });
    }

    private static NeedRow? NeedAt(object? source) => (source as StyledElement)?.DataContext as NeedRow;

    private void AttachClicked(object? sender, RoutedEventArgs e) => Attach((sender as Control)?.DataContext as NeedRow).Forget("Attaching what came in", tell: true);

    private async Task Attach(NeedRow? need)
    {
        if (need is not null && await Picker.Files(this, $"Attach to {need.Title}", many: true) is { Count: > 0 } files)
            need.Attach(files);
    }
}
