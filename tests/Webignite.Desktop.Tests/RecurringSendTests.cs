using Webignite.Core;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Webignite.Core.Clients;
using Webignite.Core.Mail;
using Webignite.Core.People;
using Webignite.Core.Retainers;
using Webignite.Core.Xero;
using Webignite.Desktop.Controls;
using Webignite.Desktop.ViewModels;
using Webignite.Desktop.Views;

namespace Webignite.Desktop.Tests;

/// <summary>Recurring invoices: moving the next one to another day, and Send now, which goes in place of its own day.</summary>
public sealed class RecurringSendTests
{
    private const string Client = "Karoo Coffee Roasters";
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);
    private static DateOnly NextMonth => Dates.MonthStart(Today).AddMonths(1);

    private static (MainViewModel Main, RetainersViewModel Page) Open(TestApp app, bool mailbox = true, string? email = "thandi@karoocoffee.co.za")
    {
        if (mailbox)
            app.Store.SaveMailAccount(new MailAccount
            {
                Id = "accounts", DisplayName = "Karoo Studio Accounts", Address = "accounts@karoostudio.co.za",
                ImapHost = "mail.example", SmtpHost = "mail.example", SendsInvoices = true,
            });
        app.Store.SaveClient(new Client { Id = "c1", Name = Client, Email = email });
        app.Store.SaveRetainer(new Retainer
        {
            Id = "r1", ClientName = Client, Title = "Hosting", Starts = NextMonth,
            Lines = [new Line { Description = "Hosting, [Month]", Quantity = 1, UnitPrice = 450m }],
        });
        var main = new MainViewModel(app.Services);
        app.Services.Go.To(Page.Retainers);
        return (main, (RetainersViewModel)main.Current.Page);
    }

    // Xero switched off, and no Payfast link.
    private static void MadeHere(TestApp app) =>
        app.Services.Settings.Documents = app.Services.Settings.Documents with { UseXero = false };

    [Fact]
    public Task Picking_a_day_moves_only_the_next_invoice_and_can_be_undone() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var (_, page) = Open(app);
        var window = new Window { Width = 1200, Height = 700, Content = new RetainersView { DataContext = page } };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var box = window.GetVisualDescendants().OfType<DateBox>().Single();
        Assert.Equal(NextMonth.ToDateTime(TimeOnly.MinValue), box.SelectedDate);

        box.SelectedDate = NextMonth.AddDays(4).ToDateTime(TimeOnly.MinValue);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(NextMonth.AddDays(4), RetainerSchedule.NextDate(app.Store.GetRetainer("r1")!, new HashSet<string>(), Today));
        Assert.Equal(1, app.Store.GetRetainer("r1")!.DayOfMonth);
        Assert.Contains("this once", page.Rows.Single().Schedule, StringComparison.Ordinal);
        Assert.Equal(NextMonth.AddDays(4).ToDateTime(TimeOnly.MinValue), window.GetVisualDescendants().OfType<DateBox>().Single().SelectedDate);

        app.Services.Undo.UndoLast();
        Assert.Empty(app.Store.GetRetainer("r1")!.Moved);

        // A day past the invoice after it isn't taken.
        page.Rows.Single().NextDay = NextMonth.AddMonths(1).ToDateTime(TimeOnly.MinValue);
        Assert.Empty(app.Store.GetRetainer("r1")!.Moved);
        window.Close();
    });

    [Fact]
    public Task Send_now_makes_it_final_and_mails_it_and_it_does_not_go_again_on_its_day() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        MadeHere(app);
        var (main, page) = Open(app);
        var row = page.Rows.Single();
        Assert.Contains("won't go again", row.SendDetail, StringComparison.Ordinal);
        Assert.Empty(app.Store.List(DocumentKind.Invoice));

        await row.SendNowCommand.ExecuteAsync(null);

        var invoice = Assert.Single(app.Store.List(DocumentKind.Invoice));
        Assert.Equal((DocumentStatus.Issued, Today), (invoice.Status, invoice.Document.Date!.Value));
        Assert.Contains("gets its number", row.SendDetail, StringComparison.Ordinal);
        Assert.DoesNotContain("Xero", row.SendDetail, StringComparison.Ordinal);
        // Sent, as Send would: in its Undo wait, and marked emailed only once it has gone.
        Assert.True(main.Mail.SendingPart.HasPendingSend, page.Message + main.Invoices.Editor?.XeroMessage + main.Mail.Composer?.Message);
        Assert.Null(invoice.Delivery.Emailed);
        Assert.Equal(Page.Retainers, main.Selected.Key);
        Assert.Contains("on its way", page.Message, StringComparison.Ordinal);
        Assert.Equal(NextMonth.AddMonths(1).ToDateTime(TimeOnly.MinValue), page.Rows.Single().NextDay);
        Assert.Equal(0, app.Store.DraftRetainerInvoices(app.Services.Settings.Documents, NextMonth));
        main.Mail.SendingPart.UndoSendCommand.Execute(null);
    });

    [Fact]
    public Task A_draft_still_waiting_goes_first_and_the_schedule_stays() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        MadeHere(app);
        var (main, page) = Open(app);
        page.Rows.Single().NextDay = DateTime.Today;
        var draft = Assert.Single(app.Store.List(DocumentKind.Invoice));
        Assert.Contains("not sent", page.Rows.Single().Schedule, StringComparison.Ordinal);
        Assert.Contains("waiting under Invoices", page.Rows.Single().SendDetail, StringComparison.Ordinal);

        await page.Rows.Single().SendNowCommand.ExecuteAsync(null);

        Assert.Equal((draft.Id, DocumentStatus.Issued), (app.Store.List(DocumentKind.Invoice).Single().Id, app.Store.List(DocumentKind.Invoice).Single().Status));
        Assert.Equal(NextMonth.AddMonths(1).ToDateTime(TimeOnly.MinValue), page.Rows.Single().NextDay);
        main.Mail.SendingPart.UndoSendCommand.Execute(null);
    });

    [Fact]
    public Task A_mail_with_something_left_to_fill_in_stays_open_and_is_not_sent() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        MadeHere(app);
        app.Services.Settings.EmailTemplates = app.Services.Settings.EmailTemplates with { Invoice = new("Invoice [Invoice Number]", "Our terms: [Payment Terms]") };
        var (main, page) = Open(app);

        await page.Rows.Single().SendNowCommand.ExecuteAsync(null);

        Assert.False(main.Mail.SendingPart.HasPendingSend);
        Assert.Contains("[Payment Terms]", main.Mail.Composer!.Message, StringComparison.Ordinal);
        Assert.Equal(Page.Mail, main.Selected.Key);
        Assert.Empty(page.Message);
    });

    [Fact]
    public Task Send_now_asks_with_the_amount_the_company_that_bills_the_client_would_charge() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        MadeHere(app);
        app.Store.SetSetting("companies", new CompanySettings { Companies = [new Company("za", "Karoo Studio", "blue") { VatRegistered = true, VatRate = 15, MailboxId = "gone" }] });
        var (main, page) = Open(app);
        var asked = page.Rows.Single().SendDetail;
        Assert.StartsWith(Money.Show(517.50m), asked, StringComparison.Ordinal);
        Assert.Contains("Karoo Studio's own mailbox isn't on this PC, so this goes from the usual one.", asked, StringComparison.Ordinal);

        await page.Rows.Single().SendNowCommand.ExecuteAsync(null);

        var sent = Assert.Single(app.Store.List(DocumentKind.Invoice)).Document;
        Assert.Equal(("za", 517.50m), (sent.CompanyId, sent.Total!.Value));
        if (main.Mail.SendingPart.HasPendingSend)
            main.Mail.SendingPart.UndoSendCommand.Execute(null);
    });

    [Theory]
    [InlineData(false, "thandi@karoocoffee.co.za")]
    [InlineData(true, null)]
    public Task What_would_stop_it_is_said_before_anything_is_drafted(bool mailbox, string? email) => Ui.Run(async () =>
    {
        using var app = new TestApp();
        MadeHere(app);
        var (main, page) = Open(app, mailbox, email);

        await page.Rows.Single().SendNowCommand.ExecuteAsync(null);

        Assert.Equal(mailbox ? $"No email address is saved for {Client}. Add one on their page, then try again." : MailDrafts.NoInvoiceMailbox, page.Message);
        Assert.Empty(app.Store.List(DocumentKind.Invoice));
        Assert.Equal(NextMonth.ToDateTime(TimeOnly.MinValue), page.Rows.Single().NextDay);
        Assert.Equal(Page.Retainers, main.Selected.Key);
    });

    [Fact]
    public Task With_Xero_a_draft_there_is_approved_and_mailed() => Ui.Run(async () =>
    {
        var xero = new ApproveAndEmailTests.FakeXero();
        using var app = new TestApp(xero);
        app.Services.Settings.Xero = app.Services.Settings.Xero with { AccountCode = "200" };
        var (main, page) = Open(app);
        page.Rows.Single().NextDay = DateTime.Today;
        var draft = app.Store.List(DocumentKind.Invoice).Single();
        app.Store.Save(draft with { Status = DocumentStatus.InXero, Xero = draft.Xero with { Id = "inv1", Number = "INV-0111", State = XeroWriteState.Verified } });
        page.Refresh();

        await page.Rows.Single().SendNowCommand.ExecuteAsync(null);

        Assert.Single(xero.Posts, p => p.Body["Status"]?.GetValue<string>() == "AUTHORISED");
        Assert.True(main.Mail.SendingPart.HasPendingSend);
        Assert.StartsWith("INV-0111", page.Message, StringComparison.Ordinal);
        main.Mail.SendingPart.UndoSendCommand.Execute(null);
    });

    [Fact]
    public Task With_Xero_a_question_about_the_contact_is_left_open_on_the_invoice() => Ui.Run(async () =>
    {
        var xero = new ApproveAndEmailTests.FakeXero();
        using var app = new TestApp(xero);
        app.Services.Settings.Xero = app.Services.Settings.Xero with { AccountCode = "200" };
        var (main, page) = Open(app);

        await page.Rows.Single().SendNowCommand.ExecuteAsync(null);

        Assert.Empty(xero.Posts);
        Assert.Equal(Page.Invoices, main.Selected.Key);
        Assert.True(main.Invoices.Editor!.HasContactQuestion, main.Invoices.Editor.XeroMessage);
        Assert.False(main.Mail.SendingPart.HasPendingSend);
    });
}
