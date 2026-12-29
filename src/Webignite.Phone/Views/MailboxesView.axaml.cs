using Avalonia.Controls;
using Webignite.Phone.ViewModels;

namespace Webignite.Phone.Views;

public partial class MailboxesView : UserControl
{
    public MailboxesView()
    {
        InitializeComponent();
        Pull.RefreshRequested += Refreshing;
    }

    // Pulled down: the folders are read again, and the spinner stays until they have been.
    private void Refreshing(object? sender, RefreshRequestedEventArgs e)
    {
        var deferral = e.GetDeferral();
        RefreshAsync(deferral).Forget("Reading the folders again");
    }

    private async Task RefreshAsync(RefreshCompletionDeferral deferral)
    {
        try
        {
            if (DataContext is MailboxesViewModel mailboxes)
                await mailboxes.Refresh();
        }
        finally
        {
            deferral.Complete();
        }
    }
}
