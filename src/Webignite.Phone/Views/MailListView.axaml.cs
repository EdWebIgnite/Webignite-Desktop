using Avalonia.Controls;
using Webignite.Phone.ViewModels;

namespace Webignite.Phone.Views;

public partial class MailListView : UserControl
{
    public MailListView()
    {
        InitializeComponent();
        Pull.RefreshRequested += Refreshing;
        Scroll.ScrollChanged += (_, _) => NearTheEnd();
    }

    // A few screens before the last mail, the next ones are brought, so a scroll seldom reaches an end.
    private void NearTheEnd()
    {
        if (Scroll.Offset.Y > 0 && Scroll.Extent.Height - Scroll.Offset.Y - Scroll.Viewport.Height < 3 * Scroll.Viewport.Height
            && DataContext is MailListViewModel { IsBusy: false, IsSearching: false } list)
            list.MoreAsync().Forget("Getting older mail");
    }

    // Pulled down: checks for mail, and the spinner stays until it's done (or there's nothing to check, when searching).
    private void Refreshing(object? sender, RefreshRequestedEventArgs e)
    {
        var deferral = e.GetDeferral();
        RefreshAsync(deferral).Forget("Checking for mail");
    }

    private async Task RefreshAsync(RefreshCompletionDeferral deferral)
    {
        try
        {
            if (DataContext is MailListViewModel { IsSearching: false } list)
                await list.Refresh();
        }
        finally
        {
            deferral.Complete();
        }
    }
}
