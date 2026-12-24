using Webignite.Core.Clients;
using Webignite.Core.Mail;
using Webignite.Desktop.ViewModels;
using Webignite.Mail;

namespace Webignite.Desktop.Tests;

/// <summary>Mail only the servers have: shown on a client's and a person's page, and known to the nudges and keep in touch.</summary>
public sealed class MailBeyondTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Now;
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.Today);

    private static MailSummary Mail(uint uid, string from, string to, DateTimeOffset date, string subject, string folder = "INBOX", string? answers = null, string? preview = null) => new()
    {
        AccountId = "sam", Folder = folder, Uid = uid, MessageId = $"m{uid}@x", From = new MailPerson(null, from), To = [new MailPerson(null, to)], Date = date, Subject = subject, InReplyTo = answers, Preview = preview ?? "",
    };

    private readonly List<IReadOnlyList<MailAsk>> asked = [];

    /// <summary>A mailbox whose server answers each question with the mail that fits it.</summary>
    private void Serve(TestApp app, params MailSummary[] onServer)
    {
        app.Store.SaveMailAccount(new MailAccount { Id = "sam", DisplayName = "Sam", Address = "sam@bosveld.example", ImapHost = "mail.invalid", SmtpHost = "smtp.invalid" });
        foreach (var (path, role) in new[] { ("INBOX", FolderRole.Inbox), ("Sent", FolderRole.Sent), ("Karoo", FolderRole.Other) })
            app.Store.SaveMailFolder(new MailFolder { AccountId = "sam", Path = path, Name = path, Role = role });
        app.Services.MailBeyond.Asking = (_, asks, _, _) =>
        {
            asked.Add(asks);
            return Task.FromResult<IReadOnlyList<IReadOnlyList<MailSummary>>>([.. asks.Select(a =>
                (IReadOnlyList<MailSummary>)[.. onServer.Where(m => a.Who.Any(w => m.From!.Address.Contains(w, StringComparison.Ordinal) || (!a.FromOnly && m.To[0].Address.Contains(w, StringComparison.Ordinal))))])]);
        };
    }

    private static ClientDetailViewModel OpenKaroo(TestApp app, ClientsViewModel clients)
    {
        app.Services.Clients.SaveDetails(new Client { Id = "k", Name = "Karoo Studio", Email = "accounts@karoo.example" });
        clients.OpenClient(app.Services.Clients.Get("k")!);
        return clients.Detail!;
    }

    [Fact]
    public Task A_clients_page_shows_mail_here_then_what_the_server_has_and_asks_once_an_hour() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        Serve(app, Mail(8, "thandi@karoo.example", "sam@bosveld.example", Now.AddDays(-200), "Old plans", "Karoo"), Mail(9, "x@karoo.example.org", "sam@bosveld.example", Now, "Someone else"));
        app.Store.SaveMailSummaries([Mail(1, "thandi@karoo.example", "sam@bosveld.example", Now.AddDays(-1), "New plans")]);
        var clients = new ClientsViewModel(app.Services);
        var karoo = OpenKaroo(app, clients);
        await karoo.MailLoaded;
        Assert.Equal(["New plans", "Old plans"], karoo.Mail.Select(m => m.Subject));
        Assert.False(karoo.AskingForMail);

        clients.OpenClient(app.Services.Clients.Get("k")!);
        await clients.Detail!.MailLoaded;
        Assert.Equal(2, clients.Detail.Mail.Count);
        Assert.Single(asked);
    });

    [Fact]
    public Task A_client_with_no_mail_says_so_only_once_the_server_was_asked() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        Serve(app);
        var answer = new TaskCompletionSource<IReadOnlyList<IReadOnlyList<MailSummary>>>();
        app.Services.MailBeyond.Asking = (_, _, _, _) => answer.Task;
        var karoo = OpenKaroo(app, new ClientsViewModel(app.Services));
        for (var tries = 0; tries < 200 && !karoo.AskingForMail; tries++)
            await Task.Delay(10);
        Assert.Equal("Asking the mail server…", karoo.MailEmptyText);
        answer.SetResult([[]]);
        await karoo.MailLoaded;
        Assert.Equal("No mail with them yet.", karoo.MailEmptyText);
    });

    [Fact]
    public Task With_the_server_out_of_reach_what_is_here_stands_and_leaving_the_page_stops_the_asking() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        Serve(app);
        app.Services.MailBeyond.Asking = (_, _, _, _) => throw new MailException("No internet");
        var clients = new ClientsViewModel(app.Services);
        var karoo = OpenKaroo(app, clients);
        await karoo.MailLoaded;
        Assert.Equal("No mail with them on this PC yet.", karoo.MailEmptyText);

        app.Services.MailBeyond.Asking = async (_, _, _, cancel) =>
        {
            await Task.Delay(Timeout.Infinite, cancel);
            return [];
        };
        clients.OpenClient(app.Services.Clients.Get("k")!);
        var left = clients.Detail!;
        for (var tries = 0; tries < 200 && !left.AskingForMail; tries++)
            await Task.Delay(10);
        clients.Detail = null;
        await left.MailLoaded.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
    });

    private static Person Thandi(TestApp app)
    {
        var person = new Person { Id = "t", Name = "Thandi Naidoo", KeepInTouchMonths = 3, Emails = [new ContactWay("Work", "thandi@karoo.example")] };
        Assert.Empty(app.Services.Contacts.Save(person).Problems);
        return app.Services.Contacts.Get("t")!;
    }

    [Fact]
    public Task Someone_mailed_in_a_folder_not_read_here_is_not_due_and_is_asked_about_once_a_day() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        Serve(app, Mail(8, "sam@bosveld.example", "thandi@karoo.example", Now.AddDays(-20), "Hello", "Karoo"));
        Thandi(app);
        var changed = 0;
        app.Services.MailBeyond.Changed += () => changed++;
        Assert.Single(KeepInTouch.Find(app.Services, Today));
        await app.Services.MailBeyond.LookAsync(Now);
        Assert.Empty(KeepInTouch.Find(app.Services, Today));
        Assert.Equal(1, changed);

        // Due again once that is three months ago; until then there is nobody to ask about.
        await app.Services.MailBeyond.LookAsync(Now);
        Assert.Single(asked);
        Assert.Single(KeepInTouch.Find(app.Services, Today.AddMonths(4)));
    });

    [Fact]
    public Task A_persons_page_shows_the_servers_mail_and_when_that_was() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        Serve(app, Mail(8, "thandi@karoo.example", "sam@bosveld.example", Now.AddDays(-21), "Old plans", "Karoo"));
        Thandi(app);
        var contacts = new ContactsViewModel(app.Services);
        contacts.OpenPerson("t");
        await contacts.LastInTouchLoaded;
        await contacts.TheirMailLoaded;
        Assert.Equal("Old plans", Assert.Single(contacts.TheirMail).Subject);
        Assert.Equal("Last in touch 3 weeks ago", contacts.LastInTouchText);
        Assert.Empty(KeepInTouch.Find(app.Services, Today));
    });

    [Fact]
    public Task Mail_answered_where_this_pc_does_not_look_is_not_nudged_about() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var sent = Mail(1, "sam@bosveld.example", "thandi@karoo.example", Now.AddDays(-6), "Snagging dates", "Sent", preview: "Could you confirm the dates?");
        var other = Mail(2, "sam@bosveld.example", "pieter@veld.example", Now.AddDays(-6), "Fence", "Sent", preview: "Could you send the price?");
        Serve(app, Mail(8, "thandi@karoo.example", "sam@bosveld.example", Now.AddDays(-4), "Re: Snagging dates", "Karoo", sent.MessageId));
        app.Store.SaveMailSummaries([sent, other]);
        Assert.Equal(2, MailWaiting.Find(app.Services, Now).Count);

        await app.Services.MailBeyond.LookAsync(Now);
        Assert.Equal("Fence", Assert.Single(MailWaiting.Find(app.Services, Now)).Mail.Subject);
        // The one still waiting is asked about again only hours later.
        await app.Services.MailBeyond.LookAsync(Now.AddMinutes(30));
        Assert.Single(asked);
        await app.Services.MailBeyond.LookAsync(Now + MailBeyond.Every);
        Assert.Equal(2, asked.Count);
    });
}
