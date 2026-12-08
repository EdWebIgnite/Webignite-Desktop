using Webignite.Core.Mail;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Tests;

/// <summary>Settings, Mail, When money mail arrives: each kind's folder and colour, saved as they change.</summary>
public sealed class MoneySortSettingsTests
{
    [Fact]
    public Task Each_kind_has_a_folder_and_the_invoices_colour_and_changes_are_kept() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var part = new SettingsMoneySortViewModel(app.Services);
        Assert.True(part.On);
        Assert.Equal(["Supplier invoices", "Statements", "Receipts and proof of payment"], part.Kinds.Select(k => k.Name));
        Assert.All(part.Kinds, k => Assert.Equal(Triage.Money, k.Colour?.Keyword));
        Assert.Equal("Invoices and payments", part.Kinds[0].Colour!.Name);
        Assert.Equal("No colour", part.Colours[^1].Name);

        part.Kinds[1].Folder = "Bank statements ";
        part.Kinds[2].On = false;
        part.Kinds[0].Colour = part.Colours[^1];
        part.On = false;

        var saved = app.Services.Settings.MoneySort;
        Assert.False(saved.On);
        Assert.Equal("Bank statements", saved.For(MoneyKind.Statement).Folder);
        Assert.False(saved.For(MoneyKind.Receipt).On);
        Assert.Equal("", saved.For(MoneyKind.Invoice).Category);
        // Read again, it shows what was saved.
        var again = new SettingsMoneySortViewModel(app.Services);
        Assert.Equal(("Bank statements", false, "No colour"), (again.Kinds[1].Folder, again.Kinds[2].On, again.Kinds[0].Colour!.Name));
        return Task.CompletedTask;
    });

    [Fact]
    public Task A_learned_sender_is_listed_and_can_be_forgotten() => Ui.Run(() =>
    {
        using var app = new TestApp();
        app.Services.Settings.MoneySort = new MoneySortSettings
        {
            Senders = new Dictionary<string, string> { ["billing@xneelo.co.za"] = MoneyMail.None, ["noreply@fnb.co.za"] = "statement" },
        };
        var part = new SettingsMoneySortViewModel(app.Services);
        Assert.Equal([("billing@xneelo.co.za", "Never sorted"), ("noreply@fnb.co.za", "Statements")], part.Learned.Select(l => (l.Address, l.As)));

        part.Learned[0].ForgetCommand.Execute(null);
        Assert.Equal(["noreply@fnb.co.za"], app.Services.Settings.MoneySort.Senders.Keys);
        Assert.Single(part.Learned);
        return Task.CompletedTask;
    });
}
