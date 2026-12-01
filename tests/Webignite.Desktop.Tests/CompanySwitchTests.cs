using Webignite.Core.Documents;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Tests;

/// <summary>Step 8: the company switch on the billing pages and the company on a new quote or invoice.</summary>
public sealed class CompanySwitchTests
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.Today);

    [Fact]
    public Task The_switch_shows_one_company_and_a_new_invoice_is_that_company_s() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var demo = AppServices.ForDemo(app.Store);
        DemoLoader.LoadIfEmpty(demo, Today);
        var main = new MainViewModel(demo);
        main.GoTo(Page.Invoices);
        var invoices = main.Invoices;

        Assert.All(invoices.Rows, r => Assert.NotNull(r.Badge));
        invoices.Companies.Picked = invoices.Companies.Choices.Single(c => c.Value == "books");
        Assert.All(invoices.Rows, r => Assert.Equal(("books", (CompanyBadge?)null), (r.Stored.Document.CompanyId, r.Badge)));
        Assert.Equal("books", demo.Settings.BillingCompany);

        invoices.NewCommand.Execute(null);
        var editor = invoices.Editor!;
        editor.CustomerName = "Kingsmead Academy";
        editor.Lines[0].Description = "School visit";
        editor.Lines[0].Price = "1500";
        Assert.Equal("books", editor.Company?.Value.Id);
        Assert.False(editor.HasVat); // neither demo company is VAT registered
        Assert.Contains("1,500.00", editor.Total, StringComparison.Ordinal);

        editor.Keep();
        editor.DeleteCommand.Execute(null);
        invoices.Companies.Picked = invoices.Companies.Choices[0];
        main.GoTo(Page.Quotes);
        main.GoTo(Page.Money);
        Assert.IsType<MoneyViewModel>(main.Current.Page);
    });
}
