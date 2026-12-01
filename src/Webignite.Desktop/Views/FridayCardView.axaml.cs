using Avalonia.Controls;
using Avalonia.Input;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Views;

/// <summary>My day's Your Friday reconcile card (<see cref="ViewModels.FridayCardPart"/>), made only when the reconcile ran in the last week.</summary>
public partial class FridayCardView : UserControl
{
    // The row last right-clicked, so New shop name… opens beside it.
    private Control? menuRow;

    public FridayCardView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is FridayCardPart card)
                card.AskShopName = start => ShopNameFlyout.Ask(menuRow ?? this, start);
        };
    }

    // A spend's right-click menu in the card's lists: This is the same shop as…
    private void SpendMenu(object? sender, ContextRequestedEventArgs e)
    {
        menuRow = sender as Control;
        var lines = menuRow?.DataContext switch
        {
            FridaySpendRow row => row.Menu(),
            FridayReceiptRow row => row.Menu(),
            FridayCompanyRow row => row.Menu(),
            FridayCategoryRow row => row.Menu(),
            _ => null,
        };
        if (lines is not null)
            e.Handled = Menus.Show(menuRow, lines);
    }
}
