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
    public Task What_was_learned_is_listed_and_can_be_forgotten() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var renewal = new MoneyLesson("billing@xneelo.co.za", MoneyMail.Shape("Your domain renews on 3 March"), MoneyMail.None);
        app.Services.Settings.MoneySort = new MoneySortSettings
        {
            Lessons = [renewal, new("billing@xneelo.co.za", MoneyMail.Shape("Tax Invoice 88213"), "invoice")],
            Senders = new Dictionary<string, string> { ["noreply@fnb.co.za"] = "statement" },
        };
        var part = new SettingsMoneySortViewModel(app.Services);
        Assert.Equal(
            [("billing@xneelo.co.za", "Tax invoice …", "Supplier invoices"), ("billing@xneelo.co.za", "Your domain renews on …", "Left in the inbox"),
             ("noreply@fnb.co.za", "Their money mail", "Statements")],
            part.Learned.Select(l => (l.Address, l.Mail, l.As)));

        part.Learned[1].ForgetCommand.Execute(null);
        Assert.DoesNotContain(renewal, app.Services.Settings.MoneySort.Lessons);
        Assert.Single(app.Services.Settings.MoneySort.Lessons);
        part.Learned[^1].ForgetCommand.Execute(null);
        Assert.Empty(app.Services.Settings.MoneySort.Senders);
        Assert.Single(part.Learned);
        return Task.CompletedTask;
    });
}
