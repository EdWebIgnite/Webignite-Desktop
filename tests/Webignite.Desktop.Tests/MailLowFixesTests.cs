using Webignite.Core.Mail;
using Webignite.Data;
using Webignite.Desktop.ViewModels;
using Webignite.Mail;
using Webignite.Tests;
using Webignite.Xero.Auth;

namespace Webignite.Desktop.Tests;

/// <summary>The Low findings for Mail in the bug review, on the page and in the mail check, against stand-in mail servers on this PC.</summary>
public sealed class MailLowFixesTests
{
    // The app with one mailbox on the stand-in servers.
    private static (AppServices Services, MailAccount Account) Open(TestApp app, FakeImapServer imap, FakeSmtpServer? smtp = null, List<string>? notes = null)
    {
        var services = new AppServices(app.Store)
        {
            Secrets = new MemorySecretStore(), TokenStore = new MemoryTokenStore(), ShowNote = (title, text, _) => notes?.Add(title + ": " + text),
        };
        var account = new MailAccount
        {
            Id = "a", DisplayName = "Eddie", Address = "eddie@webignite.co.za", ImapHost = "127.0.0.1", ImapPort = imap.Port, SmtpHost = "127.0.0.1", SmtpPort = smtp?.Port ?? 1,
        };
        app.Store.SaveMailAccount(account);
        services.Secrets.Write(MailService.SecretName(account), "karoo");
        Folder(app, "INBOX", FolderRole.Inbox);
        Folder(app, "INBOX.Sent", FolderRole.Sent);
        Folder(app, "INBOX.Drafts", FolderRole.Drafts);
        return (services, account);
    }

    private static void Folder(TestApp app, string path, FolderRole role = FolderRole.Other) =>
        app.Store.SaveMailFolder(new MailFolder { AccountId = "a", Path = path, Name = path[(path.LastIndexOf('.') + 1)..], Role = role });

    private static MailSummary Received(FakeImapServer imap, string id, string folder = "INBOX") => new()
    {
        AccountId = "a", Folder = folder, Uid = imap.Add(folder, id), From = new MailPerson("Thandi", "thandi@karoo.co.za"), Subject = "Site", MessageId = id, Date = DateTimeOffset.Now,
    };

    private static OutgoingMail Quote => new()
    {
        AccountId = "a", To = [new MailPerson(null, "thandi@karoo.co.za")], Subject = "Quote", Body = "Here it is.",
    };

    [Fact] // M9
    public Task A_mail_that_may_have_gone_can_be_noted_as_sent_without_sending_it_again() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        await using var imap = new FakeImapServer("INBOX", "INBOX.Sent", "INBOX.Drafts");
        await using var smtp = new FakeSmtpServer { DropsAfterMail = true };
        var (services, _) = Open(app, imap, smtp);
        using var page = new MailViewModel(services);
        var marked = 0;
        page.Compose(Quote, afterSent: _ =>
        {
            marked++;
            return Task.CompletedTask;
        });
        var composer = page.Composer!;
        await composer.Deliver(Quote);

        Assert.Same(composer, page.Composer);
        Assert.True(composer.MayHaveGone);
        Assert.DoesNotContain("Not sent", composer.Message);
        Assert.Equal(0, marked);

        await composer.ItWentCommand.ExecuteAsync(null);
        Assert.Null(page.Composer);
        Assert.Equal(1, marked);
        Assert.Single(smtp.Sent);
        Assert.Equal("INBOX.Sent", Assert.Single(imap.Added).Folder);
        await services.Mail.DisposeAsync();
    });

    [Fact] // M10
    public Task A_mail_on_its_way_when_the_app_stopped_is_in_Drafts_the_next_time() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        await using var imap = new FakeImapServer("INBOX", "INBOX.Sent", "INBOX.Drafts");
        var (first, account) = Open(app, imap);
        first.OnTheirWay.Keep(account, Quote, null);
        await first.OnTheirWay.Keeping;
        await first.OnTheirWay.PutInDraftsAsync([account]); // still waiting: left alone
        Assert.Empty(imap.Added);

        var notes = new List<string>();
        var (next, _) = Open(app, imap, notes: notes);
        await next.OnTheirWay.PutInDraftsAsync([account]);
        var (folder, mail) = Assert.Single(imap.Added);
        Assert.Equal("INBOX.Drafts", folder);
        Assert.Contains("Here it is.", mail);
        Assert.Contains("Look in Sent", Assert.Single(notes));
        await next.OnTheirWay.PutInDraftsAsync([account]); // once only
        Assert.Single(imap.Added);

        // One that went, or came back to the editor, leaves nothing behind.
        var id = next.OnTheirWay.Keep(account, Quote, null);
        await next.OnTheirWay.Keeping;
        next.OnTheirWay.Ended(id);
        Assert.Empty(app.Store.GetSetting<List<MailOnItsWay>>(MailOnItsWay.SettingName)!);
        await first.Mail.DisposeAsync();
        await next.Mail.DisposeAsync();
    });

    [Fact] // M23
    public Task Running_the_rules_says_what_it_would_do_and_can_be_undone() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        await using var imap = new FakeImapServer("INBOX", "INBOX.Banking");
        var (services, account) = Open(app, imap);
        Folder(app, "INBOX.Banking");
        app.Store.SaveMailSummaries([Received(imap, "m1@x"), Received(imap, "m2@x")]);
        var rule = new MailRule { Id = "r", AccountId = "a", Match = RuleMatch.Sender, Text = "thandi@karoo.co.za", MoveTo = "INBOX.Banking", MarkRead = true };
        services.Settings.MailRules = new MailRuleSettings { Rules = [rule] };
        using var page = new MailViewModel(services);

        var planned = page.RulesPart.PlanRules();
        Assert.Equal("2 mails would change: 2 go to Banking and 2 are marked read.", page.RulesPart.Preview(planned));
        Assert.Equal(["m1@x", "m2@x"], imap.MessageIds("INBOX"));

        var done = await services.MailCheck.CarryAsync(planned, Assert.Fail);
        Assert.Equal(["m1@x", "m2@x"], imap.MessageIds("INBOX.Banking"));
        await services.MailCheck.PutBackAsync(done, Assert.Fail);
        Assert.Equal(["m1@x", "m2@x"], imap.MessageIds("INBOX"));
        Assert.All(app.Store.ListMailSummaries("a", "INBOX"), m => Assert.False(m.Seen));
        Assert.Equal(["m1@x", "m2@x"], services.Settings.MailRules.RanOn.Order()); // not taken for new mail at the next check
        await services.Mail.DisposeAsync();
    });

    [Fact] // M24
    public Task A_folder_a_rule_moves_mail_into_isnt_removed() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        await using var imap = new FakeImapServer("INBOX", "INBOX.Banking");
        var (services, account) = Open(app, imap);
        Folder(app, "INBOX.Banking");
        services.Settings.MailRules = new MailRuleSettings { Rules = [new MailRule { Id = "r", AccountId = "a", Match = RuleMatch.Sender, Text = "x", MoveTo = "INBOX.Banking" }] };
        using var page = new MailViewModel(services);
        var node = new FolderNodeViewModel(app.Store.ListMailFolders("a").Single(f => f.Name == "Banking"), account, page);
        page.EditorsPart.StartRemoveFolder(node);
        var editor = page.EditorsPart.FolderEditor!;
        await page.EditorsPart.SaveFolder(editor);
        Assert.Contains("1 mail rule moves mail into Banking", editor.Problem);
        Assert.Contains("INBOX.Banking", imap.FolderPaths());
        await services.Mail.DisposeAsync();
    });

    [Fact] // M5, M6, M21
    public Task The_mail_check_brings_snoozed_mail_to_the_inbox_when_its_folder_is_gone() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        await using var imap = new FakeImapServer("INBOX", "INBOX.Snoozed");
        var notes = new List<string>();
        var (services, _) = Open(app, imap, notes: notes);
        imap.Add("INBOX.Snoozed", "s1@x");
        Folder(app, "INBOX.Snoozed");
        app.Store.SaveMailSummaries([Received(imap, "s2@x", "INBOX.Snoozed")]);
        services.Settings.Snooze = new SnoozeSettings
        {
            Snoozed = [new SnoozedMail { AccountId = "a", MessageId = "s2@x", BackTo = "INBOX.Gone", Until = DateTimeOffset.Now.AddMinutes(-1) }],
        };
        await services.MailCheck.RunAsync();
        Assert.Contains("s2@x", imap.MessageIds("INBOX"));
        Assert.Contains(notes, n => n.StartsWith("Snoozed mail is back in the inbox", StringComparison.Ordinal));
        Assert.Empty(services.Settings.Snooze.Snoozed);
        await services.Mail.DisposeAsync();
    });

    [Fact] // M5
    public Task The_Snoozed_folder_is_listed_only_with_another_PCs_mail_in_it() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        await using var imap = new FakeImapServer("INBOX", "INBOX.Snoozed");
        var (services, account) = Open(app, imap);
        Folder(app, "INBOX.Snoozed");
        using var page = new MailViewModel(services);
        bool Listed(bool others) => new MailboxNodeViewModel(account, app.Store.ListMailFolders("a"), page, others).Folders.Any(f => f.Path == "INBOX.Snoozed");
        Assert.False(Listed(false));
        Assert.True(Listed(true));
    });
}
