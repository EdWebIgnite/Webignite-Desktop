using System.Security.Cryptography;
using System.Text;
using Webignite.Core;
using Webignite.Core.Clients;
using Webignite.Core.Mail;
using Webignite.Data;
using Webignite.Mail;
using Webignite.Services;

namespace Webignite.Tests;

/// <summary>The rules behind the Low findings for Mail in the bug review (docs/bug-review.md); each test names its finding.</summary>
public sealed class MailLowFixesTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 11, 20, 10, 0, 0, TimeSpan.Zero);
    private readonly string folder = Directory.CreateTempSubdirectory("webignite-mail-low").FullName;
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(folder, recursive: true);
    }

    private LocalStore Store() => new(Path.Combine(folder, "test.db"), new Vault(RandomNumberGenerator.GetBytes(32)));

    private static MailSummary Mail(uint uid, string from = "thandi@karoo.co.za", string box = "INBOX", string subject = "Site", string? id = null, string? answers = null, int daysAgo = 0) => new()
    {
        AccountId = "a", Folder = box, Uid = uid, From = new MailPerson(null, from), To = [new MailPerson(null, "eddie@webignite.co.za")],
        Subject = subject, MessageId = id ?? $"m{uid}@x", InReplyTo = answers, Date = Now.AddDays(-daysAgo),
    };

    private static MailFolder Folder(string path, FolderRole role = FolderRole.Other) => new() { AccountId = "a", Path = path, Name = path, Role = role };

    private static MailRule Rule(string text, RuleMatch match = RuleMatch.Sender) => new() { Id = "r", AccountId = "a", Match = match, Text = text, MoveTo = "Banking", Category = "Accounts", MarkRead = true };

    [Theory] // M8
    [InlineData("ann@x.co.za", "ann@x.co.za", true)]
    [InlineData("ann@x.co.za", "joann@x.co.za", false)]
    [InlineData("accounts@", "accounts@fnb.co.za", true)]
    [InlineData("karoo", "info@karoocoffee.co.za", true)]
    [InlineData("@x.co.za", "joann@x.co.za", true)]
    public void A_whole_address_in_a_rule_is_that_person_only(string typed, string from, bool matches)
    {
        Assert.Equal(matches, MailRules.Matches(Rule(typed), Mail(1, from)));
        Assert.Equal(matches, MailRules.Matches(Rule(typed, RuleMatch.To), Mail(1) with { To = [new MailPerson(null, from)] }));
    }

    [Fact] // M7
    public void Mail_moved_back_into_the_inbox_much_later_isnt_new()
    {
        MailSummary[] inbox = [Mail(11, daysAgo: 60), Mail(12, daysAgo: 1), Mail(13)];
        var (fresh, mark) = MailRules.Arrived(inbox, 10, Now.AddHours(-1));
        Assert.Equal([12u, 13u], fresh.Select(m => m.Uid));
        Assert.Equal(13u, mark);
        // Away for three months: everything since then is new.
        Assert.Equal(3, MailRules.Arrived(inbox, 10, Now.AddDays(-90)).Fresh.Count);
        Assert.Equal(3, MailRules.Arrived(inbox, 10).Fresh.Count);
    }

    [Fact] // M24
    public void A_rule_into_a_folder_that_is_gone_leaves_the_mail_and_still_marks_it()
    {
        var outcomes = MailRules.Apply([Rule("thandi@karoo.co.za")], [Mail(1), Mail(2)]);
        var (can, missing) = MailRules.WithoutMissing(outcomes, ["INBOX"]);
        Assert.Equal(["Banking"], missing);
        Assert.All(can, o => Assert.Equal((null, true), (o.MoveTo, o.MarkRead)));
        Assert.Empty(MailRules.WithoutMissing(outcomes, ["INBOX", "Banking"]).Missing);
    }

    [Fact] // M23
    public void What_the_rules_would_do_is_said_first()
    {
        var outcomes = MailRules.Apply([Rule("thandi@karoo.co.za"), Rule("sipho@") with { MoveTo = null, MarkRead = false, MarkImportant = true, Category = null }],
            [Mail(1), Mail(2), Mail(3, "sipho@x.co.za"), Mail(4, "else@x.co.za")]);
        Assert.Equal("3 mails would change: 2 go to Banking, 2 get accounts, 1 is marked Important and 2 are marked read.",
            MailRules.Preview(outcomes, (_, path) => path, keyword => keyword.ToLowerInvariant()));
    }

    [Fact] // M24
    public void Snoozed_mail_and_the_money_folders_follow_a_renamed_folder()
    {
        SnoozedMail Snoozed(string from) => new() { AccountId = "a", MessageId = "m", BackTo = from, Until = Now };
        Assert.Equal(["INBOX.Bank", "INBOX.Bank.Old", "INBOX.Banking2"],
            Snooze.FolderRenamed([Snoozed("INBOX.Banking"), Snoozed("INBOX.Banking.Old"), Snoozed("INBOX.Banking2")], "a", "INBOX.Banking", "INBOX.Bank").Select(s => s.BackTo));

        var money = MoneyMail.FolderRenamed(new MoneySortSettings(), "supplier invoices", "Bills");
        Assert.Equal("Bills", money.For(MoneyKind.Invoice).Folder);
        Assert.Equal("Statements", money.For(MoneyKind.Statement).Folder);
        Assert.Same(money, MoneyMail.FolderRenamed(money, "Other", "Else"));
    }

    [Fact] // M6
    public void Snoozed_mail_whose_folder_is_gone_comes_back_to_the_inbox()
    {
        var snoozed = new SnoozedMail { AccountId = "a", MessageId = "m", BackTo = "Banking", Until = Now };
        Assert.Equal("Banking", Snooze.GoesTo(snoozed, [Folder("INBOX", FolderRole.Inbox), Folder("Banking")])!.Path);
        Assert.Equal("INBOX", Snooze.GoesTo(snoozed, [Folder("Other"), Folder("INBOX", FolderRole.Inbox)])!.Path);
    }

    [Fact] // M5
    public void The_snoozed_folder_shows_when_another_PC_put_mail_in_it()
    {
        var here = new SnoozedMail { AccountId = "a", MessageId = "m1@x", BackTo = "INBOX", Until = Now };
        Assert.False(Snooze.HoldsOthers([Mail(1)], [here]));
        Assert.True(Snooze.HoldsOthers([Mail(1), Mail(2)], [here]));
        Assert.False(Snooze.HoldsOthers([], []));
    }

    [Fact] // M21
    public void An_answer_that_was_deleted_still_counts()
    {
        var asked = Mail(1, "eddie@webignite.co.za", "Sent", "Can you send the logo?", "asked@x", daysAgo: 5) with { To = [new MailPerson("Thandi", "thandi@karoo.co.za")] };
        int Waiting(WaitingSettings w) => Unanswered.Find([asked], [], ["eddie@webignite.co.za"], w, Now).Count;
        Assert.Equal(1, Waiting(new WaitingSettings()));
        Assert.Equal(0, Waiting(Unanswered.Answered(new WaitingSettings(), [Mail(2, subject: "Re: Can you", answers: "asked@x")])));
        // An out of office isn't an answer, nor is one from somebody else.
        Assert.Equal(1, Waiting(Unanswered.Answered(new WaitingSettings(), [Mail(2, subject: "Automatic reply: away", answers: "asked@x")])));
        Assert.Equal(1, Waiting(Unanswered.Answered(new WaitingSettings(), [Mail(2, "sipho@x.co.za", answers: "asked@x")])));
        var none = new WaitingSettings();
        Assert.Same(none, Unanswered.Answered(none, [Mail(3)]));
    }

    [Fact] // M22
    public void An_address_changed_or_taken_off_in_contacts_goes_from_the_client_too()
    {
        using var store = Store();
        var contacts = new ContactService(store);
        store.SaveClient(new Client { Id = "c1", Name = "Karoo Coffee", Email = "old@karoo.co.za; info@karoo.co.za" });
        contacts.Save(new Person { Id = "p1", Name = "Thandi", ClientId = "c1", Emails = [new("Accounts", "old@karoo.co.za")] });
        contacts.MakeBilling("c1", "p1");

        contacts.Change("p1", p => p with { Emails = [new("Accounts", "new@karoo.co.za")] });
        Assert.Equal("new@karoo.co.za; info@karoo.co.za", store.GetClient("c1")!.Email);

        // Someone else there still has the address: it stays.
        contacts.Save(new Person { Id = "p2", Name = "Sipho", ClientId = "c1", Emails = [new("Work", "info@karoo.co.za")] });
        contacts.Change("p1", p => p with { Emails = [new("Accounts", "info@karoo.co.za")] });
        contacts.Change("p1", p => p with { Emails = [] });
        Assert.Equal("info@karoo.co.za", store.GetClient("c1")!.Email);
        contacts.Change("p2", p => p with { Emails = [] });
        Assert.Null(store.GetClient("c1")!.Email);
    }

    [Fact] // M26
    public void A_brief_goes_to_the_one_person_a_name_fits()
    {
        Person Named(string name) => new() { Id = name, Name = name };
        Assert.Equal("Sam Naidoo", ContactRules.Called([Named("Samantha Botha"), Named("Sam Naidoo")], "Sam")!.Name);
        Assert.Null(ContactRules.Called([Named("Sam Naidoo"), Named("Sam Botha")], "Sam"));
        Assert.Null(ContactRules.Called([Named("Samantha Botha")], "Sam"));
    }

    [Fact] // M16
    public void A_file_saved_by_Excel_keeps_its_accents()
    {
        const string words = "Naam;René Müller";
        Assert.Equal(words, TextFiles.Decode(CodePagesEncodingProvider.Instance.GetEncoding(1252)!.GetBytes(words), 1252));
        Assert.Equal(words, TextFiles.Decode(Encoding.UTF8.GetBytes(words)));
        Assert.Equal(words, TextFiles.Decode([.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(words)]));
        Assert.Equal(words, TextFiles.Decode([.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes(words)]));
    }

    [Fact] // M14
    public void A_mail_that_isnt_one_is_a_line_to_show_and_no_surprise() =>
        Assert.Contains("damaged", Assert.Throws<MailUnreadableException>(() => MailReader.Read([], allowRemoteImages: false)).Message);

    private static readonly MailAccount Box = new()
    {
        Id = "a", DisplayName = "Eddie", Address = "eddie@webignite.co.za", ImapHost = "127.0.0.1", ImapPort = 1, SmtpHost = "127.0.0.1", SmtpPort = 1,
    };

    [Theory] // M11
    [InlineData(false)]
    [InlineData(true)]
    public void A_draft_opened_again_quotes_the_mail_as_it_was(bool forward)
    {
        var original = new MimeKit.MimeMessage { Subject = "Menu", Body = new MimeKit.TextPart("html") { Text = "<table><tr><td><b>Flat white</b></td><td>R 38</td></tr></table>" } };
        original.From.Add(new MimeKit.MailboxAddress("Thandi", "thandi@karoo.co.za"));
        var bytes = MailComposer.ToBytes(original);
        var written = (forward ? MailComposer.Forward(bytes, Box) : MailComposer.Reply(bytes, Box, [Box.Address], all: false)) with { Html = "<p>Thanks <b>Thandi</b></p>", Body = "Thanks Thandi" };

        var draft = MailComposer.FromDraft(MailComposer.ToBytes(MailComposer.Build(written, Box)), Box, 5);
        Assert.Equal("<p>Thanks <b>Thandi</b></p>", draft.Html);
        Assert.Contains("<b>Flat white</b>", draft.Quote!.Html);
        Assert.Equal((written.Quote!.Header, forward), (draft.Quote.Header, draft.Quote.IsForward));
        // Opened and saved a second time, it is still quoted once.
        var again = MailComposer.FromDraft(MailComposer.ToBytes(MailComposer.Build(draft, Box)), Box, 6);
        Assert.Equal(draft.Quote.Html, again.Quote!.Html);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(again.Quote.Html!, "Flat white"));
    }

    private static (MailService Mail, MailAccount Account) Open(LocalStore store, FakeImapServer imap, FakeSmtpServer? smtp = null)
    {
        var account = Box with { ImapPort = imap.Port, SmtpPort = smtp?.Port ?? 1 };
        store.SaveMailAccount(account);
        var secrets = new MemorySecretStore();
        secrets.Write(MailService.SecretName(account), "karoo");
        return (new MailService(store, secrets), account);
    }

    [Fact]
    public async Task The_check_finds_the_sign_in_name_each_server_takes_and_mail_is_sent_with_the_one_for_sending()
    {
        using var store = Store();
        // Like Apple's: incoming mail takes the short name, sending the whole address.
        await using var imap = new FakeImapServer("INBOX", "INBOX.Sent") { LetsIn = name => name == "eddie" };
        await using var smtp = new FakeSmtpServer { LetsIn = name => name == "eddie@webignite.co.za" };
        var typed = Box with { ImapPort = imap.Port, SmtpPort = smtp.Port, UserName = "eddie" };

        var check = await MailService.CheckAsync(typed, "karoo", Cancel);
        Assert.Null(check.Problem);
        Assert.Equal(("eddie", "eddie@webignite.co.za"), (check.Account.SignInName, check.Account.SmtpSignInName));
        Assert.Equal(["eddie"], imap.SignIns);
        Assert.Equal(["eddie", "eddie@webignite.co.za"], smtp.SignIns);

        // A name neither takes: the server said no, which is not the same as not being there.
        var wrong = await MailService.CheckAsync(typed with { UserName = "someone" }, "karoo", Cancel);
        Assert.True(wrong.Refused);
        Assert.Equal("The mail server didn't accept the password.", wrong.Problem);
        var gone = await MailService.CheckAsync(typed with { ImapPort = 1 }, "karoo", Cancel);
        Assert.False(gone.Refused);
        Assert.NotNull(gone.Problem);

        store.SaveMailAccount(check.Account);
        var secrets = new MemorySecretStore();
        secrets.Write(MailService.SecretName(check.Account), "karoo");
        await using var mail = new MailService(store, secrets);
        store.SaveMailFolder(Folder("INBOX.Sent", FolderRole.Sent));
        var note = new OutgoingMail { AccountId = "a", To = [new MailPerson(null, "thandi@karoo.co.za")], Subject = "Site", Body = "Done" };
        Assert.Null(await mail.SendAsync(check.Account, MailComposer.Build(note, check.Account), cancel: Cancel));
        Assert.Single(smtp.Sent);
        Assert.Equal("eddie@webignite.co.za", smtp.SignIns[^1]);
        Assert.Equal("eddie", imap.SignIns[^1]);
    }

    [Fact] // M11, M12
    public async Task A_reply_sent_from_drafts_marks_the_mail_answered_and_carries_no_marks_of_the_app()
    {
        using var store = Store();
        await using var imap = new FakeImapServer("INBOX", "INBOX.Sent", "INBOX.Drafts");
        await using var smtp = new FakeSmtpServer();
        var (mail, account) = Open(store, imap, smtp);
        await using (mail)
        {
            store.SaveMailFolder(Folder("INBOX", FolderRole.Inbox));
            store.SaveMailFolder(Folder("INBOX.Sent", FolderRole.Sent));
            store.SaveMailSummaries([Mail(imap.Add("INBOX", "asked@karoo.co.za"), id: "asked@karoo.co.za")]);
            var reply = new OutgoingMail
            {
                AccountId = "a", To = [new MailPerson(null, "thandi@karoo.co.za")], Subject = "Re: Site", Body = "Done", InReplyTo = "asked@karoo.co.za",
                Quote = new Quoted("On Friday Thandi wrote:", "Is it done?", null, IsForward: false),
            };
            Assert.Null(await mail.SendAsync(account, MailComposer.Build(reply, account), cancel: Cancel));

            Assert.DoesNotContain("X-Webignite", Assert.Single(smtp.Sent));
            Assert.Equal("INBOX.Sent", Assert.Single(imap.Added).Folder);
            Assert.Contains(@"\Answered", Assert.Single(imap.Marked));
            Assert.True(store.ListMailSummaries("a", "INBOX").Single().Answered);
        }
    }

    [Fact] // M13
    public void Only_servers_that_keep_sent_mail_themselves_are_asked_for_it()
    {
        bool Keeps(string host) => MailAccounts.KeepsSentItself(Box with { SmtpHost = host });
        Assert.True(Keeps("smtp.gmail.com") && Keeps("smtp.office365.com") && Keeps("smtp-mail.outlook.com"));
        Assert.False(Keeps("smtp.webignite.co.za") || Keeps("notgmail.com"));
    }

    [Theory] // M25
    [InlineData(@"\Seen \Deleted", true)]
    [InlineData(@"\Seen \Deleted \*", false)]
    [InlineData(null, false)]
    public async Task Categories_a_server_wont_keep_stay_on_this_PC(string? keeps, bool here)
    {
        using var store = Store();
        await using var imap = new FakeImapServer("INBOX") { Keeps = keeps };
        var (mail, account) = Open(store, imap);
        await using (mail)
        {
            store.SaveMailFolder(Folder("INBOX", FolderRole.Inbox) with { UidValidity = 1 });
            store.SaveMailSummaries([Mail(imap.Add("INBOX", "m1@x"))]);
            await mail.SetCategoryAsync(account, store.ListMailSummaries("a", "INBOX"), "Accounts", true, Cancel);
            Assert.Equal(here ? 0 : 1, imap.Marked.Count);

            // The next check: this server gives no categories, which is only news from one that keeps them.
            await mail.SyncFolderAsync(account, "INBOX", cancel: Cancel);
            Assert.Equal(here ? ["Accounts"] : [], store.ListMailSummaries("a", "INBOX").Single().Keywords);
        }
    }

    [Fact] // M17, M27
    public async Task A_mailbox_set_up_anew_is_signed_in_to_anew()
    {
        using var store = Store();
        await using var old = new FakeImapServer("INBOX", "INBOX.Old");
        await using var other = new FakeImapServer("INBOX", "INBOX.New");
        var (mail, account) = Open(store, old);
        await using (mail)
        {
            Assert.Equal("INBOX.A", (await mail.CreateFolderAsync(account, null, "A", Cancel)).Path);
            Assert.Equal("INBOX.B", (await mail.CreateFolderAsync(account with { ImapPort = other.Port }, null, "B", Cancel)).Path);
        }
        Assert.Equal(["INBOX", "INBOX.A", "INBOX.Old"], old.FolderPaths());
        Assert.Equal(["INBOX", "INBOX.B", "INBOX.New"], other.FolderPaths());
    }
}
