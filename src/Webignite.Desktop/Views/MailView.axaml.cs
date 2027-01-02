using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using TheArtOfDev.HtmlRenderer.Avalonia;
using Webignite.Core.Mail;
using Webignite.Desktop.Controls;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Views;

public partial class MailView : FullBleedView
{
    public MailView()
    {
        InitializeComponent();
        Looks.Attach(this, "Mail");
        MailList.Attach(MessageList, () => Mail);
        WireMailboxDrag();
    }

    private MailViewModel? Mail => DataContext as MailViewModel;

    // The open mail's place is said after every layout, so the ribbon's buttons follow a dragged line, a folded pane or a
    // new window size.
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        LayoutUpdated += SayWhereReaderIs;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        LayoutUpdated -= SayWhereReaderIs;
        base.OnDetachedFromVisualTree(e);
    }

    private void SayWhereReaderIs(object? sender, EventArgs e)
    {
        if (Mail is not { } mail)
            return;
        double? left = ReaderPane.IsEffectivelyVisible && TopLevel.GetTopLevel(this) is { } window ? ReaderPane.TranslatePoint(default, window)?.X : null;
        if (left is { } now && mail.ReaderLeft is { } was ? Math.Abs(now - was) >= 0.5 : left != mail.ReaderLeft)
            mail.ReaderLeft = left;
    }

    // The menu's clipboard, Save box and Select all belong to the window and the list, so they're handed in here.
    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (Mail is { } mail)
            MailList.HandIn(this, mail, MessageList);
    }

    private void PaneResized(string pane, double width) => Mail?.Panels.Resized(pane, width);

    // Dragging mail onto a folder moves it; onto a category puts it in that category; onto Important marks it.

    private static MailDrag? Dragged(DragEventArgs e) => MailList.Dragged(e);

    private void FolderDragOver(object? sender, DragEventArgs e)
    {
        var folder = (sender as Control)?.DataContext as FolderNodeViewModel;
        var ok = folder is not null && Dragged(e) is { } drag && (folder.Kind switch
        {
            FolderKind.Folder => drag.Mail.Any(m => m.AccountId == folder.Mailbox.Id && m.Folder != folder.Path),
            FolderKind.Important => true,
            _ => false,
        });
        e.DragEffects = ok ? (folder!.Kind == FolderKind.Folder ? DragDropEffects.Move : DragDropEffects.Link) : DragDropEffects.None;
        if (folder is not null)
            folder.IsDropTarget = ok;
        // Mail held over a folded folder drops the folders inside it down, so it can go into one of them.
        if (folder is { ShowsFolded: true } && Dragged(e) is not null)
            folder.ToggleFolderFoldCommand.Execute(null);
        e.Handled = true;
    }

    /// <summary>Mail dragged over a mailbox's folded Folders row opens it, so the mail can go into one of them.</summary>
    private void OwnFoldersDragOver(object? sender, DragEventArgs e)
    {
        e.DragEffects = DragDropEffects.None;
        e.Handled = true;
        if ((sender as Control)?.DataContext is MailboxNodeViewModel { IsOwnFolded: true } mailbox && Dragged(e) is not null)
            mailbox.ToggleOwnFoldCommand.Execute(null);
    }

    private void FolderDragLeave(object? sender, DragEventArgs e)
    {
        if ((sender as Control)?.DataContext is FolderNodeViewModel folder)
            folder.IsDropTarget = false;
    }

    private void FolderDrop(object? sender, DragEventArgs e)
    {
        if ((sender as Control)?.DataContext is not FolderNodeViewModel folder || Mail is not { } mail || Dragged(e) is not { } drag)
            return;
        folder.IsDropTarget = false;
        e.Handled = true;
        if (folder.Kind == FolderKind.Important)
            mail.SetImportant(drag.Mail, true).Forget("Marking mail important");
        else if (folder.Kind == FolderKind.Folder)
            mail.MoveTo(folder, drag.Mail).Forget("Moving mail");
    }

    private void CategoryDragOver(object? sender, DragEventArgs e)
    {
        var category = (sender as Control)?.DataContext as CategoryNodeViewModel;
        var ok = category is not null && Dragged(e) is not null;
        e.DragEffects = ok ? DragDropEffects.Link : DragDropEffects.None;
        if (category is not null)
            category.IsDropTarget = ok;
        e.Handled = true;
    }

    private void CategoryDragLeave(object? sender, DragEventArgs e)
    {
        if ((sender as Control)?.DataContext is CategoryNodeViewModel category)
            category.IsDropTarget = false;
    }

    private void CategoryDrop(object? sender, DragEventArgs e)
    {
        if ((sender as Control)?.DataContext is not CategoryNodeViewModel category || Mail is not { } mail || Dragged(e) is not { } drag)
            return;
        category.IsDropTarget = false;
        e.Handled = true;
        mail.SetCategory(category.Keyword, true, drag.Mail).Forget("Adding mail to a category");
    }
}
