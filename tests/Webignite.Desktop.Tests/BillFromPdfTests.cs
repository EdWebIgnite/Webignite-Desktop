using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Tests;

/// <summary>A supplier's bill read from a PDF, put away while it is still being read.</summary>
public sealed class BillFromPdfTests
{
    [Fact]
    public Task A_bill_put_away_while_it_is_read_leaves_the_next_ones_boxes_alone() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var file = Path.Combine(Webignite.Data.DataPaths.Root(), "bill.pdf");
        await File.WriteAllTextAsync(file, "not a real PDF", TestContext.Current.CancellationToken);
        var page = new MoneyViewModel(app.Services);
        var reading = page.StartBillAsync(file);
        page.CancelBillCommand.Execute(null);
        page.StartBillByHandCommand.Execute(null);
        (page.BillSupplier, page.BillTotal) = ("Karoo Print", "450");
        await reading;
        Assert.Equal(("Karoo Print", "450", ""), (page.BillSupplier, page.BillTotal, page.BillFileName));
        Assert.Equal((true, false, ""), (page.DraftingBill, page.BillBusy, page.BillMessage));
    });
}
