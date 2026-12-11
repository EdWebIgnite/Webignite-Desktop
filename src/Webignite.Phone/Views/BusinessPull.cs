using Avalonia.Controls;
using Webignite.Phone.ViewModels;

namespace Webignite.Phone.Views;

/// <summary>Pulled down: brings what changed on the PC, and the spinner stays until it has come.</summary>
internal static class BusinessPull
{
    public static void Wire(RefreshContainer pull, Func<object?> dataContext) =>
        pull.RefreshRequested += (_, e) =>
        {
            var deferral = e.GetDeferral();
            RefreshAsync(dataContext() as BusinessPage, deferral).Forget("Bringing what changed on the PC");
        };

    private static async Task RefreshAsync(BusinessPage? page, RefreshCompletionDeferral deferral)
    {
        try
        {
            if (page is not null)
                await page.Refresh();
        }
        finally
        {
            deferral.Complete();
        }
    }
}
