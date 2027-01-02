using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using Webignite.Core.Writing;
using Webignite.Desktop.Controls;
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
        // And one dropped on a form is its results.
        FormsCard.AddHandler(DragDrop.DragOverEvent, (_, e) =>
        {
            if (!e.DataTransfer.Contains(DataFormat.File))
                return;
            e.DragEffects = FormAt(e.Source) is null ? DragDropEffects.None : DragDropEffects.Copy;
            e.Handled = true;
        });
        FormsCard.AddHandler(DragDrop.DropEvent, (_, e) =>
        {
            if (FormAt(e.Source) is { } form && e.DataTransfer.TryGetFiles()?.Select(f => f.TryGetLocalPath()).OfType<string>().FirstOrDefault() is { } file)
            {
                form.Attach(file).Forget("Attaching a form's results", tell: true);
                e.Handled = true;
            }
        });
    }

    // The editor of the meeting whose button was clicked.
    private static RichTextEditor? NotesOf(object? sender) =>
        (sender as Control)?.GetVisualAncestors().OfType<ContentControl>().FirstOrDefault(c => c.Content is SessionRow)?
            .GetVisualDescendants().OfType<RichTextEditor>().FirstOrDefault();

    private void NotesBold(object? sender, RoutedEventArgs e) => NotesOf(sender)?.ToggleBold();
    private void NotesItalic(object? sender, RoutedEventArgs e) => NotesOf(sender)?.ToggleItalic();
    private void NotesBullets(object? sender, RoutedEventArgs e) => NotesOf(sender)?.ToggleList(ListKind.Bullet);
    private void NotesNumbers(object? sender, RoutedEventArgs e) => NotesOf(sender)?.ToggleList(ListKind.Number);
    private void NotesAction(object? sender, RoutedEventArgs e) => NotesOf(sender)?.ToggleList(ListKind.Check);

    private static FormRow? FormAt(object? source) => (source as StyledElement)?.DataContext as FormRow;

    private void ResultsClicked(object? sender, RoutedEventArgs e) => AttachResults(FormAt(sender)).Forget("Attaching a form's results", tell: true);

    private async Task AttachResults(FormRow? form)
    {
        if (form is not null && await Picker.Files(this, $"Results of {form.Title}", many: false) is [var file, ..])
            await form.Attach(file);
    }

    private static NeedRow? NeedAt(object? source) => (source as StyledElement)?.DataContext as NeedRow;

    private void AttachClicked(object? sender, RoutedEventArgs e) => Attach((sender as Control)?.DataContext as NeedRow).Forget("Attaching what came in", tell: true);

    private async Task Attach(NeedRow? need)
    {
        if (need is not null && await Picker.Files(this, $"Attach to {need.Title}", many: true) is { Count: > 0 } files)
            need.Attach(files);
    }
}
