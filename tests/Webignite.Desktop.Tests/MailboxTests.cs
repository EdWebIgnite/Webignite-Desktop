using Webignite.Core.Clients;
using Webignite.Core.Mail;
using Webignite.Core.Projects;
using Webignite.Data;
using Webignite.Desktop.ViewModels;
using Webignite.Mail;
using Webignite.Tests;
using Webignite.Xero.Auth;

namespace Webignite.Desktop.Tests;

/// <summary>The mailbox on a client's page and on My pages: whose mail it lists, a part at a time, and what can be done there.</summary>
public sealed class MailboxTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Now;
    private readonly List<MailSummary> onServer = [];
    private int asks;

    private static MailSummary Mail(uint uid, string from, string to, string subject, string folder = "INBOX", bool seen = false, params string[] keywords) => new()
    {
        AccountId = "sam", Folder = folder, Uid = uid, Subject = subject, Date = Now.AddHours(-uid), Seen = seen, MessageId = $"{folder}{uid}@x",
        From = new MailPerson(null, from), To = [new MailPerson(null, to)], Keywords = keywords,
    };

    private static MailSummary In(uint uid, string subject, string folder = "INBOX", bool seen = false, params string[] keywords) =>
        Mail(uid, "thandi@karoo.example", "sam@bosveld.example", subject, folder, seen, keywords);

    private void Serve(TestApp app)
    {
        app.Store.SaveMailAccount(new MailAccount { Id = "sam", DisplayName = "Sam", Address = "sam@bosveld.example", ImapHost = "mail.example", SmtpHost = "mail.example" });
        foreach (var (path, role) in new[] { ("INBOX", FolderRole.Inbox), ("Sent", FolderRole.Sent), ("Karoo", FolderRole.Other), ("Trash", FolderRole.Trash) })
            app.Store.SaveMailFolder(new MailFolder { AccountId = "sam", Path = path, Name = path, Role = role });
        app.Services.Clients.SaveDetails(new Client { Id = "k", Name = "Karoo Studio", Email = "accounts@karoo.example" });
        app.Services.MailBeyond.Asking = (_, wanted, _, _) =>
        {
            asks++;
            return Task.FromResult<IReadOnlyList<IReadOnlyList<MailSummary>>>([.. wanted.Select(_ => (IReadOnlyList<MailSummary>)[.. onServer])]);
        };
    }

    private static async Task Settled(MailboxViewModel box)
    {
        await box.Loaded;
        await box.Asked;
        await box.Loaded;
    }

    private static string[] Subjects(MailboxViewModel box) => [.. box.Mail.Messages.Select(m => m.Subject)];

    [Fact]
    public Task A_clients_mailbox_has_their_mail_in_every_folder_but_trash_and_then_what_the_server_has() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        Serve(app);
        onServer.Add(In(900, "From last year", "Karoo"));
        app.Store.SaveMailSummaries([
            In(1, "New plans"), In(2, "Signed off", "Karoo", true), In(3, "Thrown away", "Trash"),
            Mail(4, "sam@bosveld.example", "accounts@karoo.example", "Our answer", "Sent", true),
            Mail(5, "x@other.example", "sam@bosveld.example", "Someone else"),
        ]);
        using var box = new MailboxViewModel(app.Services, MailScope.Client("k"));
        await Settled(box);
        Assert.Equal(["New plans", "Signed off", "Our answer", "From last year"], Subjects(box));
        Assert.Equal("Mail, Karoo Studio, 2 unread", box.Heading);
        Assert.Equal("Write a mail to Karoo Studio", box.WriteTip);

        box.Side = MailSide.Sent;
        await Settled(box);
        Assert.Equal(["Our answer"], Subjects(box));
        box.Side = MailSide.Received;
        await Settled(box);
        Assert.Equal(["New plans", "Signed off", "From last year"], Subjects(box));
        box.Side = MailSide.Unread;
        await Settled(box);
        Assert.Equal(["New plans", "From last year"], Subjects(box));
    });

    [Fact]
    public Task It_lists_a_part_at_a_time_and_asks_the_server_only_at_the_end() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        Serve(app);
        onServer.Add(In(900, "From last year", "Karoo"));
        app.Store.SaveMailSummaries([.. Enumerable.Range(1, 150).Select(i => In((uint)i, $"Mail {i}"))]);
        using var box = new MailboxViewModel(app.Services, MailScope.Client("k"));
        await Settled(box);
        Assert.Equal(60, box.Mail.Messages.Count);
        Assert.False(box.CanAskOlder);
        box.More();
        await Settled(box);
        Assert.Equal(150, box.Mail.Messages.Count);
        Assert.Equal(0, asks);
        Assert.True(box.CanAskOlder);
        box.More();
        await Settled(box);
        Assert.Equal(151, box.Mail.Messages.Count);
        Assert.Equal("From last year", Subjects(box)[^1]);
        // Asked once more, there is no more.
        box.More();
        await Settled(box);
        Assert.False(box.CanAskOlder);
    });

    [Fact]
    public Task Search_looks_only_in_this_mailbox() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        Serve(app);
        app.Store.SaveMailSummaries([In(1, "New plans"), In(2, "Invoice"), Mail(3, "x@other.example", "sam@bosveld.example", "Other plans")]);
        using var box = new MailboxViewModel(app.Services, MailScope.Client("k"));
        await Settled(box);
        box.Search = "plans";
        for (var tries = 0; tries < 200 && box.Mail.Messages.Count != 1; tries++)
            await Task.Delay(10);
        Assert.Equal(["New plans"], Subjects(box));
        box.Search = "nothing like it";
        for (var tries = 0; tries < 200 && !box.IsEmpty; tries++)
            await Task.Delay(10);
        Assert.Equal("Nothing matches that search.", box.EmptyText);
    });

    [Fact]
    public Task With_no_room_beside_the_list_a_mail_takes_its_place_until_back() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        Serve(app);
        app.Store.SaveMailSummaries([In(1, "New plans"), In(2, "Invoice")]);
        using var box = new MailboxViewModel(app.Services, MailScope.Client("k"));
        await Settled(box);
        box.Mail.Selection.Select(0);
        await Task.Delay(50);
        Assert.Null(box.Mail.Reader); // picked, such as for a right-click or a drag, isn't opened
        box.OpenInPlace(box.Mail.Messages[0]);
        Assert.NotNull(box.Mail.Reader);
        Assert.True(box is { ShowList: false, ShowOpen: true, ShowBack: true });
        box.BackCommand.Execute(null);
        Assert.True(box is { ShowList: true, ShowOpen: false, ShowBack: false });
        box.Beside = true;
        box.Mail.Selection.Select(1);
        for (var tries = 0; tries < 100 && box.Mail.Reader is null; tries++)
            await Task.Delay(10);
        Assert.Equal("Invoice", box.Mail.Reader?.Summary.Subject);
        Assert.True(box is { ShowList: true, ShowOpen: true, ShowBack: false });
    });

    [Fact]
    public Task Mail_dropped_on_a_projects_mailbox_is_filed_there_and_its_menu_takes_it_out_again() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        Serve(app);
        await using var imap = new FakeImapServer("INBOX", "INBOX.Sent", "INBOX.Archive");
        var services = new AppServices(app.Store) { Secrets = new MemorySecretStore(), TokenStore = new MemoryTokenStore() };
        var account = app.Store.ListMailAccounts().Single() with { ImapHost = "127.0.0.1", ImapPort = imap.Port };
        app.Store.SaveMailAccount(account);
        services.Secrets.Write(MailService.SecretName(account), "karoo");
        services.MailBeyond.Asking = app.Services.MailBeyond.Asking;
        var site = services.Projects.Add(new Project { Id = ProjectRules.NewId(), Name = "New website", ClientId = "k" }).Saved!;
        app.Store.SaveMailSummaries([In(imap.Add("INBOX", "1@x"), "Logo files"), In(imap.Add("INBOX", "2@x"), "Invoice")]);
        using var box = new MailboxViewModel(services, MailScope.Project(site.Id));
        await Settled(box);
        Assert.True(box is { IsEmpty: true, TakesDrops: true });
        Assert.StartsWith("No mail filed under this project yet.", box.EmptyText, StringComparison.Ordinal);

        await box.File([app.Store.ListMailSummaries("sam", "INBOX").Single(m => m.Subject == "Logo files")]);
        await Settled(box);
        Assert.Equal(["Logo files"], Subjects(box));
        await box.TakeOutItem([box.Mail.Messages[0].Summary])!.Run!();
        await Settled(box);
        Assert.Empty(Subjects(box));
    });

    [Fact]
    public Task The_client_page_has_the_mailbox_only_while_its_mail_section_is_open() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        Serve(app);
        app.Store.SaveMailSummaries([In(1, "New plans")]);
        var clients = new ClientsViewModel(app.Services);
        clients.OpenClient(app.Services.Clients.Get("k")!);
        var karoo = clients.Detail!;
        Assert.False(karoo.Sections.IsOpen("mail"));
        Assert.Null(karoo.Mailbox);
        karoo.Sections.Toggle("mail");
        await Settled(karoo.Mailbox!);
        Assert.Equal(["New plans"], Subjects(karoo.Mailbox!));
        clients.Detail = null;
        Assert.Null(karoo.Mailbox);
    });

    [Fact]
    public Task The_client_page_has_a_timeline_of_mail_money_meetings_and_notes() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        Serve(app);
        onServer.Add(In(900, "From last month", "Karoo"));
        app.Store.SaveMailSummaries([In(1, "New plans"), In(2, "Thrown away", "Trash")]);
        app.Add(Webignite.Core.Documents.DocumentKind.Invoice, "Karoo Studio", "New website", 5000);
        app.Store.SaveEvent(new Webignite.Core.Calendar.CalendarEvent { Id = "e", Title = "Kick-off", Date = DateOnly.FromDateTime(DateTime.Today).AddDays(3), Customer = "Karoo Studio" });
        app.Store.SaveEvent(new Webignite.Core.Calendar.CalendarEvent { Id = "x", Title = "Not theirs", Date = DateOnly.FromDateTime(DateTime.Today) });
        app.Services.Clients.Change("k", c => c with { Log = [new ClientNote { Id = "n", Date = DateOnly.FromDateTime(DateTime.Today).AddDays(-3), Text = "Agreed on March" }] });
        var clients = new ClientsViewModel(app.Services);
        clients.OpenClient(app.Services.Clients.Get("k")!);
        var karoo = clients.Detail!;
        Assert.False(karoo.Sections.IsOpen("timeline"));
        karoo.Sections.Toggle("timeline");
        var line = karoo.Timeline!;
        string[] Titles() => [.. line.Rows.OfType<ClientMomentRow>().Select(r => r.Title)];
        await line.Asked;
        await line.Loaded;
        Assert.Equal(5, Titles().Length);
        Assert.Equal(["Kick-off", "From last month"], [Titles()[0], Titles()[^1]]);
        Assert.Equal("Coming up", Assert.IsType<ClientMomentHeading>(line.Rows[0]).Text);
        Assert.False(line.HasMore);

        line.Kinds.Single(k => k.Label == "Mail").PickCommand.Execute(null);
        await line.Loaded;
        Assert.Equal(["New plans", "From last month"], Titles());
        line.Kinds.Single(k => k.Label == "Quotes").PickCommand.Execute(null);
        await line.Loaded;
        Assert.Equal("No quotes yet.", line.EmptyText);

        // A note added shows at once; leaving the client lets the timeline go.
        line.Kinds.Single(k => k.Label == "Notes").PickCommand.Execute(null);
        karoo.NewLogText = "Sent the logo";
        karoo.AddLogEntryCommand.Execute(null);
        await line.Loaded;
        Assert.Equal(["Sent the logo", "Agreed on March"], Titles());
        clients.Detail = null;
        Assert.Null(karoo.Timeline);
    });
}
