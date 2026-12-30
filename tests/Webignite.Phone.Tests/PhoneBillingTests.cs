using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Webignite.Core.Clients;
using Webignite.Core.Documents;
using Webignite.Core.Mail;
using Webignite.Core.Phone;
using Webignite.Core.Projects;
using Webignite.Core.Xero;
using Webignite.Data;
using Webignite.Phone.ViewModels;
using Webignite.Services;
using Webignite.Tests;

namespace Webignite.Phone.Tests;

/// <summary>Quotes and invoices made on the phone: numbered by the real sync server in memory, mailed, and on the PC after.</summary>
public sealed class PhoneBillingTests : IAsyncDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("ignis-phone-billing-").FullName;
    private readonly WebApplicationFactory<Program> server;
    private readonly LocalStore pcStore;
    private readonly AccountClient pc;
    private readonly SyncService pcSync;
    private readonly StandInPhone phone = new();
    private readonly PhoneShell shell;
    private readonly FakeImapServer imap = new();
    private readonly FakeSmtpServer smtp = new();
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.Now);

    public PhoneBillingTests()
    {
        server = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Testing");
            b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Webignite:Database"] = Path.Combine(folder, "server.db"),
                ["Webignite:SignInPerMinute"] = "1000",
            }));
        });
        pcStore = new LocalStore(Path.Combine(folder, "pc.db"), new Vault(RandomNumberGenerator.GetBytes(32)));
        pcStore.SetSetting("team", ProjectRules.Ensure(new TeamSettings(), "Eddie"));
        pc = new AccountClient(pcStore, new MemorySecretStore(), server.Server.CreateHandler());
        Assert.Null(pc.UseServer("http://localhost"));
        pcSync = new SyncService(pcStore, pc);
        shell = new PhoneShell(new PhoneServices(phone, syncHandler: server.Server.CreateHandler()) { FetchReleases = _ => Task.FromResult("[]") }) { Wait = (_, cancel) => Task.Delay(Timeout.Infinite, cancel) };
    }

    public async ValueTask DisposeAsync()
    {
        await shell.DisposeAsync();
        pcSync.Dispose();
        pc.Dispose();
        pcStore.Dispose();
        await server.DisposeAsync();
        await imap.DisposeAsync();
        await smtp.DisposeAsync();
        phone.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(folder, recursive: true);
    }

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private async Task SignIn(DocumentSettings settings)
    {
        Assert.True((await pc.SignUpAsync("eddie@webignite.co.za", "karoo rooibos sunrise", "Webignite", null, Cancel)).Worked);
        void Share<T>(string name, T value)
        {
            pcStore.SetSetting(name, value);
        }
        Share("documents", settings);
        Share("mail-brand", new MailBrand { CompanyName = "Webignite (Pty) Ltd", BankDetails = "FNB 62000000000" });
        Share("price-list", new List<PriceEntry> { new() { Id = "care", Name = "Website care", Lines = [new Line { Description = "Website care, monthly", Quantity = 1, UnitPrice = 950m, Product = "Care" }] } });
        pcStore.SaveClient(new Client { Id = "karoo", Name = "Karoo Coffee Roasters", ContactPerson = "Thandi Mokoena", Email = "accounts@karoocoffee.co.za" });
        shell.Start();
        var code = (await pc.PairPhoneAsync(Cancel)).Value!;
        var (handover, _) = PhoneSignIn.Open(code.Payload, code.Code, DateTimeOffset.UtcNow);
        Assert.True((await shell.Services.Account.SignInFromPcAsync(handover! with { ServerAddress = "http://localhost" }, phone.DeviceName, Cancel)).Worked);
        shell.SignInChanged();
        await Both();
        var mailbox = shell.Services.Store.SaveMailAccount(new MailAccount
        {
            Id = "info", DisplayName = "Webignite", Address = "info@webignite.co.za", ImapHost = "127.0.0.1", ImapPort = imap.Port, SmtpHost = "127.0.0.1", SmtpPort = smtp.Port,
        });
        shell.Services.Mail.SavePassword(mailbox, "secret");
    }

    private async Task Both()
    {
        Assert.Null((await shell.Services.SyncBusinessAsync(Cancel)).Problem);
        Assert.True((await pcSync.SyncAsync(Cancel)).Worked);
        Assert.Null((await shell.Services.SyncBusinessAsync(Cancel)).Problem);
    }

    private async Task<DocumentEditViewModel> New(bool quote)
    {
        shell.ShowBillingCommand.Execute(null);
        var billing = Assert.IsType<BillingViewModel>(shell.Current);
        await billing.Reading;
        billing.ShowsQuotes = quote;
        billing.NewCommand.Execute(null);
        return Assert.IsType<DocumentEditViewModel>(shell.Current);
    }

    [Fact]
    public async Task An_invoice_the_pc_made_final_meanwhile_is_not_numbered_and_mailed_again_from_the_phone()
    {
        await SignIn(new DocumentSettings { UseXero = false, InvoiceDueDays = 14 });
        var edit = await New(quote: false);
        edit.ClientName = "karoo";
        edit.PickClientCommand.Execute(Assert.Single(edit.Suggestions));
        edit.AddPriceCommand.Execute(Assert.Single(edit.PriceChoices));
        edit.SaveCommand.Execute(null);
        var page = Assert.IsType<DocumentViewModel>(shell.Current);
        await page.Reading;
        await Both();

        // Made final at the PC, which this phone hasn't heard of yet.
        var onPc = Assert.Single(pcStore.List(DocumentKind.Invoice));
        var settings = pcStore.GetSetting<DocumentSettings>("documents") ?? new DocumentSettings();
        pcStore.Update(onPc.Id, s => CompanyBilling.Issue(s, pcStore.List(DocumentKind.Invoice), DateTimeOffset.Now, null,
            settings.NextNumberFor(DocumentKind.Invoice), settings.QuoteExpiryDays, "INV-0900"));
        Assert.True((await pcSync.SyncAsync(Cancel)).Worked);

        await page.EmailCommand.ExecuteAsync(null);
        Assert.True(page.AskingToIssue);
        await page.ConfirmIssueCommand.ExecuteAsync(null);

        // It looked first: no second number, no mail, and the page shows it as it is now.
        Assert.Same(page, shell.Current);
        Assert.True(page.MessageIsProblem);
        Assert.Equal("INV-0900", OwnInvoicing.NumberOf(shell.Services.Store.Get(onPc.Id)!));
        Assert.False(page.CanChange);
    }

    [Fact]
    public async Task A_draft_changed_on_a_phone_that_hasnt_heard_never_rewrites_the_invoice_the_pc_made_final()
    {
        await SignIn(new DocumentSettings { UseXero = false, InvoiceDueDays = 14 });
        var edit = await New(quote: false);
        edit.ClientName = "karoo";
        edit.PickClientCommand.Execute(Assert.Single(edit.Suggestions));
        edit.AddPriceCommand.Execute(Assert.Single(edit.PriceChoices));
        edit.SaveCommand.Execute(null);
        var page = Assert.IsType<DocumentViewModel>(shell.Current);
        await page.Reading;
        await Both();
        var id = Assert.Single(pcStore.List(DocumentKind.Invoice)).Id;
        var total = pcStore.Get(id)!.Document.Total;

        // Made final at the PC and sent to the server; the phone hasn't looked since.
        var settings = pcStore.GetSetting<DocumentSettings>("documents") ?? new DocumentSettings();
        pcStore.Update(id, s => CompanyBilling.Issue(s, pcStore.List(DocumentKind.Invoice), DateTimeOffset.Now, null,
            settings.NextNumberFor(DocumentKind.Invoice), settings.QuoteExpiryDays, "INV-0900"));
        Assert.True((await pcSync.SyncAsync(Cancel)).Worked);

        // Meanwhile, on the phone, its draft gets another line.
        page.EditCommand.Execute(null);
        var again = Assert.IsType<DocumentEditViewModel>(shell.Current);
        again.AddLineCommand.Execute(null);
        again.Lines[^1].Description = "Added on the phone";
        again.Lines[^1].Quantity = "1";
        again.Lines[^1].Price = "500";
        again.SaveCommand.Execute(null);
        await Both();
        await Both();

        // The invoice is what was made final, on both.
        foreach (var kept in new[] { pcStore.Get(id)!, shell.Services.Store.Get(id)! })
        {
            Assert.Equal((DocumentStatus.Issued, "INV-0900"), (kept.Status, OwnInvoicing.NumberOf(kept)));
            Assert.Equal(total, kept.Document.Total);
            Assert.DoesNotContain(kept.Document.Lines, l => l.Description == "Added on the phone");
        }
    }

    [Fact]
    public async Task An_invoice_made_on_the_phone_gets_its_number_goes_to_the_client_and_is_on_the_pc()
    {
        await SignIn(new DocumentSettings { UseXero = false, InvoiceDueDays = 14 });
        var edit = await New(quote: false);
        Assert.Equal("New invoice", edit.Title);
        edit.SaveCommand.Execute(null);
        Assert.Contains("who it's for", edit.Message, StringComparison.Ordinal);

        edit.ClientName = "karoo";
        edit.PickClientCommand.Execute(Assert.Single(edit.Suggestions));
        Assert.Equal("Karoo Coffee Roasters", edit.ClientName);
        // The empty line gives way to the package's own.
        edit.AddPriceCommand.Execute(Assert.Single(edit.PriceChoices));
        edit.AddLineCommand.Execute(null);
        edit.Lines[1].Description = "Extra page";
        edit.Lines[1].Quantity = "2";
        edit.Lines[1].Price = "1 250,50";
        Assert.Equal(Money.Show(950m + 2501m), edit.Total);
        Assert.Equal(Today.AddDays(14), DateOnly.FromDateTime(edit.Due!.Value.Date));
        // Back asks before losing it.
        Assert.True(shell.Back());
        Assert.True(edit.AskingToLeave);
        edit.StayCommand.Execute(null);
        edit.SaveCommand.Execute(null);

        var page = Assert.IsType<DocumentViewModel>(shell.Current);
        await page.Reading;
        Assert.Equal("Draft invoice", page.Title);
        Assert.True(page is { CanChange: true, CanEmail: true, HasPdf: true, CanGoToXero: false });
        await Both();
        var onPc = Assert.Single(pcStore.List(DocumentKind.Invoice));
        Assert.Equal((DocumentStatus.Draft, 3451m), (onPc.Status, onPc.Document.Total!.Value));
        // The item's name came along with the package.
        Assert.Equal("Care", onPc.Document.Lines[0].Product);

        // Emailed: numbered first, after a yes, and the mail opens with the PDF to look over.
        await page.EmailCommand.ExecuteAsync(null);
        Assert.True(page.AskingToIssue);
        await page.ConfirmIssueCommand.ExecuteAsync(null);
        var mail = Assert.IsType<ComposeViewModel>(shell.Current);
        Assert.Contains("accounts@karoocoffee.co.za", mail.To, StringComparison.Ordinal);
        Assert.Contains("INV-0001", mail.Subject, StringComparison.Ordinal);
        Assert.False(mail.CanSendLater);
        // With nowhere to pay online, the wording doesn't offer it.
        Assert.DoesNotContain("[Online", mail.Body, StringComparison.Ordinal);
        var file = Assert.Single(mail.Files);
        Assert.Equal("Invoice INV-0001.pdf", file.Name);
        Assert.StartsWith("%PDF", Encoding.ASCII.GetString(file.Data![..4]), StringComparison.Ordinal);
        Assert.Null(shell.Services.Store.Get(onPc.Id)!.Delivery.Emailed);

        Assert.True((await mail.SendNowAsync()).Sent);
        var sent = Assert.Single(smtp.Sent);
        Assert.Contains("application/pdf", sent, StringComparison.OrdinalIgnoreCase);
        await Both();
        onPc = pcStore.Get(onPc.Id)!;
        Assert.Equal((DocumentStatus.Issued, "INV-0001"), (onPc.Status, onPc.Own!.Number));
        Assert.NotNull(onPc.Delivery.Emailed);

        // The PC's next one counts on from it, as the server gives both.
        var given = await new NumberGiver(pcStore, () => pc, () => true).AskAsync(SharedNumbers.Invoices, null, "INV-0001", "another", Cancel);
        Assert.Equal("INV-0002", given.Number);
        Assert.Empty(shell.Services.Sync.DocumentsToSend);
    }

    private async Task<(DocumentViewModel Page, ComposeViewModel Mail)> FinalWithItsMailOpen()
    {
        await SignIn(new DocumentSettings { UseXero = false, InvoiceDueDays = 14 });
        var edit = await New(quote: false);
        edit.PickClientCommand.Execute("Karoo Coffee Roasters");
        edit.AddPriceCommand.Execute(Assert.Single(edit.PriceChoices));
        edit.SaveCommand.Execute(null);
        var page = Assert.IsType<DocumentViewModel>(shell.Current);
        await page.Reading;
        await page.EmailCommand.ExecuteAsync(null);
        await page.ConfirmIssueCommand.ExecuteAsync(null);
        return (page, Assert.IsType<ComposeViewModel>(shell.Current));
    }

    private static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 3000 && !done(); i++)
            await Task.Delay(10, Cancel);
        Assert.True(done());
    }

    [Fact] // B4
    public async Task An_invoices_mail_kept_in_drafts_and_sent_from_there_later_marks_it_emailed()
    {
        imap.AddFolder("Drafts");
        var (page, mail) = await FinalWithItsMailOpen();
        var id = page.Stored!.Id;
        shell.Services.Store.SaveMailFolder(new MailFolder { AccountId = "info", Path = "Drafts", Name = "Drafts", Role = FolderRole.Drafts });

        // Not sent after all: kept in Drafts, where the draft says which invoice it is the mail for.
        await mail.KeepDraftCommand.ExecuteAsync(null);
        var kept = Assert.Single(imap.Added, a => a.Folder == "Drafts").Mail;
        Assert.Contains("X-Webignite-Document: " + id, kept, StringComparison.Ordinal);
        Assert.Null(shell.Services.Store.Get(id)!.Delivery.Emailed);

        // Opened from Drafts another day and sent: the invoice is emailed, as if it had gone the first time.
        var mailbox = shell.Services.Store.ListMailAccounts().Single();
        var source = Encoding.UTF8.GetBytes(kept);
        var again = ComposeViewModel.FromDrafts(shell, mailbox, Webignite.Mail.MailComposer.FromDraft(source, mailbox, mail.DraftUid!.Value), source);
        Assert.False(again.CanSendLater);
        Assert.True((await again.SendNowAsync()).Sent);
        Assert.NotNull(shell.Services.Store.Get(id)!.Delivery.Emailed);
        // The mark is for Ignis alone, not for the client.
        Assert.DoesNotContain("X-Webignite-Document", Assert.Single(smtp.Sent), StringComparison.Ordinal);

        // Any other draft is only a mail.
        var plain = Encoding.UTF8.GetBytes("From: info@webignite.co.za\r\nTo: a@b.example\r\nSubject: Hello\r\nMIME-Version: 1.0\r\nContent-Type: text/plain\r\n\r\nHi\r\n");
        Assert.True(ComposeViewModel.FromDrafts(shell, mailbox, Webignite.Mail.MailComposer.FromDraft(plain, mailbox, 99), plain).CanSendLater);
    }

    [Fact] // B4
    public async Task Email_is_not_offered_again_while_the_invoices_mail_is_on_its_way()
    {
        var (page, mail) = await FinalWithItsMailOpen();
        Assert.False(page.IsMailing);

        // Send: back on the invoice with Undo on the note, and the mail not yet gone.
        mail.SendCommand.Execute(null);
        Assert.Same(page, shell.Current);
        Assert.True(page.IsMailing);
        Assert.False(page.CanEmail);

        // Undo: the mail is open again and has not gone, so it can be emailed.
        await shell.Note!.ActCommand.ExecuteAsync(null);
        await Until(() => !page.IsMailing);
        Assert.True(page.CanEmail);
        Assert.Empty(smtp.Sent);
    }

    [Fact]
    public async Task A_quote_becomes_an_invoice_a_draft_can_be_deleted_and_what_is_typed_survives_leaving_the_app()
    {
        await SignIn(new DocumentSettings { UseXero = false });
        var edit = await New(quote: true);
        edit.PickClientCommand.Execute("Karoo Coffee Roasters");
        edit.AddPriceCommand.Execute(edit.PriceChoices[0]);
        // Another app opened over it: kept as a draft, in case Android closes Ignis there.
        shell.WentAway(DateTimeOffset.Now);
        await shell.Sending;
        var kept = Assert.Single(shell.Services.Store.List(DocumentKind.Quote));
        shell.CameBack(DateTimeOffset.Now);
        edit.Reference = "Shop";
        edit.SaveCommand.Execute(null);
        Assert.Equal("Shop", Assert.Single(shell.Services.Store.List(DocumentKind.Quote)).Document.Reference);

        var (issued, problem) = await shell.Services.Billing.IssueAsync(kept.Id, Cancel);
        Assert.Null(problem);
        var page = Assert.IsType<DocumentViewModel>(shell.Current);
        await page.Reading;
        await page.ShownAsync();
        Assert.True(page is { CanChange: false, CanInvoice: true });
        page.MakeInvoiceCommand.Execute(null);
        var invoice = Assert.IsType<DocumentEditViewModel>(shell.Current);
        invoice.SaveCommand.Execute(null);
        var bill = Assert.Single(shell.Services.Store.List(DocumentKind.Invoice));
        Assert.Equal((issued!.Id, "Shop"), (bill.FromQuote, bill.Document.Reference));
        await Both();
        Assert.Single(pcStore.List(DocumentKind.Invoice));

        var draft = Assert.IsType<DocumentViewModel>(shell.Current);
        await draft.Reading;
        draft.DeleteCommand.Execute(null);
        draft.ConfirmDeleteCommand.Execute(null);
        await Both();
        Assert.Empty(pcStore.List(DocumentKind.Invoice));
        await shell.Note!.Act();
        await Both();
        Assert.Equal(bill.Id, Assert.Single(pcStore.List(DocumentKind.Invoice)).Id);
        // Made final, its quote is marked invoiced.
        Assert.Null((await shell.Services.Billing.IssueAsync(bill.Id, Cancel)).Problem);
        await Both();
        Assert.Equal(Settlement.Invoiced, pcStore.Get(kept.Id)!.Settled!.As);
    }

    [Fact]
    public async Task Half_typed_or_not_sent_yet_nothing_is_lost_by_opening_something_else_or_signing_out()
    {
        await SignIn(new DocumentSettings { UseXero = false });
        var edit = await New(quote: true);
        edit.PickClientCommand.Execute("Karoo Coffee Roasters");
        edit.AddPriceCommand.Execute(edit.PriceChoices[0]);
        shell.Open(PhonePlaces.Calendar);
        Assert.Single(shell.Services.Store.List(DocumentKind.Quote));

        // Left without saving, it's gone, as asked.
        edit = await New(quote: true);
        edit.PickClientCommand.Execute("Karoo Coffee Roasters");
        Assert.True(shell.Back());
        edit.LeaveItCommand.Execute(null);
        Assert.IsType<BillingViewModel>(shell.Current);
        Assert.Single(shell.Services.Store.List(DocumentKind.Quote));

        // Signing out sends it first.
        Assert.Single(shell.Services.Sync.DocumentsToSend);
        var settings = new SettingsViewModel(shell);
        shell.Go(settings);
        settings.SignOutCommand.Execute(null);
        await settings.ConfirmSignOutCommand.ExecuteAsync(null);
        Assert.False(shell.Services.Account.IsSignedIn);
        Assert.True((await pcSync.SyncAsync(Cancel)).Worked);
        Assert.Single(pcStore.List(DocumentKind.Quote));
    }

    private sealed class StandInXero(LocalStore store) : IPhoneXero
    {
        public List<string> Asked { get; } = [];
        public string? SaysNo { get; set; }

        public Task<string?> ToXeroAsync(string documentId)
        {
            Asked.Add("draft");
            store.Update(documentId, s => s with { Status = DocumentStatus.InXero, Xero = s.Xero with { Id = "x1", Number = "QU-0044", State = XeroWriteState.Verified } });
            return Task.FromResult<string?>(null);
        }

        public Task<string?> EmailAsync(string documentId, string? to, string? cc, DateTimeOffset asked)
        {
            Asked.Add($"mail {to}");
            return Task.FromResult(SaysNo);
        }
    }

    private sealed class NoDiary : IPhoneDiary
    {
        public string? Diary => null;
        public Task<(Core.Calendar.CalendarEvent? Added, string? Problem)> AddAsync(Core.Calendar.CalendarEvent entry) => throw new NotSupportedException();
        public Task<string?> ChangeAsync(Core.Calendar.CalendarEvent changed) => throw new NotSupportedException();
        public Task<string?> DeleteAsync(Core.Calendar.CalendarEvent entry) => throw new NotSupportedException();
    }

    [Fact]
    public async Task With_xero_the_pc_puts_it_there_and_emails_it_when_the_phone_asks()
    {
        await SignIn(new DocumentSettings { UseXero = true });
        var xero = new StandInXero(pcStore);
        var projects = new ProjectService(pcStore, () => "me", null, folder);
        async Task PcDoesIt()
        {
            shell.Services.SendsAll = true;
            await Both();
            Assert.False((await new PhoneChangesTaker(pcStore, projects, new NoDiary(), xero).ApplyAsync()).Waiting);
            await Both();
            shell.Services.SendsAll = false;
        }
        var edit = await New(quote: true);
        edit.PickClientCommand.Execute("Karoo Coffee Roasters");
        edit.AddPriceCommand.Execute(edit.PriceChoices[0]);
        edit.SaveCommand.Execute(null);
        var page = Assert.IsType<DocumentViewModel>(shell.Current);
        await page.Reading;
        Assert.True(page is { CanGoToXero: true, CanEmail: true, HasPdf: false });
        page.PutInXeroCommand.Execute(null);
        Assert.True(page is { IsWaiting: true, CanChange: false, CanEmail: false });
        await PcDoesIt();
        await page.ShownAsync();
        Assert.Equal("Quote QU-0044", page.Title);
        Assert.False(page.IsWaiting);

        // Who it goes to is asked first, filled in with the client's address.
        await page.EmailCommand.ExecuteAsync(null);
        Assert.True(page.AskingWho);
        Assert.Equal("accounts@karoocoffee.co.za", page.To);
        page.To = "thandi";
        page.ConfirmWhoCommand.Execute(null);
        Assert.True(page.MessageIsProblem);
        page.To = "thandi@karoocoffee.co.za";
        page.ConfirmWhoCommand.Execute(null);
        xero.SaysNo = "It is declined in Xero, so it can't be sent.";
        await PcDoesIt();
        Assert.Equal(["draft", "mail thandi@karoocoffee.co.za"], xero.Asked);
        shell.SayNotDone();
        Assert.Contains("It is declined in Xero", shell.Note!.Text, StringComparison.Ordinal);
        Assert.Contains("QU-0044", shell.Note.Text, StringComparison.Ordinal);
    }
}
