using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Webignite.Core.Clients;
using Webignite.Core.Mail;
using Webignite.Core.Writing;
using Webignite.Data;
using Webignite.Desktop.Controls;
using Webignite.Desktop.ViewModels;
using Webignite.Mail;
using Webignite.Tests;
using Webignite.Xero.Auth;

namespace Webignite.Desktop.Tests;

/// <summary>The second pass over Mail in docs/bug-review.md, on the page and in the mail check, against a stand-in mail server on this PC.</summary>
public sealed class MailSecondPassPageTests
{
    private static (AppServices Services, MailAccount Account) Open(TestApp app, FakeImapServer imap, List<string>? notes = null)
    {
        var services = new AppServices(app.Store)
        {
            Secrets = new MemorySecretStore(), TokenStore = new MemoryTokenStore(), ShowNote = (title, text, _) => notes?.Add(title + ": " + text),
        };
        var account = Mailbox(services, imap, "a", "eddie@webignite.co.za");
        foreach (var path in imap.FolderPaths())
            Folder(app, path);
        return (services, account);
    }

    private static MailAccount Mailbox(AppServices services, FakeImapServer imap, string id, string address)
    {
        var account = new MailAccount { Id = id, DisplayName = "Eddie", Address = address, ImapHost = "127.0.0.1", ImapPort = imap.Port, SmtpHost = "127.0.0.1", SmtpPort = 1 };
        services.Store.SaveMailAccount(account);
        services.Secrets.Write(MailService.SecretName(account), "karoo");
        return account;
    }

    private static void Folder(TestApp app, string path) => app.Store.SaveMailFolder(new MailFolder
    {
        AccountId = "a", Path = path, Name = path[(path.LastIndexOf('.') + 1)..], Separator = ".",
        Role = path switch { "INBOX" => FolderRole.Inbox, "INBOX.Sent" => FolderRole.Sent, "INBOX.Drafts" => FolderRole.Drafts, "INBOX.Archive" => FolderRole.Archive, _ => FolderRole.Other },
    });

    private static MailSummary Received(FakeImapServer imap, string id, string folder = "INBOX") => new()
    {
        AccountId = "a", Folder = folder, Uid = imap.Add(folder, id), From = new MailPerson("Thandi", "thandi@karoo.co.za"), Subject = "Site " + id, MessageId = id, Date = DateTimeOffset.Now,
    };

    private static readonly MailRule ToBanking = new() { Id = "r", AccountId = "a", Match = RuleMatch.Sender, Text = "thandi@karoo.co.za", MoveTo = "INBOX.Banking", MarkRead = true };

    [Fact] // M38
    public Task A_rule_the_server_stopped_is_tried_again_at_the_next_check() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        await using var imap = new FakeImapServer("INBOX", "INBOX.Banking") { StuckFolder = "INBOX" };
        var (services, _) = Open(app, imap);
        await services.MailCheck.RunAsync();
        services.Settings.MailRules = services.Settings.MailRules with { Rules = [ToBanking] };
        imap.Add("INBOX", "m0@x");
        await services.MailCheck.RunAsync(); // the first look only notes where the inbox is
        imap.Write("INBOX", "m1@x", "thandi@karoo.co.za", "eddie@webignite.co.za", "Statement", DateTimeOffset.Now);
        var said = await services.MailCheck.RunAsync();
        Assert.Contains(said!, s => s.Contains("couldn't finish", StringComparison.Ordinal));
        Assert.Contains("m1@x", imap.MessageIds("INBOX"));
        Assert.DoesNotContain("m1@x", services.Settings.MailRules.RanOn);

        imap.StuckFolder = null;
        await services.MailCheck.RunAsync();
        Assert.Contains("m1@x", imap.MessageIds("INBOX.Banking"));
        await services.Mail.DisposeAsync();
    });

    [Fact] // M38, M39
    public Task Running_the_rules_counts_only_what_the_server_did() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        await using var imap = new FakeImapServer("INBOX", "INBOX.Banking", "INBOX.Old") { StuckFolder = "INBOX" };
        var (services, _) = Open(app, imap);
        app.Store.SaveMailSummaries([Received(imap, "m1@x")]);
        services.Settings.MailRules = new MailRuleSettings { Rules = [ToBanking] };
        using var page = new MailViewModel(services);
        var problems = new List<string>();
        var done = Assert.Single(await services.MailCheck.CarryAsync(page.RulesPart.PlanRules(), problems.Add));
        Assert.Equal((true, null, false), (done.Did.MarkRead, done.Did.MoveTo, done.Whole));
        Assert.Single(problems);

        var (changed, problem) = await page.RulesPart.RunRulesNow([new RuleOutcome(app.Store.ListMailSummaries("a", "INBOX")[0], "INBOX.Banking", [], false, false)]);
        Assert.Equal(0, changed);
        Assert.NotNull(problem);
        await services.Mail.DisposeAsync();
    });

    [Fact]
    public Task A_check_that_goes_well_takes_away_what_the_failed_one_before_it_said() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        await using var imap = new FakeImapServer("INBOX", "INBOX.Karoo");
        var (services, account) = Open(app, imap);
        var password = services.Secrets.Read(MailService.SecretName(account))!;
        services.Secrets.Delete(MailService.SecretName(account));
        using var page = new MailViewModel(services);
        await page.SyncAll();
        Assert.True(page.StatusIsProblem);
        services.Secrets.Write(MailService.SecretName(account), password);
        await page.SyncAll();
        Assert.Equal((false, ""), (page.StatusIsProblem, page.Status));

        // Any other problem stays to be read.
        page.SetStatus("Only 1 of 2 moved", true);
        await page.SyncAll();
        Assert.True(page.StatusIsProblem);
        await services.Mail.DisposeAsync();
    });

    [Fact] // M65
    public Task Mail_that_moved_before_the_server_stopped_goes_off_the_list_and_can_be_undone() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        await using var imap = new FakeImapServer("INBOX", "INBOX.Karoo", "INBOX.Archive") { StuckFolder = "INBOX.Karoo" };
        var (services, _) = Open(app, imap);
        MailSummary[] both = [Received(imap, "m1@x"), Received(imap, "m2@x", "INBOX.Karoo")];
        app.Store.SaveMailSummaries(both);
        using var page = new MailViewModel(services);
        Assert.False(await page.ArchiveMail(both));
        Assert.True(page.StatusIsProblem);
        Assert.Contains("Only 1 of 2 moved", page.Status, StringComparison.Ordinal);
        Assert.Equal(["m1@x"], imap.MessageIds("INBOX.Archive"));
        Assert.True(services.UndoLast());
        for (var i = 0; i < 100 && imap.MessageIds("INBOX").Count == 0; i++)
            await Task.Delay(20);
        Assert.Equal(["m1@x"], imap.MessageIds("INBOX"));
        await services.Mail.DisposeAsync();
    });

    [Fact] // M42, M41
    public Task Mail_moved_from_a_search_stays_on_its_list_in_the_new_folder() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        await using var imap = new FakeImapServer("INBOX", "INBOX.Karoo", "INBOX.Archive");
        var (services, account) = Open(app, imap);
        app.Store.SaveMailSummaries([Received(imap, "m1@x"), Received(imap, "m2@x")]);
        using var page = new MailViewModel(services);
        page.Search = "Site";
        for (var i = 0; i < 100 && page.Messages.Count < 2; i++)
            await Task.Delay(20);
        var row = page.Messages.Single(m => m.Summary.MessageId == "m1@x");
        var karoo = new FolderNodeViewModel(app.Store.ListMailFolders("a").Single(f => f.Name == "Karoo"), account, page);
        await page.MoveTo(karoo, [row.Summary]);
        Assert.Equal(["m1@x"], imap.MessageIds("INBOX.Karoo"));
        Assert.Contains(page.Messages, m => m.Summary is { MessageId: "m1@x", Folder: "INBOX.Karoo" });
        // Archived, it does go.
        await page.ArchiveMail([page.Messages.Single(m => m.Summary.MessageId == "m2@x").Summary]);
        Assert.DoesNotContain(page.Messages, m => m.Summary.MessageId == "m2@x");
        await services.Mail.DisposeAsync();
    });

    [Fact] // M47
    public Task Mail_isnt_moved_into_Snoozed_and_a_second_snooze_only_changes_the_time() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        await using var imap = new FakeImapServer("INBOX", "INBOX.Karoo", "INBOX.Snoozed");
        var (services, account) = Open(app, imap);
        var mail = Received(imap, "m1@x", "INBOX.Snoozed");
        var other = Received(imap, "m2@x");
        app.Store.SaveMailSummaries([mail, other]);
        services.Settings.Snooze = new SnoozeSettings { Snoozed = [new SnoozedMail { AccountId = "a", MessageId = "m1@x", BackTo = "INBOX.Karoo", Until = DateTimeOffset.Now }] };
        using var page = new MailViewModel(services);
        var until = DateTimeOffset.Now.AddDays(2);
        Assert.True(await page.SnoozePart.SnoozeUntil(until, [mail]));
        var kept = Assert.Single(services.Settings.Snooze.Snoozed);
        Assert.Equal(("INBOX.Karoo", until), (kept.BackTo, kept.Until));

        await page.MoveTo(new FolderNodeViewModel(app.Store.ListMailFolders("a").Single(f => f.Name == "Snoozed"), account, page), [other]);
        Assert.True(page.StatusIsProblem);
        Assert.Equal(["m2@x"], imap.MessageIds("INBOX"));
        await services.Mail.DisposeAsync();
    });

    [Fact] // M48, M52
    public Task Removing_a_mailbox_takes_what_was_set_up_for_it_and_its_unsent_mail_is_kept() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        await using var imap = new FakeImapServer("INBOX", "INBOX.Drafts");
        var notes = new List<string>();
        var (services, account) = Open(app, imap, notes);
        services.Settings.MailRules = new MailRuleSettings { Rules = [ToBanking, ToBanking with { Id = "other", AccountId = "b" }] };
        services.Settings.SendLater = services.Settings.SendLater with { Scheduled = [new ScheduledSend { Id = "s", AccountId = "a", DraftUid = 1, SendAt = DateTimeOffset.Now.AddDays(1), To = "Thandi", Subject = "Quote" }] };
        services.OnTheirWay.Keep(account, new OutgoingMail { AccountId = "a", To = [new(null, "thandi@karoo.co.za")], Subject = "Quote", Body = "Here it is." }, null);
        await services.OnTheirWay.Keeping;
        using (var page = new MailViewModel(services))
        {
            page.Setup.Edit(account);
            await page.Setup.RemoveCommand.ExecuteAsync(null);
        }
        Assert.Equal("other", Assert.Single(services.Settings.MailRules.Rules).Id);
        Assert.Empty(services.Settings.SendLater.Scheduled);
        Assert.Contains(notes, n => n.StartsWith("Mail set for later won't go", StringComparison.Ordinal));

        // With no mailbox at all it stays kept here; with another, it is in that one's Drafts.
        var (next, _) = (new AppServices(app.Store) { Secrets = new MemorySecretStore(), TokenStore = new MemoryTokenStore(), ShowNote = (t, text, _) => notes.Add(t + ": " + text) }, 0);
        await next.OnTheirWay.PutInDraftsAsync([]);
        Assert.Empty(imap.Added);
        var info = Mailbox(next, imap, "i", "info@webignite.co.za");
        app.Store.SaveMailFolder(new MailFolder { AccountId = "i", Path = "INBOX.Drafts", Name = "Drafts", Role = FolderRole.Drafts });
        await next.OnTheirWay.PutInDraftsAsync([info]);
        Assert.Equal("INBOX.Drafts", Assert.Single(imap.Added).Folder);
        Assert.Contains(notes, n => n.Contains("has been removed", StringComparison.Ordinal));
        await services.Mail.DisposeAsync();
        await next.Mail.DisposeAsync();
    });

    [Fact] // M49, M70
    public Task A_first_mailbox_half_typed_stays_as_it_is() => Ui.Run(() =>
    {
        using var app = new TestApp();
        using var page = new MailViewModel(app.Services);
        Assert.True(page.Setup.IsOpen);
        page.Setup.Address = "eddie@gmail.com";
        page.Setup.Password = "half";
        Assert.Equal("imap.gmail.com", page.Setup.ImapHost);
        Assert.Contains("app password", page.Setup.ProviderHelp, StringComparison.Ordinal);
        page.Reload();
        Assert.Equal(("eddie@gmail.com", "half"), (page.Setup.Address, page.Setup.Password));
        Assert.True(page.HoldsWork);
        Assert.False(page.HasMailGoing);
    });

    [Fact] // M43, M58
    public Task A_new_mail_from_all_inboxes_goes_from_the_everyday_mailbox() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        await using var imap = new FakeImapServer("INBOX");
        var (services, account) = Open(app, imap);
        app.Store.SaveMailAccount(account with { Address = "accounts@webignite.co.za", SendsInvoices = true });
        var everyday = Mailbox(services, imap, "e", "eddie@webignite.co.za");
        using var page = new MailViewModel(services);
        Assert.False(page.WriteToLink("https://karoo.co.za"));
        Assert.True(page.WriteToLink("mailto:thandi@karoo.co.za?subject=Hello"));
        Assert.Equal((everyday.Id, "Hello"), (page.Composer!.From.Id, page.Composer.Subject));
        Assert.Contains("thandi@karoo.co.za", page.Composer.To, StringComparison.Ordinal);
        await services.Mail.DisposeAsync();
    });

    [Fact] // M44
    public Task Backspace_on_the_last_letter_leaves_the_person_before_it() => Ui.Run(() =>
    {
        var box = new AddressBox { Text = "thandi@karoo.co.za, s" };
        var window = new Window { Content = box };
        window.Show();
        void Back() => box.Box.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Back, Source = box.Box });
        box.Box.CaretIndex = 1;
        Back();
        Assert.Equal(("", "thandi@karoo.co.za"), (box.Box.Text ?? "", Assert.Single(box.Chips)));
        Back();
        Assert.Empty(box.Chips);
        Assert.Equal("thandi@karoo.co.za", box.Box.Text);
        window.Close();
    });

    [Fact] // M35, M60
    public Task AltGr_types_a_letter_and_a_line_put_in_replaces_what_is_picked() => Ui.Run(() =>
    {
        var editor = new RichTextEditor { Document = RichText.FromText("Here it is") };
        var window = new Window { Content = editor };
        window.Show();
        void Press(KeyModifiers held) => editor.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.A, KeyModifiers = held, Source = editor });
        Press(KeyModifiers.Control | KeyModifiers.Alt);
        Assert.False(editor.HasSelection);
        Press(KeyModifiers.Control);
        Assert.True(editor.HasSelection);
        editor.InsertRule();
        Assert.DoesNotContain("Here it is", RichText.ToText(editor.Document!), StringComparison.Ordinal);
        Assert.Contains(editor.Document!.Blocks, b => b is RuleBlock);
        window.Close();
    });

    [Fact] // M54, M55
    public Task A_category_takes_its_rule_along_and_a_client_known_by_name_isnt_added_twice() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        await using var imap = new FakeImapServer("INBOX");
        var (services, _) = Open(app, imap);
        app.Store.SaveClient(new Client { Id = "c", Name = "Thandi" });
        services.Settings.MailCategories = [.. services.Settings.MailCategories, new MailCategory("own-cat", "Waiting", "blue")];
        services.Settings.MailRules = new MailRuleSettings { Rules = [ToBanking with { Category = "own-cat" }] };
        using var page = new MailViewModel(services);
        page.AddClientFrom(new MailPerson("Thandi", "thandi@karoo.co.za"), "Thandi");
        var client = Assert.Single(services.Clients.List(), c => c.Name == "Thandi");
        Assert.Equal(("c", "thandi@karoo.co.za"), (client.Id, client.Email));

        page.EditorsPart.StartEditCategory(services.Settings.MailCategories.Single(c => c.Keyword == "own-cat"));
        page.EditorsPart.RemoveCategory(page.EditorsPart.CategoryEditor!);
        Assert.Null(Assert.Single(services.Settings.MailRules.Rules).Category);
        Assert.Contains("1 mail rule no longer gives it", page.Status, StringComparison.Ordinal);
        await services.Mail.DisposeAsync();
    });

    [Fact] // M40
    public Task Focus_stays_on_a_mail_the_server_wouldnt_archive() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        await using var imap = new FakeImapServer("INBOX", "INBOX.Archive") { StuckFolder = "INBOX" };
        var (services, _) = Open(app, imap);
        app.Store.SaveMailSummaries([Received(imap, "m1@x"), Received(imap, "m2@x")]);
        using var page = new MailViewModel(services);
        page.FocusPart.Start();
        var front = page.Reader!.Summary.MessageId;
        await page.FocusPart.ArchiveCommand.ExecuteAsync(null);
        Assert.Equal((2, front), (page.FocusPart.Left, page.Reader!.Summary.MessageId));
        Assert.NotEqual("", page.FocusPart.Message);
        await services.Mail.DisposeAsync();
    });
}
