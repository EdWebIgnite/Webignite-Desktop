using Webignite.Core.Documents;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Tests;

/// <summary>The back arrow (and Esc and the mouse's back button): back within the page, keeping what was typed.</summary>
public sealed class BackArrowTests
{
    [Fact]
    public Task Back_from_an_invoice_keeps_what_was_typed_and_shows_the_list() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var module = new Module(Page.Invoices, "Invoices", () => new DocumentsViewModel(DocumentKind.Invoice, app.Services), "Invoices");
        var host = module.Main;
        var invoices = (DocumentsViewModel)host.Page;
        Assert.False(host.CanGoBack);

        var told = 0;
        host.PropertyChanged += (_, e) => told += e.PropertyName == nameof(PageHost.CanGoBack) ? 1 : 0;
        invoices.NewCommand.Execute(null);
        Assert.True(host.CanGoBack);
        Assert.Equal(1, told);
        invoices.Editor!.CustomerName = "Karoo Coffee Roasters";

        Assert.True(host.GoBack());
        Assert.Null(invoices.Editor);
        Assert.False(host.CanGoBack);
        Assert.Equal("Karoo Coffee Roasters", Assert.Single(app.Services.Documents.List(DocumentKind.Invoice)).Document.Customer.Name);
        Assert.False(host.GoBack());
        (invoices as IDisposable)?.Dispose();
    });

    [Fact]
    public Task Back_in_Settings_goes_to_the_sections_looked_at_before_in_turn() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var settings = new SettingsViewModel(app.Services);
        var first = settings.Current.Key;
        Assert.False(settings.CanGoBack);

        settings.Open("mail");
        settings.Open("documents");
        settings.GoBack();
        Assert.Equal("mail", settings.Current.Key);
        settings.GoBack();
        Assert.Equal(first, settings.Current.Key);
        Assert.False(settings.CanGoBack);
        settings.Dispose();
    });

    [Fact]
    public Task Back_from_a_retainer_saves_it_only_when_something_was_changed() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var retainers = new RetainersViewModel(app.Services);
        retainers.NewCommand.Execute(null);
        Assert.True(retainers.CanGoBack);
        retainers.GoBack();
        Assert.Null(retainers.Editor);
        Assert.Empty(app.Store.ListRetainers());

        retainers.NewCommand.Execute(null);
        retainers.Editor!.ClientName = "Karoo Coffee Roasters";
        retainers.Editor.RetainerTitle = "Hosting";
        retainers.Editor.Lines[0].Price = "450";
        retainers.GoBack();
        Assert.Null(retainers.Editor);
        Assert.Equal("Karoo Coffee Roasters", Assert.Single(app.Store.ListRetainers()).ClientName);
    });
}
