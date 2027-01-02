using Avalonia.Controls;
using Avalonia.Input;
using TheArtOfDev.HtmlRenderer.Avalonia;
using Webignite.Core.Mail;
using Webignite.Desktop.Controls;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Views;

/// <summary>The open mail: who from, its files, what was asked of it, and the mail itself. Used on the Mail page and in a mailbox elsewhere.</summary>
public partial class MailReaderView : UserControl
{
    private readonly MailMenu menu;

    public MailReaderView()
    {
        InitializeComponent();
        menu = new MailMenu(() => Mail);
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
            if (!MailImages.Allowed(e.Event.Src, Reader?.ImagesAllowed == true))
                e.Event.Handled = true;
        };
        Body.StylesheetLoad += (_, e) =>
        {
            if (!MailImages.Allowed(e.Event.Src, Reader?.ImagesAllowed == true))
            {
                e.Event.SetStyleSheet = "/* not loaded */";
            }
        };
    }

    private MailReaderViewModel? Reader => DataContext as MailReaderViewModel;
    private MailViewModel? Mail => Reader?.Owner;

    private void MessageMenuOpening(object? sender, System.ComponentModel.CancelEventArgs e) => menu.Opening(sender, e);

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
}
