using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Views;

/// <summary>
/// The Browser: tabs down the side (which can be put away), a slim address bar with the bookmark star and the web
/// tools at its end, the bookmarks under it, each tab's page in the middle (<see cref="BrowserPane"/>, which starts
/// and stops that tab's browser engine), and the device viewer's panel beside it.
/// </summary>
public partial class BrowserView : UserControl
{
    private BrowserToolViewModel? watched;

    public BrowserView() => InitializeComponent();

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        // The box itself is only there a moment later.
        ToAddress();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (watched is not null)
            watched.AddressWanted -= ToAddress;
        watched = DataContext as BrowserToolViewModel;
        if (watched is not null)
            watched.AddressWanted += ToAddress;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (watched is not null)
            watched.AddressWanted -= ToAddress;
        watched = null;
        base.OnDetachedFromVisualTree(e);
    }

    // Ctrl+L, and a new tab: the cursor in the address box with what is there picked, ready to type over.
    private void ToAddress() => Dispatcher.UIThread.Post(() =>
    {
        AddressBox.Focus();
        AddressBox.SelectAll();
    });

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!e.Handled && e.Key == Key.L && e.KeyModifiers == Here.MainKey)
        {
            ToAddress();
            e.Handled = true;
        }
        // As in any browser: what was typed is dropped and the page's own address is back.
        else if (!e.Handled && e.Key == Key.Escape && AddressBox.IsKeyboardFocusWithin)
        {
            watched?.Page.PutAddressBack();
            ToAddress();
            e.Handled = true;
        }
    }
}
