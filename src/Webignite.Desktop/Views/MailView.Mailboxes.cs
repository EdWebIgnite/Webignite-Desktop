using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Views;

// A mailbox is dragged by its name in the folder list and dropped above or below another; the order is kept
// (MailViewModel.MoveMailbox, setting mail-order). A press that doesn't move still opens the mailbox's Inbox.
public partial class MailView
{
    /// <summary>A mailbox being dragged by its name, to go above or below another.</summary>
    private static readonly DataFormat<MailboxDrag> MailboxFormat = DataFormat.CreateInProcessFormat<MailboxDrag>("webignite-mailbox");

    private PointerPressedEventArgs? mailboxPressed;
    private Point mailboxPressedAt;
    private string? mailboxPressedId;

    private void WireMailboxDrag()
    {
        // Ahead of the name's button, which keeps the press to itself.
        AddHandler(PointerPressedEvent, MailboxPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerMovedEvent, MailboxMoved, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerReleasedEvent, (_, _) => mailboxPressed = null, RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    private void MailboxPressed(object? sender, PointerPressedEventArgs e)
    {
        mailboxPressed = null;
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed
            || (e.Source as Visual)?.FindAncestorOfType<Button>(includeSelf: true) is not { } head || !head.Classes.Contains("mailboxhead")
            || head.DataContext is not MailboxNodeViewModel { Account: { } account })
            return;
        mailboxPressed = e;
        mailboxPressedAt = e.GetPosition(this);
        mailboxPressedId = account.Id;
    }

    private void MailboxMoved(object? sender, PointerEventArgs e) => MailboxMovedAsync(e).Forget("Moving a mailbox", tell: true);

    private async Task MailboxMovedAsync(PointerEventArgs e)
    {
        if (mailboxPressed is not { } start || mailboxPressedId is not { } id || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;
        var moved = e.GetPosition(this) - mailboxPressedAt;
        if (Math.Abs(moved.X) < 8 && Math.Abs(moved.Y) < 8)
            return;
        mailboxPressed = null;
        // The name's button lets go of the pointer, so letting go after the drag doesn't fold the mailbox too.
        e.Pointer.Capture(null);
        var data = new DataTransfer();
        data.Add(DataTransferItem.Create(MailboxFormat, new MailboxDrag(id)));
        try
        {
            await DragDrop.DoDragDropAsync(start, data, DragDropEffects.Move);
        }
        catch (InvalidOperationException problem)
        {
            Webignite.Data.AppLog.Write("Dragging a mailbox", problem);
        }
        finally
        {
            foreach (var mailbox in Mail?.Mailboxes ?? [])
                mailbox.DropAbove = mailbox.DropBelow = false;
        }
    }

    // Over the top half of a mailbox it goes above it, over the bottom half below.
    private bool? MailboxDropSide(object? sender, DragEventArgs e, out MailboxNodeViewModel? target)
    {
        target = (sender as Control)?.DataContext as MailboxNodeViewModel;
        if (sender is not Control box || target?.Account is not { } account
            || e.DataTransfer.TryGetValue(MailboxFormat) is not { } drag || drag.AccountId == account.Id)
            return null;
        return e.GetPosition(box).Y > box.Bounds.Height / 2;
    }

    private void MailboxDragOver(object? sender, DragEventArgs e)
    {
        if (e.DataTransfer.TryGetValue(MailboxFormat) is null)
            return; // mail dragged over a folder is the folder's business
        var after = MailboxDropSide(sender, e, out var target);
        if (target is not null)
        {
            target.DropAbove = after == false;
            target.DropBelow = after == true;
        }
        e.DragEffects = after is null ? DragDropEffects.None : DragDropEffects.Move;
        e.Handled = true;
    }

    private void MailboxDragLeave(object? sender, DragEventArgs e)
    {
        if ((sender as Control)?.DataContext is MailboxNodeViewModel target)
            target.DropAbove = target.DropBelow = false;
    }

    private void MailboxDrop(object? sender, DragEventArgs e)
    {
        if (MailboxDropSide(sender, e, out var target) is not { } after || target?.Account is not { } account
            || e.DataTransfer.TryGetValue(MailboxFormat) is not { } drag || Mail is not { } mail)
            return;
        target.DropAbove = target.DropBelow = false;
        e.Handled = true;
        mail.MoveMailbox(drag.AccountId, account.Id, after);
    }
}

public sealed record MailboxDrag(string AccountId);
