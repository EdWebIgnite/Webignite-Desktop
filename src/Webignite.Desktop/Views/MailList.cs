using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Webignite.Core.Mail;
using Webignite.Desktop.Controls;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Views;

/// <summary>
/// What a list of mail does wherever it is, on the Mail page or in a mailbox elsewhere: mail drags out of it, the middle
/// button opens one in a tab of its own, and the keys (Delete, E, R and the rest) work on what is picked.
/// </summary>
internal sealed class MailList
{
    /// <summary>Mail being dragged out of a list, onto a folder, a category or a project's mailbox.</summary>
    private static readonly DataFormat<MailDrag> DragFormat = DataFormat.CreateInProcessFormat<MailDrag>("webignite-mail");

    private readonly ListBox list;
    private readonly Func<MailViewModel?> page;
    private PointerPressedEventArgs? pressed;
    private Point pressedAt;
    private IReadOnlyList<MailSummary> pressedMail = [];

    private MailList(ListBox list, Func<MailViewModel?> page)
    {
        this.list = list;
        this.page = page;
        // Watched before the list handles the press, so a drag carries everything that was picked.
        list.AddHandler(InputElement.PointerPressedEvent, MessagePressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        list.AddHandler(InputElement.PointerMovedEvent, MessageMoved, RoutingStrategies.Tunnel, handledEventsToo: true);
        list.AddHandler(InputElement.PointerReleasedEvent, (_, _) => pressed = null, RoutingStrategies.Tunnel, handledEventsToo: true);
        list.KeyDown += KeyDown;
        var menu = new MailMenu(page);
        var shown = new ContextMenu();
        shown.Opening += menu.Opening;
        list.ContextMenu = shown;
    }

    public static void Attach(ListBox list, Func<MailViewModel?> page) => _ = new MailList(list, page);

    /// <summary>What is being dragged, when it is mail.</summary>
    public static MailDrag? Dragged(DragEventArgs e) => e.DataTransfer.TryGetValue(DragFormat);

    /// <summary>The clipboard, the Save box and Select all belong to the window and the list, so the page is handed them.</summary>
    public static void HandIn(Control view, MailViewModel mail, ListBox list)
    {
        mail.CopyText = async text =>
        {
            if (TopLevel.GetTopLevel(view)?.Clipboard is { } clipboard)
                await Avalonia.Input.Platform.ClipboardExtensions.SetTextAsync(clipboard, text);
        };
        mail.AskSavePath = name => Webignite.Desktop.Files.Picker.Save(view, "Save the mail", name, ["*.eml"], "Mail");
        // An attachment keeps its own kind, whatever it is.
        mail.AskSaveFile = name => Webignite.Desktop.Files.Picker.Save(view, "Save the attachment", name);
        mail.SelectAll = () => list.SelectAll();
    }

    private void KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers.HasFlag(Here.MainKey) || e.KeyModifiers.HasFlag(KeyModifiers.Alt) || page() is not { } mail)
            return;
        if (mail.HandleKey(e.Key.ToString(), e.KeyModifiers.HasFlag(KeyModifiers.Shift)))
            e.Handled = true;
    }

    private void MessagePressed(object? sender, PointerPressedEventArgs e)
    {
        pressed = null;
        // A middle click opens the mail in a Mail tab of its own (Ctrl+click picks more than one mail here).
        if (e.GetCurrentPoint(list).Properties.IsMiddleButtonPressed
            && (e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext is MailRowViewModel middle && App.Services is { } services)
        {
            services.Go.MailInNewTab(middle.Summary);
            e.Handled = true;
            return;
        }
        if (page() is not { } mail || !e.GetCurrentPoint(list).Properties.IsLeftButtonPressed
            || e.KeyModifiers.HasFlag(Here.MainKey) || e.KeyModifiers.HasFlag(KeyModifiers.Shift))
            return;
        if ((e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext is not MailRowViewModel row)
            return;
        var picked = mail.PickedRows;
        pressedMail = picked.Contains(row) ? picked.Select(r => r.Summary).ToList() : [row.Summary];
        pressed = e;
        pressedAt = e.GetPosition(list);
    }

    private void MessageMoved(object? sender, PointerEventArgs e) => MessageMovedAsync(sender, e).Forget("Moving the mail", tell: true);

    private async Task MessageMovedAsync(object? sender, PointerEventArgs e)
    {
        if (pressed is not { } start || !e.GetCurrentPoint(list).Properties.IsLeftButtonPressed)
            return;
        var moved = e.GetPosition(list) - pressedAt;
        if (Math.Abs(moved.X) < 8 && Math.Abs(moved.Y) < 8)
            return;
        pressed = null;
        var data = new DataTransfer();
        data.Add(DataTransferItem.Create(DragFormat, new MailDrag(pressedMail)));
        try
        {
            await DragDrop.DoDragDropAsync(start, data, DragDropEffects.Move);
        }
        catch (InvalidOperationException e2)
        {
            Webignite.Data.AppLog.Write("Dragging mail", e2);
        }
    }
}

/// <summary>What travels with a drag out of the message list.</summary>
public sealed record MailDrag(IReadOnlyList<MailSummary> Mail);
