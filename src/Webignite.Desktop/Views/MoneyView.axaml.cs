using Avalonia.Controls;
using Avalonia.Interactivity;
using Webignite.Desktop.Files;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Views;

public partial class MoneyView : UserControl
{
    public MoneyView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is MoneyViewModel money)
            {
                money.PickReceipt = async () => (await Picker.Files(this, "Pick the receipt", Webignite.Core.Finance.Receipts.Patterns, kindName: "Receipts")).FirstOrDefault();
                money.AskShopName = start => ShopNameFlyout.Ask(menuRow ?? this, start);
            }
        };
    }

    // A received payment's, an expense's or a bill's right-click menu, made as it is asked for.
    // The row last right-clicked, so New shop name… opens beside it.
    private Control? menuRow;

    private void RowMenu(object? sender, Avalonia.Input.ContextRequestedEventArgs e)
    {
        menuRow = sender as Control;
        var lines = (sender as Control)?.DataContext switch
        {
            EntryRowViewModel entry => entry.Menu(),
            OwnBillRowViewModel bill => bill.Menu(),
            BillRowViewModel xero when App.Services is { } services => xero.Menu(services),
            _ => null,
        };
        if (lines is not null)
            e.Handled = Menus.Show(sender as Control, lines);
    }

    /// <summary>Picks a supplier's PDF in the app's own explorer, then reads it into the bill boxes.</summary>
    private void PickBillPdf(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MoneyViewModel money)
            return;
        Pick(money).Forget("Drafting a bill from a PDF", tell: true);
    }

    /// <summary>Picks a statement downloaded from internet banking (OFX or CSV) and shows its new lines.</summary>
    private void PickStatement(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MoneyViewModel money)
            return;
        PickBank(money).Forget("Bringing in a bank statement", tell: true);
    }

    private async Task PickBank(MoneyViewModel money)
    {
        var picked = await Picker.Files(this, "Pick the bank statement", ["*.ofx", "*.qfx", "*.csv"], kindName: "Bank statements");
        if (picked.Count > 0)
            await money.StartBankAsync(picked[0]);
    }

    private async Task Pick(MoneyViewModel money)
    {
        var picked = await Picker.Files(this, "Pick the supplier's bill", ["*.pdf"], kindName: "PDF bills");
        if (picked.Count > 0)
            await money.StartBillAsync(picked[0]);
    }
}
