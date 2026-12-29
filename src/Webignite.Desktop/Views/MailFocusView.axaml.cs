using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Webignite.Core.Mail;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Views;

/// <summary>
/// One mail at a time: the mail filling the page with big actions under it, and its keys (R, T, D, S, E, J or Space,
/// Esc). Built only while Focus is on, and let go when it is left.
/// </summary>
public partial class MailFocusView : UserControl
{
    public MailFocusView()
    {
        InitializeComponent();
        // Links in mail open in the normal browser, never inside the app; pictures from the internet stay out unless asked for.
        Controls.MailCopy.Attach(Body);
        Body.LinkClicked += (_, e) =>
        {
            e.Event.Handled = true;
            if (Part?.Mail?.WriteToLink(e.Event.Link) == true)
                return; // an address: a new mail to it, here
            if (Uri.TryCreate(e.Event.Link, UriKind.Absolute, out var url) && url.Scheme is "http" or "https" or "mailto")
                AppServices.OpenInBrowser(url).Forget("Opening a link");
        };
        Body.ImageLoad += (_, e) =>
        {
            if (!MailImages.Allowed(e.Event.Src, Part?.Reader?.ImagesAllowed == true))
                e.Event.Handled = true;
        };
        Body.StylesheetLoad += (_, e) =>
        {
            if (!MailImages.Allowed(e.Event.Src, Part?.Reader?.ImagesAllowed == true))
                e.Event.SetStyleSheet = "/* not loaded */";
        };
    }

    private MailFocusPart? Part => DataContext as MailFocusPart;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        // The keys work straight away, without a click first.
        Focus();
    }

    /// <summary>The Focus keys, unless typing in a box (where only Esc counts).</summary>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || Part is not { } focus || e.KeyModifiers is not KeyModifiers.None)
            return;
        var typing = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is TextBox;
        if (typing && e.Key != Key.Escape)
            return;
        if (focus.HandleKey(e.Key.ToString()))
        {
            e.Handled = true;
            if (!typing)
                Focus();
        }
    }
}
