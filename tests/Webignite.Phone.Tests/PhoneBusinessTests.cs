using System.Security.Cryptography;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Webignite.Core.Clients;
using Webignite.Core.Documents;
using Webignite.Core.Phone;
using Webignite.Core.Projects;
using Webignite.Data;
using Webignite.Phone.ViewModels;
using Webignite.Services;

namespace Webignite.Phone.Tests;

/// <summary>Clients, quotes, invoices and my tasks coming from the PC to the phone through the real sync server, in memory.</summary>
public sealed class PhoneBusinessTests : IAsyncDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("ignis-phone-business-").FullName;
    private readonly WebApplicationFactory<Program> server;
    private readonly LocalStore pcStore;
    private readonly AccountClient pc;
    private readonly SyncService pcSync;
    private readonly StandInPhone phone = new();
    private readonly PhoneShell shell;
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.Now);

    public PhoneBusinessTests()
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
        shell = new PhoneShell(new PhoneServices(phone, syncHandler: server.Server.CreateHandler()) { FetchReleases = _ => Task.FromResult("[]") });
    }

    public async ValueTask DisposeAsync()
    {
        await shell.DisposeAsync();
        pcSync.Dispose();
        pc.Dispose();
        pcStore.Dispose();
        await server.DisposeAsync();
        phone.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(folder, recursive: true);
    }

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private static StoredDocument InXero(DocumentKind kind, string number, decimal total, DateOnly due, decimal? owing, string customer = "Karoo Coffee Roasters") => new()
    {
        Id = StoredDocument.NewId(),
        Status = DocumentStatus.InXero,
        Xero = new XeroLink { Id = Guid.NewGuid().ToString(), Number = number, Status = XeroStatuses.Authorised, AmountDue = owing, Checked = DateTimeOffset.UtcNow },
        Settled = owing == 0 ? new SettledState { On = DateTimeOffset.UtcNow, As = Settlement.Paid } : null,
        Document = new Document
        {
            Kind = kind,
            Origin = DocumentOrigin.New,
            Customer = new Customer { Name = customer },
            Date = due.AddDays(-14),
            DueOrExpiryDate = due,
            Lines = [new Line { Description = "Website care, November", Quantity = 1, UnitPrice = total }, new Line { Description = "Thank you!" }],
            Subtotal = total,
            Total = total,
        },
    };

    [Fact]
    public async Task Clients_quotes_and_invoices_from_the_pc_show_on_the_phone_to_call_mail_and_read()
    {
        Assert.True((await pc.SignUpAsync("eddie@webignite.co.za", "karoo rooibos sunrise", "Webignite", null, Cancel)).Worked);
        pcStore.SaveClient(new Client
        {
            Id = "karoo", Name = "Karoo Coffee Roasters", ContactPerson = "Thandi Mokoena", Phone = "021 555 0101",
            Email = "accounts@karoocoffee.co.za", Website = "karoocoffee.co.za",
        });
        pcStore.SaveClient(new Client { Id = "fynbos", Name = "Fynbos Physio" });
        pcStore.SaveContact(new Person
        {
            Id = "thandi", Name = "Thandi Mokoena", Role = "Owner", ClientId = "karoo", Changed = DateTimeOffset.UtcNow,
            Phones = [new ContactWay("Mobile", "082 555 0199")], Emails = [new ContactWay("Work", "thandi@karoocoffee.co.za")],
        });
        var overdue = pcStore.Save(InXero(DocumentKind.Invoice, "INV-0107", 2725m, Today.AddDays(-10), 2725m));
        pcStore.Save(InXero(DocumentKind.Invoice, "INV-0100", 1500m, Today.AddDays(-40), 0m));
        pcStore.Save(InXero(DocumentKind.Quote, "QU-0012", 14500m, Today.AddDays(20), null));
        Assert.True((await pcSync.SyncAsync(Cancel)).Worked);

        shell.Start();
        Assert.False(shell.ShowsTabs);

        // Signed in from the PC's code, the business comes over and the tabs show.
        var code = (await pc.PairPhoneAsync(Cancel)).Value!;
        var (handover, _) = PhoneSignIn.Open(code.Payload, code.Code, DateTimeOffset.UtcNow);
        Assert.True((await shell.Services.Account.SignInFromPcAsync(handover! with { ServerAddress = "http://localhost" }, phone.DeviceName, Cancel)).Worked);
        shell.SignInChanged();
        Assert.True(shell.ShowsTabs);
        Assert.True((await shell.Services.SyncBusinessAsync(Cancel)).Worked);

        shell.ShowClientsCommand.Execute(null);
        var clients = Assert.IsType<ClientsViewModel>(shell.Current);
        // Read from the phone away from the screen.
        await clients.Reading;
        Assert.True(shell.OnClients);
        Assert.Equal(["Fynbos Physio", "Karoo Coffee Roasters"], clients.Clients.Select(c => c.Name));
        Assert.Equal("2 clients, " + Money.Show(2725m) + " owed by 1", clients.Headline);
        var karoo = clients.Clients[1];
        Assert.Equal("Thandi Mokoena", karoo.Detail);
        Assert.Equal(Money.Show(2725m) + " owed", karoo.OwedText);
        StartsWith("Updated at ", clients.Subtitle);

        // Locked, the clients are there to call and mail, with no amount anywhere, until the fingerprint.
        shell.LockNow();
        Assert.False(shell.IsLocked);
        Assert.Equal("2 clients", clients.Headline);
        Assert.All(clients.Clients, c => Assert.Equal("", c.OwedText));
        clients.OpenCommand.Execute(clients.Clients[1]);
        var locked = Assert.IsType<ClientViewModel>(shell.Current);
        await locked.Reading;
        Assert.True(locked.HasPhone);
        Assert.True(locked.HidesMoney);
        Assert.False(locked.HasDocuments);
        Assert.False(locked.IsOwing);
        await locked.ShowMoneyCommand.ExecuteAsync(null);
        Assert.False(locked.HidesMoney);
        Assert.True(locked.HasDocuments);
        Assert.True(locked.IsOwing);
        shell.Back();
        await clients.Reading;
        Assert.Equal("2 clients, " + Money.Show(2725m) + " owed by 1", clients.Headline);

        clients.Search = "physio";
        Assert.Equal("Fynbos Physio", Assert.Single(clients.Clients).Name);
        clients.Search = "bakery";
        Assert.True(clients.IsEmpty);
        Assert.Equal("No client matches that.", clients.EmptyText);
        clients.ClearSearchCommand.Execute(null);

        // A client's page: call or mail them in one tap, their people, and what they owe.
        clients.OpenCommand.Execute(karoo);
        var client = Assert.IsType<ClientViewModel>(shell.Current);
        await client.Reading;
        Assert.False(shell.ShowsTabs);
        Assert.Equal("Karoo Coffee Roasters", client.Title);
        Assert.Equal(Money.Show(2725m) + " owed, " + Money.Show(2725m) + " of it overdue", client.Owed);
        Assert.Equal(3, client.Documents.Count);
        var thandi = Assert.Single(client.People);
        Assert.Equal("Owner", thandi.Role);
        client.CallCommand.Execute(null);
        Assert.Equal("tel:0215550101", phone.Links[^1].OriginalString);
        client.CallPersonCommand.Execute(thandi);
        Assert.Equal("tel:0825550199", phone.Links[^1].OriginalString);
        // No mailbox on the phone yet: the phone's own mail app.
        client.MailPersonCommand.Execute(thandi);
        Assert.Equal("mailto:thandi@karoocoffee.co.za", phone.Links[^1].OriginalString);
        client.OpenWebsiteCommand.Execute(null);
        Assert.Equal("https://karoocoffee.co.za/", phone.Links[^1].AbsoluteUri);

        // One invoice, to read.
        client.OpenDocumentCommand.Execute(client.Documents.Single(d => d.Number == "INV-0107"));
        var invoice = Assert.IsType<DocumentViewModel>(shell.Current);
        await invoice.Reading;
        Assert.Equal("Invoice INV-0107", invoice.Title);
        Assert.Equal("Karoo Coffee Roasters", invoice.Subtitle);
        Assert.Equal("Overdue", invoice.Status);
        Assert.True(invoice.IsOverdue);
        Assert.Equal(Money.Show(2725m), invoice.Total);
        Assert.Equal(["1 × " + Money.Show(2725m), ""], invoice.Lines.Select(l => l.Sum));
        Assert.True(invoice.HasClient);

        // Back to the list, and Android's back from Clients goes to mail.
        Assert.True(shell.Back());
        Assert.True(shell.Back());
        Assert.Same(clients, shell.Current);
        Assert.True(shell.Back());
        Assert.True(shell.OnMail);

        // Billing: invoices first, quotes a tap away.
        shell.ShowBillingCommand.Execute(null);
        var billing = Assert.IsType<BillingViewModel>(shell.Current);
        // Read from the phone away from the screen.
        await billing.Reading;
        Assert.Equal(["INV-0107", "INV-0100"], billing.Documents.Select(d => d.Number));
        Assert.Equal("2 invoices, " + Money.Show(2725m) + " owed, 1 overdue", billing.Headline);
        Assert.True(billing.Documents[0].IsOverdue);
        Assert.True(billing.Documents[1].IsDone);
        billing.ShowQuotesCommand.Execute(null);
        Assert.Equal("QU-0012", Assert.Single(billing.Documents).Number);
        billing.Search = "karoo";
        Assert.Single(billing.Documents);
        billing.ShowInvoicesCommand.Execute(null);
        billing.Search = "INV-0107";
        Assert.Equal(overdue.Id, Assert.Single(billing.Documents).Stored.Id);

        // A change on the PC comes over when the list is pulled down.
        pcStore.SaveClient(pcStore.GetClient("fynbos")! with { ContactPerson = "Pieter" });
        Assert.True((await pcSync.SyncAsync(Cancel)).Worked);
        shell.ShowClientsCommand.Execute(null);
        clients = Assert.IsType<ClientsViewModel>(shell.Current);
        // Read from the phone away from the screen.
        await clients.Reading;
        await clients.Refresh();
        Assert.Equal("Pieter", clients.Clients[0].Detail);

        // Signed out, the business goes from the phone, and so do the tabs.
        var settings = new SettingsViewModel(shell);
        shell.Go(settings);
        settings.SignOutCommand.Execute(null);
        await settings.ConfirmSignOutCommand.ExecuteAsync(null);
        Assert.Empty(shell.Services.Store.ListClients());
        Assert.Empty(shell.Services.Store.List());
        Assert.False(shell.ShowsTabs);
        Assert.Same(settings, shell.Current);
        Assert.True(shell.Back());
        Assert.True(shell.OnMail);
    }

    [Fact]
    public async Task My_day_shows_my_tasks_from_the_pc_by_when_they_are_due()
    {
        Assert.True((await pc.SignUpAsync("eddie@webignite.co.za", "karoo rooibos sunrise", "Webignite", null, Cancel)).Worked);
        var me = pcStore.GetSetting<TeamSettings>("team")!.Me!.Id;
        var stamp = new Stamp(me, DateTimeOffset.UtcNow);
        pcStore.SaveClient(new Client { Id = "karoo", Name = "Karoo Coffee Roasters" });
        var invoice = pcStore.Save(InXero(DocumentKind.Invoice, "INV-0107", 2725m, Today.AddDays(-10), 2725m));
        pcStore.SaveProject(new Project { Id = "site", Name = "Karoo website", ClientId = "karoo", Created = stamp, Changed = stamp });
        pcStore.SaveProjectTask(new ProjectTask
        {
            Id = "late", ProjectId = "site", Title = "Send the sitemap", Due = Today.AddDays(-2), Created = stamp, Changed = stamp,
            WaitingFor = "Thandi", WaitingSince = Today.AddDays(-2), Notes = "The one with the shop pages.",
        });
        pcStore.SaveProjectTask(new ProjectTask { Id = "today", ProjectId = "site", Title = "Check the menu", Due = Today, Created = stamp, Changed = stamp });
        pcStore.SaveTask(new Webignite.Core.Tasks.TaskItem { Id = "chase", Title = "Chase INV-0107", DocumentId = invoice.Id });
        pcStore.SaveEvent(new Webignite.Core.Calendar.CalendarEvent
        {
            Id = "standup", Title = "Kendal stand-up", Date = Today, Start = new TimeOnly(23, 58), End = new TimeOnly(23, 59),
            JoinLink = "https://meet.example.com/kendal", Attendees = ["Thandi Mokoena"], Notes = "Bring the sitemap.",
        });
        pcStore.SaveEvent(new Webignite.Core.Calendar.CalendarEvent { Id = "site", Title = "Site visit", Date = Today.AddDays(1), Location = "14 Bree Street, Cape Town" });

        shell.Start();
        var code = (await pc.PairPhoneAsync(Cancel)).Value!;
        var (handover, _) = PhoneSignIn.Open(code.Payload, code.Code, DateTimeOffset.UtcNow);
        Assert.True((await shell.Services.Account.SignInFromPcAsync(handover! with { ServerAddress = "http://localhost" }, phone.DeviceName, Cancel)).Worked);
        shell.SignInChanged();

        // Before a PC sends them, My day says how to get them over.
        Assert.True((await pcSync.SyncAsync(Cancel)).Worked);
        shell.ShowMyDayCommand.Execute(null);
        var myDay = Assert.IsType<MyDayViewModel>(shell.Current);
        // Read from the phone away from the screen.
        await myDay.Reading;
        await myDay.Refresh();
        Assert.True(shell.OnMyDay);
        Assert.True(myDay.IsEmpty);
        Assert.False(myDay.HasCopy);
        Assert.Contains("Put Ignis on a phone", myDay.EmptyText, StringComparison.Ordinal);

        // Once the PC sends them, they show by when they're due.
        pcSync.SendMyWorkToPhone();
        Assert.True((await pcSync.SyncAsync(Cancel)).Worked);
        await myDay.Refresh();
        Assert.Equal(["Overdue", "Today", "No due date"], myDay.Groups.Select(g => g.Title));
        Assert.Equal("1 overdue, 1 due today.", myDay.Headline);
        var late = Assert.Single(myDay.Groups[0].Rows);
        Assert.True(late.IsOverdue);
        Assert.Equal("Karoo website · Waiting on Thandi for 2 days", late.Detail);
        Assert.Equal("To-do", Assert.Single(myDay.Groups[2].Rows).Detail);

        // A task: when it's due, who it waits on, its notes, and its client a tap away.
        myDay.OpenCommand.Execute(late);
        var task = Assert.IsType<TaskViewModel>(shell.Current);
        await task.Reading;
        Assert.Equal("Task", task.Title);
        Assert.Equal("Karoo website", task.Subtitle);
        Assert.True(task.IsOverdue);
        Assert.Equal("The one with the shop pages.", task.Notes);
        Assert.Equal("Waiting on Thandi for 2 days", task.Waiting);
        Assert.True(task.HasClient);
        task.OpenClientCommand.Execute(null);
        Assert.Equal("Karoo Coffee Roasters", Assert.IsType<ClientViewModel>(shell.Current).Title);
        Assert.True(shell.Back());
        Assert.True(shell.Back());

        // A to-do about an invoice opens it.
        myDay.OpenCommand.Execute(myDay.Groups[2].Rows[0]);
        var chase = Assert.IsType<TaskViewModel>(shell.Current);
        await chase.Reading;
        Assert.Equal("To-do", chase.Title);
        Assert.Equal("No due date", chase.Due);
        Assert.Equal("Invoice INV-0107", chase.DocumentName);
        chase.OpenDocumentCommand.Execute(null);
        await Assert.IsType<DocumentViewModel>(shell.Current).Reading;
        Assert.True(shell.Back());
        Assert.True(shell.Back());
        Assert.Same(myDay, shell.Current);

        // Today's calendar sits on top of My day; Calendar has the days ahead.
        Assert.Equal("Kendal stand-up", Assert.Single(myDay.Today).Title);
        Assert.StartsWith("1 thing in your calendar today", myDay.TodayLine, StringComparison.Ordinal);
        shell.ShowCalendarCommand.Execute(null);
        var calendar = Assert.IsType<CalendarViewModel>(shell.Current);
        // Read from the phone away from the screen.
        await calendar.Reading;
        await calendar.ShownAsync();
        Assert.True(shell.OnCalendar);
        Assert.True(calendar.IsMonth);
        Assert.Equal("Today", calendar.PickedTitle);
        Assert.Equal("Online", Assert.Single(calendar.PickedEntries).Where);
        calendar.ShowDayCommand.Execute(null);
        calendar.GoOn();
        Assert.Equal("Tomorrow", calendar.Heading);
        Assert.Equal("All day", Assert.Single(calendar.AllDay).Times);
        calendar.GoTodayCommand.Execute(null);
        Assert.Single(calendar.Blocks);
        calendar.OpenCommand.Execute(calendar.Blocks[0].Row);
        var standUp = Assert.IsType<EventViewModel>(shell.Current);
        await standUp.Reading;
        Assert.True(standUp.CanJoin);
        Assert.Equal("Thandi Mokoena", standUp.People);
        standUp.JoinCommand.Execute(null);
        Assert.Equal("https://meet.example.com/kendal", phone.Links[^1].OriginalString);
        Assert.True(shell.Back());
        calendar.GoOn();
        calendar.OpenCommand.Execute(calendar.AllDay[0]);
        var visit = Assert.IsType<EventViewModel>(shell.Current);
        await visit.Reading;
        Assert.False(visit.CanJoin);
        visit.OpenMapCommand.Execute(null);
        Assert.StartsWith("geo:0,0?q=14%20Bree%20Street", phone.Links[^1].OriginalString, StringComparison.Ordinal);
        Assert.True(shell.Back());
        Assert.True(shell.Back());
        Assert.True(shell.OnMail);

        // Signed out, the tasks go from the phone with the rest.
        var settings = new SettingsViewModel(shell);
        shell.Go(settings);
        settings.SignOutCommand.Execute(null);
        await settings.ConfirmSignOutCommand.ExecuteAsync(null);
        Assert.Null(shell.Services.MyWork());
        Assert.Null(shell.Services.MyCalendar());
        Assert.Null(shell.Services.Account.PersonalKey);
        Assert.DoesNotContain(myDay, new[] { shell.Current });
    }

    [Fact]
    public async Task A_phone_signed_in_without_the_personal_key_says_how_to_open_the_calendar()
    {
        Assert.True((await pc.SignUpAsync("eddie@webignite.co.za", "karoo rooibos sunrise", "Webignite", null, Cancel)).Worked);
        pcStore.SaveEvent(new Webignite.Core.Calendar.CalendarEvent { Id = "e1", Title = "Dentist", Date = Today });
        shell.Start();
        var code = (await pc.PairPhoneAsync(Cancel)).Value!;
        var (handover, _) = PhoneSignIn.Open(code.Payload, code.Code, DateTimeOffset.UtcNow);
        // As a phone signed in before Ignis sent calendars: no personal key came with the code.
        Assert.True((await shell.Services.Account.SignInFromPcAsync(handover! with { ServerAddress = "http://localhost", PersonalKey = null }, phone.DeviceName, Cancel)).Worked);
        shell.SignInChanged();
        pcSync.SendMyWorkToPhone();
        Assert.True((await pcSync.SyncAsync(Cancel)).Worked);

        Assert.True((await shell.Services.SyncBusinessAsync(Cancel)).Worked);
        Assert.True(shell.Services.CalendarLocked);
        shell.ShowCalendarCommand.Execute(null);
        var calendar = Assert.IsType<CalendarViewModel>(shell.Current);
        // Read from the phone away from the screen.
        await calendar.Reading;
        await calendar.ShownAsync();
        Assert.True(calendar.IsLocked);
        Assert.True(calendar.IsEmpty);
        Assert.Contains("sign in from the PC again", calendar.EmptyText, StringComparison.Ordinal);
        calendar.OpenSettingsCommand.Execute(null);
        Assert.IsType<SettingsViewModel>(shell.Current);
    }

    [Fact]
    public async Task Mailboxes_on_the_pc_come_to_the_phone_by_themselves_and_follow_changes_there()
    {
        Assert.True((await pc.SignUpAsync("eddie@webignite.co.za", "karoo rooibos sunrise", "Webignite", null, Cancel)).Worked);
        var pcSecrets = new MemorySecretStore();
        using var sending = new SyncService(pcStore, pc) { MailPassword = a => pcSecrets.Read(Webignite.Mail.MailService.SecretName(a)) };
        // Nothing listens there, so fetching the folders fails at once and the mailbox is kept all the same.
        var info = pcStore.SaveMailAccount(new Webignite.Core.Mail.MailAccount
            { Id = "pc-info", DisplayName = "Webignite", Address = "info@webignite.co.za", ImapHost = "127.0.0.1", ImapPort = 1, SmtpHost = "127.0.0.1", SmtpPort = 1 });
        pcSecrets.Write(Webignite.Mail.MailService.SecretName(info), "karoo-sunrise");

        shell.Start();
        var handByHand = shell.Services.Store.SaveMailAccount(new Webignite.Core.Mail.MailAccount
            { Id = "own", DisplayName = "Me", Address = "eddie.home@gmail.com", ImapHost = "127.0.0.1", ImapPort = 1, SmtpHost = "127.0.0.1", SmtpPort = 1 });
        var code = (await pc.PairPhoneAsync(Cancel)).Value!;
        var (handover, _) = PhoneSignIn.Open(code.Payload, code.Code, DateTimeOffset.UtcNow);
        Assert.True((await shell.Services.Account.SignInFromPcAsync(handover! with { ServerAddress = "http://localhost" }, phone.DeviceName, Cancel)).Worked);
        shell.SignInChanged();
        sending.SendMyWorkToPhone();
        Assert.True((await sending.SyncAsync(Cancel)).Worked);

        Assert.True((await shell.Services.SyncBusinessAsync(Cancel)).Worked);
        var mailboxes = shell.Services.Store.ListMailAccounts();
        var came = Assert.Single(mailboxes, a => a.Address == "info@webignite.co.za");
        Assert.NotEqual("pc-info", came.Id);
        Assert.Equal("karoo-sunrise", phone.Secrets.Read(Webignite.Mail.MailService.SecretName(came)));

        // A new password on the PC follows; the mailbox the PC no longer has goes; the one added by hand stays.
        pcSecrets.Write(Webignite.Mail.MailService.SecretName(info), "new-password");
        Assert.True((await sending.SyncAsync(Cancel)).Worked);
        Assert.True((await shell.Services.SyncBusinessAsync(Cancel)).Worked);
        Assert.Equal("new-password", phone.Secrets.Read(Webignite.Mail.MailService.SecretName(came)));
        pcStore.DeleteMailAccount(info.Id);
        Assert.True((await sending.SyncAsync(Cancel)).Worked);
        Assert.True((await shell.Services.SyncBusinessAsync(Cancel)).Worked);
        Assert.Equal([handByHand.Address], shell.Services.Store.ListMailAccounts().Select(a => a.Address));
        Assert.Null(phone.Secrets.Read(Webignite.Mail.MailService.SecretName(came)));

        // Nor does the PC take its own copy in, as with the calendar.
        Assert.Null(sending.MyMailboxesOf(pcStore.GetSetting<TeamSettings>("team")!.Me!.Id));
    }

    private static void StartsWith(string start, string? text) =>
        Assert.True(text?.StartsWith(start, StringComparison.Ordinal) == true, text);
}
