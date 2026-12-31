using Webignite.Core.Mail;
using Webignite.Data;
using Webignite.Desktop.ViewModels;
using Webignite.Mail;
using Webignite.Tests;
using Webignite.Xero.Auth;

namespace Webignite.Desktop.Tests;

/// <summary>The third pass over Mail in docs/bug-review.md, on the page, against a stand-in mail server on this PC.</summary>
public sealed class MailThirdPassPageTests
{
    private static (AppServices Services, MailAccount Account) Open(TestApp app, FakeImapServer imap)
    {
        var services = new AppServices(app.Store) { Secrets = new MemorySecretStore(), TokenStore = new MemoryTokenStore() };
        var account = new MailAccount { Id = "a", DisplayName = "Eddie", Address = "eddie@webignite.co.za", ImapHost = "127.0.0.1", ImapPort = imap.Port, SmtpHost = "127.0.0.1", SmtpPort = 1 };
        services.Store.SaveMailAccount(account);
        services.Secrets.Write(MailService.SecretName(account), "karoo");
        foreach (var path in imap.FolderPaths())
            Folder(app, path);
        return (services, account);
    }

    private static void Folder(TestApp app, string path) => app.Store.SaveMailFolder(new MailFolder
    {
        AccountId = "a", Path = path, Name = path[(path.LastIndexOf('.') + 1)..], Separator = ".", Role = path == "INBOX" ? FolderRole.Inbox : FolderRole.Other,
    });

    private static MailSummary Received(TestApp app, FakeImapServer imap, string id, string folder = "INBOX", string subject = "Site")
    {
        var mail = new MailSummary
        {
            AccountId = "a", Folder = folder, Uid = imap.Add(folder, id), From = new MailPerson("Thandi", "thandi@karoo.co.za"), Subject = subject, MessageId = id, Date = DateTimeOffset.Now,
        };
        app.Store.SaveMailSummaries([mail]);
        return mail;
    }

    private static FolderNodeViewModel Node(MailViewModel page, string path) => page.Mailboxes.SelectMany(m => m.Folders).First(f => f.Kind == FolderKind.Folder && f.Path == path);

    private static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 100 && !done(); i++)
            await Task.Delay(20);
    }

    [Fact] // M79
    public Task The_open_folder_stays_open_when_it_or_the_one_around_it_is_renamed() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        await using var imap = new FakeImapServer("INBOX", "INBOX.clients", "INBOX.clients.Karoo");
        var (services, _) = Open(app, imap);
        using var page = new MailViewModel(services);
        page.Reload();
        page.Open(Node(page, "INBOX.clients.Karoo"));
        page.EditorsPart.StartRenameFolder(Node(page, "INBOX.clients"));
        page.EditorsPart.FolderEditor!.Name = "Clients";
        await page.EditorsPart.SaveFolder(page.EditorsPart.FolderEditor);
        Assert.Null(page.EditorsPart.FolderEditor);
        Assert.Equal("INBOX.Clients.Karoo", page.CurrentFolder?.Path);
        await services.Mail.DisposeAsync();
    });

    [Fact] // M81
    public Task The_rules_page_offers_the_folders_there_are_now() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        await using var imap = new FakeImapServer("INBOX", "INBOX.Karoo");
        var (services, _) = Open(app, imap);
        using var page = new MailViewModel(services);
        page.Reload();
        var rules = new MailRulesViewModel(page);
        rules.Load();
        Assert.DoesNotContain(rules.FolderChoices, f => f.Value == "INBOX.Banking");
        Folder(app, "INBOX.Banking");
        rules.Load();
        Assert.Contains(rules.FolderChoices, f => f.Value == "INBOX.Banking");
        await services.Mail.DisposeAsync();
    });

    [Fact] // M84
    public Task Undoing_a_move_into_a_money_folder_takes_back_the_lesson() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var money = "INBOX." + MoneyMail.DefaultKinds[0].Folder;
        await using var imap = new FakeImapServer("INBOX", money);
        var (services, _) = Open(app, imap);
        var mail = Received(app, imap, "m1@x", subject: "Your account");
        using var page = new MailViewModel(services);
        page.Reload();
        await page.MoveTo(Node(page, money), [mail]);
        Assert.Single(services.Settings.MoneySort.Lessons);
        Assert.True(services.UndoLast());
        Assert.Empty(services.Settings.MoneySort.Lessons);
        await Until(() => imap.MessageIds("INBOX").Count == 1);
        Assert.Equal(["m1@x"], imap.MessageIds("INBOX"));
        await services.Mail.DisposeAsync();
    });

    [Fact]
    public Task A_snooze_is_undone() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        await using var imap = new FakeImapServer("INBOX", "INBOX.Snoozed");
        var (services, _) = Open(app, imap);
        var mail = Received(app, imap, "m1@x");
        using var page = new MailViewModel(services);
        page.Reload();
        Assert.True(await page.SnoozePart.SnoozeUntil(DateTimeOffset.Now.AddDays(2), [mail]));
        Assert.Equal(["m1@x"], imap.MessageIds("INBOX.Snoozed"));
        Assert.True(services.UndoLast());
        Assert.Empty(services.Settings.Snooze.Snoozed);
        await Until(() => imap.MessageIds("INBOX").Count == 1);
        Assert.Equal(["m1@x"], imap.MessageIds("INBOX"));
        await services.Mail.DisposeAsync();
    });

    [Fact] // M77
    public Task Another_file_of_the_same_name_is_a_change() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        await using var imap = new FakeImapServer("INBOX");
        var (services, _) = Open(app, imap);
        using var page = new MailViewModel(services);
        page.Reload();
        var folder = Directory.CreateTempSubdirectory("webignite-attach").FullName;
        try
        {
            var paths = Enumerable.Range(1, 2).Select(n => Path.Combine(Directory.CreateDirectory(Path.Combine(folder, $"folder {n}")).FullName, "quote.pdf")).ToList();
            paths.ForEach(p => File.WriteAllText(p, p));
            page.Compose(new OutgoingMail { AccountId = "a", Subject = "Quote", Body = "Here it is.", Attachments = [new OutgoingAttachment("quote.pdf", new FileInfo(paths[0]).Length, paths[0])] });
            var mail = page.Composer!;
            Assert.False(mail.HasChanges);
            mail.Remove(mail.Attachments[0]);
            mail.AddFiles([paths[1]]);
            Assert.True(mail.HasChanges);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
        await services.Mail.DisposeAsync();
    });

    [Fact] // M88
    public Task A_folder_of_your_own_that_starts_with_inbox_isnt_drawn_too_far_left() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        await using var imap = new FakeImapServer("INBOX", "INBOX.Karoo", "Inbox old.Karoo");
        var (services, _) = Open(app, imap);
        using var page = new MailViewModel(services);
        page.Reload();
        Assert.Equal((0, 1), (Node(page, "INBOX.Karoo").Depth, Node(page, "Inbox old.Karoo").Depth));
        await services.Mail.DisposeAsync();
    });
}
