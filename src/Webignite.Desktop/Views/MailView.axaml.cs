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
    /// <summary>Mail being dragged out of the list, onto a folder or a category.</summary>
    private static readonly DataFormat<MailDrag> DragFormat = DataFormat.CreateInProcessFormat<MailDrag>("webignite-mail");

    private PointerPressedEventArgs? pressed;
    private Point pressedAt;
    private IReadOnlyList<MailSummary> pressedMail = [];

    public MailView()
    {
        InitializeComponent();
        Looks.Attach(this, "Mail");
        // Links in mail open in the normal browser, never inside the app.
        Controls.MailCopy.Attach(Body);
        Body.LinkClicked += (_, e) =>
        {
            e.Event.Handled = true;
            if (Mail?.WriteToLink(e.Event.Link) == true)
                return; // an address: a new mail to it, here
            if (Uri.TryCreate(e.Event.Link, UriKind.Absolute, out var url) && url.Scheme is "http" or "https" or "mailto")
                AppServices.OpenInBrowser(url).Forget("Opening a link");
        };
        // Pictures only come from inside the mail unless remote ones were asked for: whatever slips past the
        // filter (a table background, an odd address) is refused here, where the viewer actually fetches it.
        Body.ImageLoad += (_, e) =>
        {
            if (!MailImages.Allowed(e.Event.Src, Mail?.Reader?.ImagesAllowed == true))
                e.Event.Handled = true;
        };
        Body.StylesheetLoad += (_, e) =>
        {
            if (!MailImages.Allowed(e.Event.Src, Mail?.Reader?.ImagesAllowed == true))
            {
                e.Event.SetStyleSheet = "/* not loaded */";
            }
        };
        // Watched before the list handles the press, so a drag carries everything that was picked.
        MessageList.AddHandler(PointerPressedEvent, MessagePressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        MessageList.AddHandler(PointerMovedEvent, MessageMoved, RoutingStrategies.Tunnel, handledEventsToo: true);
        MessageList.AddHandler(PointerReleasedEvent, (_, _) => pressed = null, RoutingStrategies.Tunnel, handledEventsToo: true);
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
        if (Mail is not { } mail)
            return;
        mail.CopyText = async text =>
        {
            if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
                await Avalonia.Input.Platform.ClipboardExtensions.SetTextAsync(clipboard, text);
        };
        mail.AskSavePath = name => Webignite.Desktop.Files.Picker.Save(this, "Save the mail", name, ["*.eml"], "Mail");
        // An attachment keeps its own kind, whatever it is.
        mail.AskSaveFile = name => Webignite.Desktop.Files.Picker.Save(this, "Save the attachment", name);
        mail.SelectAll = () => MessageList.SelectAll();
    }

    private void PaneResized(string pane, double width) => Mail?.Panels.Resized(pane, width);

    private void MessageKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers.HasFlag(Here.MainKey) || e.KeyModifiers.HasFlag(KeyModifiers.Alt) || Mail is not { } mail)
            return;
        if (mail.HandleKey(e.Key.ToString(), e.KeyModifiers.HasFlag(KeyModifiers.Shift)))
            e.Handled = true;
    }

    // An attachment's right-click menu, made as it is asked for.
    private void AttachmentMenu(object? sender, ContextRequestedEventArgs e)
    {
        if ((sender as Control)?.DataContext is AttachmentViewModel attachment)
            e.Handled = Menus.Show(sender as Control, attachment.Menu());
    }

    // A chip squeezed to next to nothing by a narrow window isn't drawn, rather than as an empty pill.
    private void ChipSized(object? sender, SizeChangedEventArgs e)
    {
        if (sender is not Control chip)
            return;
        var shows = e.NewSize.Width >= 44;
        chip.Opacity = shows ? 1 : 0;
        chip.IsHitTestVisible = shows;
    }

    // A click on the sender's address copies it.
    private void CopySenderAddress(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is not MailReaderViewModel { FromAddress: { Length: > 0 } address } || Mail is not { } mail)
            return;
        if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
            Avalonia.Input.Platform.ClipboardExtensions.SetTextAsync(clipboard, address).Forget("Copying the address");
        mail.SetStatus($"Copied {address}.", false);
    }

    private void MessageMenuOpening(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (Mail is not { } mail || sender is not ContextMenu menu)
            return;
        var items = mail.MessageMenu();
        if (items.Count == 0)
        {
            e.Cancel = true;
            return;
        }
        // The short menu first, as Windows does; More options opens the whole menu in its place.
        var full = wholeMenu;
        wholeMenu = false;
        Fill(menu.Items, menu.Close, full ? items : MailMenuItem.Short(items, () =>
        {
            var placed = Menus.AttachedTo(menu) ?? menu.PlacementTarget ?? menu.Parent as Control;
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                // Opened from code, Avalonia doesn't raise Opening, so the whole menu goes in first.
                Fill(menu.Items, menu.Close, items);
                if ((Menus.AttachedTo(menu) ?? placed) is not { } target)
                    return;
                wholeMenu = true;
                try
                {
                    menu.Open(target);
                }
                finally
                {
                    wholeMenu = false;
                }
            });
            return Task.CompletedTask;
        }));
    }

    // Set by More options, so the menu that opens next is the whole one.
    private bool wholeMenu;

    /// <summary>Turns the view model's menu lines into menu items.</summary>
    internal static void Fill(ItemCollection target, IReadOnlyList<MailMenuItem> items) => Fill(target, null, items);

    // The quick lines (Reply, Reply all, Forward) go in a row of big buttons along the top, as Windows 11 does.
    private static void Fill(ItemCollection target, Action? close, IReadOnlyList<MailMenuItem> items)
    {
        target.Clear();
        var quick = items.Where(i => i.Quick && i.Run is not null).ToList();
        if (quick.Count > 0)
        {
            target.Add(Menus.QuickRow([.. quick.Select(i => (i.Header, i.Icon, (Action)(() => i.Run!().Forget("Doing something to mail")), i.Gesture))], close));
            target.Add(new Separator());
        }
        foreach (var item in items.Where(i => !(i.Quick && i.Run is not null)))
            if (!item.IsSeparator || target.Count > 0 && target[^1] is not Separator)
                target.Add(Build(item));
    }

    private static Control Build(MailMenuItem item)
    {
        if (item.IsSeparator)
            return new Separator();
        var menuItem = new MenuItem { Header = item.Header, IsEnabled = item.IsEnabled, InputGesture = Gesture(item.Gesture) };
        if (item.Colour is { } colour)
            menuItem.Icon = new CategoryDot { Colour = colour, Size = 10 };
        else if (item.Icon is { } icon && IconConverter.Instance.Convert(icon, typeof(object), null, System.Globalization.CultureInfo.InvariantCulture) is Avalonia.Media.Geometry data)
            menuItem.Icon = new Icon { Data = data, Size = 15 };
        if (item.Checked is { } isChecked)
        {
            menuItem.ToggleType = MenuItemToggleType.CheckBox;
            menuItem.IsChecked = isChecked;
        }
        if (item.Run is { } run)
            menuItem.Click += (_, _) => run().Forget("Doing something to mail");
        foreach (var child in item.Items)
            menuItem.Items.Add(Build(child));
        return menuItem;
    }

    private static KeyGesture? Gesture(string? text)
    {
        if (text is null)
            return null;
        try
        {
            return Here.Keys(text);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    // Dragging mail onto a folder moves it; onto a category puts it in that category; onto Important marks it.

    private void MessagePressed(object? sender, PointerPressedEventArgs e)
    {
        pressed = null;
        // A middle click opens the mail in a Mail tab of its own (Ctrl+click picks more than one mail here).
        if (e.GetCurrentPoint(MessageList).Properties.IsMiddleButtonPressed
            && (e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext is MailRowViewModel middle && App.Services is { } services)
        {
            services.Go.MailInNewTab(middle.Summary);
            e.Handled = true;
            return;
        }
        if (Mail is not { } mail || !e.GetCurrentPoint(MessageList).Properties.IsLeftButtonPressed
            || e.KeyModifiers.HasFlag(Here.MainKey) || e.KeyModifiers.HasFlag(KeyModifiers.Shift))
            return;
        if ((e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext is not MailRowViewModel row)
            return;
        var picked = mail.PickedRows;
        pressedMail = picked.Contains(row) ? picked.Select(r => r.Summary).ToList() : [row.Summary];
        pressed = e;
        pressedAt = e.GetPosition(MessageList);
    }

    private void MessageMoved(object? sender, PointerEventArgs e) => MessageMovedAsync(sender, e).Forget("Moving the mail", tell: true);

    private async Task MessageMovedAsync(object? sender, PointerEventArgs e)
    {
        if (pressed is not { } start || !e.GetCurrentPoint(MessageList).Properties.IsLeftButtonPressed)
            return;
        var moved = e.GetPosition(MessageList) - pressedAt;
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

    private static MailDrag? Dragged(DragEventArgs e) => e.DataTransfer.TryGetValue(DragFormat);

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

/// <summary>What travels with a drag out of the message list.</summary>
public sealed record MailDrag(IReadOnlyList<MailSummary> Mail);
