using Avalonia.Controls;
using Avalonia.Interactivity;
using Webignite.Desktop.Files;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Views;

/// <summary>Money's Cards tab: cards, budgets, receipts due and spends on the wrong company.</summary>
public partial class CardsView : UserControl
{
    public CardsView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is CardsViewModel cards)
            {
                cards.PickReceipt = async () => (await Picker.Files(this, "Pick the receipt", Webignite.Core.Finance.Receipts.Patterns, kindName: "Receipts")).FirstOrDefault();
                cards.AskShopName = start => ShopNameFlyout.Ask(menuRow ?? this, start);
            }
        };
    }

    // A spend waiting for its receipt: attach, find in Mail, move, chase.
    // The row last right-clicked, so New shop name… opens beside it.
    private Control? menuRow;

    private void ReceiptMenu(object? sender, Avalonia.Input.ContextRequestedEventArgs e)
    {
        menuRow = sender as Control;
        if ((sender as Control)?.DataContext is ReceiptRow row)
            e.Handled = Menus.Show(sender as Control, row.Menu());
    }

    private void PickStatement(object? sender, RoutedEventArgs e)
    {
        if (DataContext is CardsViewModel cards)
            BringIn(cards).Forget("Bringing in a card statement", tell: true);
    }

    private async Task BringIn(CardsViewModel cards)
    {
        var picked = await Picker.Files(this, "Pick the card statement", ["*.csv", "*.ofx", "*.qfx"], kindName: "Card statements");
        if (picked.Count > 0)
            cards.BringIn(Path.GetFileName(picked[0]), await Webignite.Core.TextFiles.ReadAsync(picked[0]));
    }

    private void SaveSheet(object? sender, RoutedEventArgs e)
    {
        if (DataContext is CardsViewModel cards)
            Save(cards).Forget("Saving the personal spending sheet", tell: true);
    }

    private async Task Save(CardsViewModel cards)
    {
        if (await Picker.Save(this, "Save the personal spending sheet", cards.PersonalSheetName, ["*.csv"]) is { } path)
        {
            await File.WriteAllTextAsync(path, cards.PersonalSheet(), System.Text.Encoding.UTF8);
            cards.Message = $"Saved {Path.GetFileName(path)}.";
        }
    }
}
