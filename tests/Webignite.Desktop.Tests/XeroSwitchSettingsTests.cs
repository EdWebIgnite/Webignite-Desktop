using Webignite.Core.Documents;
using Webignite.Core.Xero;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Tests;

/// <summary>Settings, Xero, Use Xero: off on a new install, asked before it goes off, and what goes off with it.</summary>
public sealed class XeroSwitchSettingsTests
{
    [Fact]
    public Task A_new_install_bills_on_its_own_and_one_with_xero_set_up_keeps_it() => Ui.Run(() =>
    {
        using var fresh = new TestApp();
        Assert.False(fresh.Services.UsesXero);
        Assert.True(fresh.Services.OwnBilling);
        var editor = new DocumentEditorViewModel(DocumentKind.Invoice, fresh.Services, () => { });
        Assert.True(editor.ShowIssue);
        Assert.False(editor.ShowCreate);
        Assert.Equal("Everything adds up.", editor.ReadyText);

        using var withXero = new TestApp(new HttpClientHandler());
        Assert.True(withXero.Services.UsesXero);
        Assert.False(withXero.Services.OwnBilling);
        Assert.NotNull(withXero.Services.XeroApi);
    });

    [Fact]
    public Task Switching_off_asks_first_then_takes_over_whats_open_and_stops_reaching_xero() => Ui.Run(() =>
    {
        using var app = new TestApp(new HttpClientHandler());
        var open = app.Store.Save(app.Add(DocumentKind.Invoice, "Karoo Coffee Roasters", "Hosting", 450m) with
        {
            Status = DocumentStatus.InXero,
            Xero = new XeroLink { Id = "x-1", Number = "INV-0107", State = XeroWriteState.Verified, Status = XeroStatuses.Authorised, AmountDue = 450m },
            Delivery = new Delivery { Approved = DateTimeOffset.UtcNow, Emailed = DateTimeOffset.UtcNow },
        });
        var switched = 0;
        app.Services.Settings.XeroSwitched += () => switched++;
        var settings = new SettingsViewModel(app.Services);

        settings.UseXero = false;
        Assert.True(settings.AskingXeroOff);
        Assert.Contains("The one quote or invoice", settings.XeroOffQuestion);
        Assert.True(app.Services.UsesXero); // nothing changes before the yes
        settings.KeepXeroCommand.Execute(null);
        Assert.False(settings.AskingXeroOff);
        Assert.True(app.Services.UsesXero);

        settings.UseXero = false;
        settings.StopXeroCommand.Execute(null);

        Assert.False(app.Services.UsesXero);
        Assert.Equal(1, switched);
        Assert.Null(app.Services.XeroApi);
        Assert.Null(app.Services.XeroDrafts);
        var taken = app.Services.Documents.Get(open.Id)!;
        Assert.Equal(DocumentStatus.Issued, taken.Status);
        Assert.Equal("INV-0107", taken.Own!.Number);
        Assert.Contains("was open in Xero is run in Ignis now", settings.XeroSwitchMessage, StringComparison.Ordinal);
        Assert.Equal("Quote and invoice numbers", settings.NumbersTitle);

        // The editor shows it as Ignis's own now: paid off and voided here, nothing to do with Xero.
        var editor = new DocumentEditorViewModel(taken, app.Services, () => { });
        Assert.True(editor.CanRecordPayment);
        Assert.True(editor.CanVoid);
        Assert.False(editor.HasXeroLink);
        Assert.False(editor.CanAttach);
        Assert.Contains("Taken over from Xero", editor.NumberNote, StringComparison.Ordinal);

        // On again: nothing is asked, and Xero is reached again.
        settings.UseXero = true;
        Assert.True(app.Services.UsesXero);
        Assert.NotNull(app.Services.XeroApi);
        Assert.Equal(2, switched);
    });
}
