using Avalonia.Controls;
using Avalonia.VisualTree;
using Webignite.Core.Documents;
using Webignite.Core.Mail;
using Webignite.Core.People;
using Webignite.Data;
using Webignite.Desktop.ViewModels;
using Webignite.Desktop.Views;

namespace Webignite.Desktop.Tests;

/// <summary>The Low findings for Settings from docs/bug-review.md, as the person meets them on the page.</summary>
public sealed class SettingsLowFixesTests
{
    private static Func<Action> Undo(TestApp app)
    {
        Action? undo = null;
        app.Services.ShowNote = (_, _, act) => undo = act;
        return () => undo ?? throw new InvalidOperationException("Nothing offered an Undo.");
    }

    private static void AddCompany(TestApp app, string id, string name) =>
        app.Services.Settings.Companies = new CompanySettings { Companies = [.. app.Services.Settings.Companies.Companies, new Company(id, name, "blue")] };

    [Fact]
    public Task A_company_charges_vat_once_its_number_and_date_are_in() => Ui.Run(() =>
    {
        using var app = new TestApp();
        AddCompany(app, "north", "Northfield Homes");
        var page = new SettingsPeopleViewModel(app.Services);
        page.Companies[0].ToggleBillingCommand.Execute(null);
        var billing = page.Companies[0].Billing!;
        Company Saved() => app.Services.Settings.Companies.Companies[0];

        billing.VatRegistered = true;
        Assert.False(Saved().VatRegistered);
        Assert.Contains("carry no VAT", billing.Message, StringComparison.Ordinal);
        billing.VatFrom = new DateTime(2026, 3, 1);
        billing.VatNumber = "41234";
        Assert.False(Saved().VatRegistered);
        billing.VatNumber = "4123 456 789";
        Assert.Equal((true, "4123456789", new DateOnly(2026, 3, 1)), (Saved().VatRegistered, Saved().VatNumber, Saved().VatFrom));
        Assert.Equal("", billing.Message);

        // Half typed later on, its VAT stays as it was.
        billing.VatNumber = "4";
        Assert.Equal("4123456789", Saved().VatNumber);
        Assert.Contains("stays as it was saved", billing.Message, StringComparison.Ordinal);
        billing.VatRegistered = false;
        Assert.False(Saved().VatRegistered);
        Assert.Equal("", billing.Message);
    });

    [Fact]
    public Task A_removed_file_tag_and_sorting_group_come_back_with_undo() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var undo = Undo(app);
        var file = Path.GetTempFileName();
        try
        {
            app.Services.FileTags.AddTag("Signed");
            var tag = app.Services.FileTags.Tags.Single(t => t.Name == "Signed");
            app.Services.FileTags.Set([file], tag.Id, true);
            var tags = new SettingsFileTagsViewModel(app.Services);
            tags.LoadFileTags();
            tags.FileTagRows.Single(r => r.Name == "Signed").RemoveCommand.Execute(null);
            Assert.Equal(0, app.Services.FileTags.Count(tag.Id));
            undo()();
            Assert.Equal(1, app.Services.FileTags.Count(tag.Id));
            Assert.Contains(tags.FileTagRows, r => r.Name == "Signed");
        }
        finally
        {
            File.Delete(file);
        }

        var groups = new SettingsTriageViewModel(app.Services) { NewName = "Hosting", NewWords = "xneelo, cPanel" };
        groups.AddCommand.Execute(null);
        groups.Own.Single().RemoveCommand.Execute(null);
        Assert.False(groups.HasOwn);
        undo()();
        Assert.Equal("xneelo, cPanel", groups.Own.Single().WordsText);
    });

    [Fact]
    public Task Words_typed_for_a_group_stay_when_the_other_pc_changes_the_groups() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var page = new SettingsTriageViewModel(app.Services) { NewName = "Hosting", NewWords = "xneelo" };
        page.AddCommand.Execute(null);
        page.NewName = "Printing";
        page.AddCommand.Execute(null);
        page.Own[0].WordsText = "xneelo, afrihost";
        var saved = app.Services.Settings.TriageGroups;
        app.Services.Settings.TriageGroups = saved with { Own = [saved.Own[0], saved.Own[1] with { Words = ["flyer"] }] };

        page.Refresh();
        Assert.Equal(["xneelo, afrihost", "flyer"], page.Own.Select(r => r.WordsText));
        var row = page.Own[0];
        page.Refresh(); // nothing changed since, so the rows, and the box being typed in, stay
        Assert.Same(row, page.Own[0]);
    });

    [Fact]
    public Task A_currency_from_the_other_pc_shows_at_once() => Ui.Run(() =>
    {
        using var app = new TestApp();
        try
        {
            Money.Currency = "ZAR";
            app.Services.Settings.Documents = app.Services.Settings.Documents with { Currency = "GBP" };
            Assert.True(app.Services.TakeCurrency());
            Assert.StartsWith("£", Money.Show(5m), StringComparison.Ordinal);
            Assert.False(app.Services.TakeCurrency());
        }
        finally
        {
            Money.Currency = Currencies.Default;
        }
    });

    [Fact]
    public Task Settings_shows_what_was_added_elsewhere_and_keeps_what_is_typed() => Ui.Run(() =>
    {
        using var app = new TestApp();
        using var settings = new SettingsViewModel(app.Services);
        var (people, groups, money) = (settings.People, settings.Triage, settings.MoneySort);
        Assert.False(settings.MailBrand.HasCompanies);
        settings.MailBrand.BrandPhone = "021 555 0100"; // typed, not saved

        AddCompany(app, "north", "Northfield Homes");
        app.Services.Notes.RenameNotebook(app.Services.Notes.AddNotebook().Id, "Meetings");
        app.Services.Settings.MoneySort = app.Services.Settings.MoneySort with { Lessons = [new MoneyLesson("accounts@supplier.co.za", "invoice", "invoice")] };
        settings.Refresh();

        Assert.Equal("Northfield Homes", Assert.Single(people.Companies).Name);
        Assert.Contains(settings.MailBrand.BrandFors, c => c.Label == "Northfield Homes");
        Assert.Equal("021 555 0100", settings.MailBrand.BrandPhone);
        Assert.Contains(settings.Notebooks, n => n.Name == "Meetings");
        Assert.Contains(money.Learned, l => l.Address == "accounts@supplier.co.za");
        Assert.False(groups.HasOwn);
    });

    [Fact]
    public Task A_test_mail_of_the_layout_saves_nothing() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        app.Store.SaveMailAccount(new MailAccount
        {
            Id = "a1", DisplayName = "Webignite", Address = "hello@webignite.co.za", ImapHost = "mail.example", SmtpHost = "mail.example", SendsInvoices = true,
        });
        Func<OutgoingMail, Task<OutgoingMail>>? prepare = null;
        OutgoingMail? opened = null;
        app.Services.Go.ComposeMailAction = (mail, _, _, beforeSend) =>
        {
            (opened, prepare) = (mail, beforeSend);
            return true;
        };
        var brand = new SettingsMailBrandViewModel(app.Services) { BrandBank = "Branch code 632005" };
        brand.SendBrandTestCommand.Execute(null);

        Assert.Equal("", app.Services.Settings.BrandFor(null).BankDetails);
        Assert.Contains("632005", (await prepare!(opened!)).Layout!.Html, StringComparison.Ordinal);
        Assert.Contains("isn't saved yet", brand.BrandMessage, StringComparison.Ordinal);

        brand.BrandTerms = "mailto:hello@webignite.co.za";
        brand.SaveBrandCommand.Execute(null);
        Assert.True(brand.BrandProblem);
    });

    [Fact]
    public Task A_long_run_is_put_back_whole_though_only_its_newest_are_listed() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var now = DateTimeOffset.UtcNow;
        for (var n = 60; n > 0; n--)
            AssistantLog.Add(app.Store, now.AddSeconds(-n), "Claude", "clients", "c" + n, "Changed " + n, "notes", "before");
        var changes = new SettingsAssistantChangesViewModel(app.Services);
        changes.LoadAssistantChanges();
        var run = Assert.Single(changes.AssistantChanges);
        Assert.Equal(40, run.Rows.Count);
        Assert.StartsWith("And 20 more", run.MoreText, StringComparison.Ordinal);
        Assert.Contains("60 changes", run.Heading, StringComparison.Ordinal);
    });

    [Fact]
    public Task Project_mails_show_only_under_email_wording() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var settings = new SettingsViewModel(app.Services);
        var view = new SettingsView { DataContext = settings };
        var window = new Window { Content = view, Width = 1200, Height = 900 };
        window.Show();
        foreach (var section in SettingsViewModel.Sections)
        {
            settings.Current = section;
            window.UpdateLayout();
            var heading = view.GetVisualDescendants().OfType<TextBlock>().Where(t => t.Text == "Project mails" && t.IsEffectivelyVisible);
            Assert.Equal(section.Key == "emails" ? 1 : 0, heading.Count());
        }
        window.Close();
    });
}
