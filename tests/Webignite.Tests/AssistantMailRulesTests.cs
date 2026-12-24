using System.Security.Cryptography;
using Webignite.Core.Mail;
using Webignite.Data;
using Webignite.Mail;

namespace Webignite.Tests;

/// <summary>Claude and ChatGPT renaming and removing mail folders and making mail rules: what they may ask for.</summary>
public sealed class AssistantMailRulesTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("webignite-").FullName;
    private readonly LocalStore store;
    private readonly AssistantTools tools;
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private static readonly MailAccount Work = new()
    {
        Id = "work", DisplayName = "Eddie", Address = "eddie@webignite.co.za",
        ImapHost = "mail.webignite.co.za", SmtpHost = "smtp.webignite.co.za", AssistantsMayRead = true,
    };

    private static readonly MailAccount Accounts = Work with { Id = "accounts", DisplayName = "Webignite Accounts", Address = "accounts@webignite.co.za" };

    public AssistantMailRulesTests()
    {
        store = new LocalStore(Path.Combine(folder, "test.db"), new Vault(RandomNumberGenerator.GetBytes(32)));
        // No password is saved, so nothing here can reach a mail server: only what is decided before it is tested.
        tools = new AssistantTools(store, new MailService(store, new MemorySecretStore()));
        store.SaveMailAccount(Work);
        store.SaveMailAccount(Accounts);
        foreach (var id in new[] { "work", "accounts" })
        {
            store.SaveMailFolder(new MailFolder { AccountId = id, Path = "INBOX", Name = "Inbox", Role = FolderRole.Inbox });
            store.SaveMailFolder(new MailFolder { AccountId = id, Path = "INBOX.Trash", Name = "Trash", Role = FolderRole.Trash });
            store.SaveMailFolder(new MailFolder { AccountId = id, Path = "INBOX.Drafts", Name = "Drafts", Role = FolderRole.Drafts });
        }
        store.SaveMailFolder(new MailFolder { AccountId = "work", Path = "INBOX.Clients", Name = "Clients", Role = FolderRole.Other });
        store.SaveMailFolder(new MailFolder { AccountId = "work", Path = "INBOX.Clients.Karoo", Name = "Karoo", Role = FolderRole.Other });
        store.SaveMailFolder(new MailFolder { AccountId = "work", Path = "INBOX.Banking", Name = "Banking", Role = FolderRole.Other });
        store.SaveMailFolder(new MailFolder { AccountId = "work", Path = "INBOX.Snoozed", Name = "Snoozed", Role = FolderRole.Other });
        store.SetSetting(MailCategories.SettingName, new List<MailCategory> { new("accounts", "Accounts", "orange"), new("waiting", "Waiting on someone", "purple") });
    }

    private MailRuleSettings Rules => store.GetSetting<MailRuleSettings>(MailRuleSettings.SettingName) ?? new MailRuleSettings();

    [Fact]
    public void A_rule_is_made_once_for_one_mailbox_described_and_listed()
    {
        var made = tools.CreateRule("eddie@webignite.co.za", "domain", " fnb.co.za ", "Banking", "Accounts", false, true, "Claude");

        Assert.False(made.AlreadyThere);
        Assert.Equal("Mail from fnb.co.za goes to Banking, gets Accounts and is marked read.", made.Said);
        var rule = Assert.Single(Rules.Rules);
        Assert.Equal(("work", RuleMatch.Domain, "fnb.co.za", "INBOX.Banking", "accounts"), (rule.AccountId, rule.Match, rule.Text, rule.MoveTo, rule.Category));
        Assert.True(rule.On);
        Assert.Contains("Made a mail rule", Assert.Single(AssistantLog.List(store)).What);

        var again = tools.CreateRule("eddie@webignite.co.za", "Domain", "FNB.co.za", "INBOX.Banking", "accounts", false, true, "ChatGPT");
        Assert.True(again.AlreadyThere);
        Assert.Equal(rule.Id, again.Id);
        Assert.Single(Rules.Rules);

        Assert.Equal(made.Said, Assert.Single(tools.ListRules()).Said);
    }

    [Fact]
    public void Rules_for_a_mailbox_not_shared_with_assistants_are_out_of_sight()
    {
        tools.CreateRule("accounts@webignite.co.za", "subject", "Statement", null, null, true, false, "Claude");
        store.SaveMailAccount(Accounts with { AssistantsMayRead = false });

        Assert.Empty(tools.ListRules());
        Assert.Throws<AssistantException>(() => tools.CreateRule("accounts@webignite.co.za", "subject", "Statement", null, null, true, false, "Claude"));
    }

    [Theory]
    [InlineData("colour", "fnb.co.za", null, null, false, "sender, domain, subject or to")]
    [InlineData("domain", "", "Banking", null, false, "Type the domain")]
    [InlineData("domain", "fnb.co.za", null, null, false, "Pick at least one thing to do")]
    [InlineData("domain", "fnb.co.za", "Inbox", null, false, "can't move mail to Inbox")]
    [InlineData("domain", "fnb.co.za", "Drafts", null, false, "can't move mail to Drafts")]
    [InlineData("domain", "fnb.co.za", "Trash", null, false, "deleting is the user's")]
    [InlineData("domain", "fnb.co.za", "INBOX.Trash", null, false, "deleting is the user's")]
    [InlineData("domain", "fnb.co.za", "Receipts", null, false, "create_mail_folder")]
    [InlineData("domain", "fnb.co.za", null, "Urgent", false, "Accounts, Waiting on someone")]
    public void A_rule_that_cant_work_is_refused_in_plain_words(string match, string text, string? moveTo, string? category, bool important, string said)
    {
        var e = Assert.Throws<AssistantException>(() => tools.CreateRule("eddie@webignite.co.za", match, text, moveTo, category, important, false, "Claude"));
        Assert.Contains(said, e.Message);
        Assert.Empty(Rules.Rules);
    }

    [Fact]
    public void A_rule_needs_its_mailbox_named_when_more_than_one_is_shared()
    {
        var e = Assert.Throws<AssistantException>(() => tools.CreateRule(null, "domain", "fnb.co.za", null, null, true, false, "Claude"));
        Assert.Contains("which mailbox", e.Message);
    }

    [Fact]
    public void A_rule_is_changed_only_where_asked_and_can_be_put_back()
    {
        var made = tools.CreateRule("eddie@webignite.co.za", "domain", "fnb.co.za", "Banking", "Accounts", false, false, "Claude");

        var changed = tools.UpdateRule(made.Id, null, null, "none", null, null, true, false, "Claude");

        var rule = Assert.Single(Rules.Rules);
        Assert.Equal((RuleMatch.Domain, "fnb.co.za", null, "accounts", true, false), (rule.Match, rule.Text, rule.MoveTo, rule.Category, rule.MarkRead, rule.On));
        Assert.Equal("Mail from fnb.co.za gets Accounts and is marked read.", changed.Said);
        var entry = AssistantLog.List(store).First();
        Assert.Contains("Before: Mail from fnb.co.za goes to Banking and gets Accounts.", entry.What);

        var back = MailRuleUndo.PutBack(Rules.Rules, entry.Before);
        Assert.Equal(("INBOX.Banking", false, true), (back![0].MoveTo, back[0].MarkRead, back[0].On));

        var same = tools.UpdateRule(made.Id, null, null, null, null, null, null, null, "Claude");
        Assert.True(same.AlreadyThere);
        var empty = Assert.Throws<AssistantException>(() => tools.UpdateRule(made.Id, null, null, null, "none", null, false, null, "Claude"));
        Assert.Contains("Pick at least one thing to do", empty.Message);
    }

    [Fact]
    public void A_removed_rule_can_be_put_back_and_a_made_one_taken_away()
    {
        var made = tools.CreateRule("eddie@webignite.co.za", "subject", "Statement", null, null, true, false, "Claude");
        var other = tools.CreateRule("eddie@webignite.co.za", "domain", "xneelo.co.za", "Banking", null, false, false, "Claude");
        var madeEntry = AssistantLog.List(store).Last();

        tools.DeleteRule(made.Id, "ChatGPT");

        Assert.Equal(other.Id, Assert.Single(Rules.Rules).Id);
        var removed = AssistantLog.List(store).First();
        Assert.Contains("Removed a mail rule", removed.What);
        var back = MailRuleUndo.PutBack(Rules.Rules, removed.Before)!;
        Assert.Equal([other.Id, made.Id], back.Select(r => r.Id));
        Assert.Equal([other.Id], MailRuleUndo.PutBack(back, madeEntry.Before)!.Select(r => r.Id));
        Assert.Null(MailRuleUndo.PutBack(back, "not json"));

        Assert.Throws<AssistantException>(() => tools.DeleteRule(made.Id, "Claude"));
        Assert.Throws<AssistantException>(() => tools.UpdateRule("", null, null, null, null, null, null, false, "Claude"));
    }

    [Fact]
    public void A_rule_in_a_mailbox_not_shared_with_assistants_cant_be_changed_or_removed()
    {
        var made = tools.CreateRule("accounts@webignite.co.za", "subject", "Statement", null, null, true, false, "Claude");
        store.SaveMailAccount(Accounts with { AssistantsMayRead = false });

        Assert.Throws<AssistantException>(() => tools.UpdateRule(made.Id, null, null, null, null, null, null, false, "Claude"));
        Assert.Throws<AssistantException>(() => tools.DeleteRule(made.Id, "Claude"));
        Assert.Single(Rules.Rules);
    }

    [Theory]
    [InlineData("Trash", "Customers", "can't be renamed")]
    [InlineData("Snoozed", "Later", "snoozed mail")]
    [InlineData("Clients", "Clients.Old", "can't have a dot")]
    [InlineData("Clients", "banking", "already a folder with that name")]
    [InlineData("Clients", "Trash", "already a folder with that name")]
    [InlineData("Clients", "Deleted Items", "mailbox's own folders")]
    [InlineData("Clients", "Spam", "mailbox's own folders")]
    [InlineData("Clients", "inbox", "Inbox is taken")]
    [InlineData("Receipts", "Bills", "no folder called Receipts")]
    public async Task Only_a_folder_eddie_made_can_be_renamed_and_to_a_plain_free_name(string from, string to, string said)
    {
        var e = await Assert.ThrowsAsync<AssistantException>(() => tools.RenameFolderAsync("eddie@webignite.co.za", from, to, "Claude", Cancel));
        Assert.Contains(said, e.Message);
    }

    [Fact]
    public async Task Renaming_to_the_same_name_changes_nothing()
    {
        var renamed = await tools.RenameFolderAsync("eddie@webignite.co.za", "Banking", "Banking", "Claude", Cancel);
        Assert.Equal(("Banking", "INBOX.Banking", 0), (renamed.To, renamed.Path, renamed.RulesFollowed));
        Assert.Empty(AssistantLog.List(store));
    }

    [Fact]
    public async Task A_folder_with_folders_inside_or_a_rule_moving_mail_into_it_stays()
    {
        var inside = await Assert.ThrowsAsync<AssistantException>(() => tools.RemoveFolderAsync("eddie@webignite.co.za", "Clients", "Claude", Cancel));
        Assert.Contains("folders inside it", inside.Message);

        tools.CreateRule("eddie@webignite.co.za", "domain", "fnb.co.za", "Banking", null, false, false, "Claude");
        var ruled = await Assert.ThrowsAsync<AssistantException>(() => tools.RemoveFolderAsync("eddie@webignite.co.za", "Banking", "Claude", Cancel));
        Assert.Contains("1 mail rule moves mail into Banking", ruled.Message);

        var own = await Assert.ThrowsAsync<AssistantException>(() => tools.RemoveFolderAsync("eddie@webignite.co.za", "Trash", "Claude", Cancel));
        Assert.Contains("can't be removed", own.Message);
        Assert.Equal(3, store.ListMailFolders("work").Count(f => f.Role == FolderRole.Other && f.Name != "Snoozed"));
    }

    [Fact]
    public void A_renamed_folder_takes_its_rules_with_it_and_its_folders_inside()
    {
        Assert.Equal("INBOX.Customers", FolderNames.Renamed("INBOX.Clients", " Customers "));
        Assert.Equal("Clients/Customers", FolderNames.Renamed("Clients/Old", "Customers"));
        Assert.Equal("Customers", FolderNames.Renamed("Clients", "Customers"));

        MailRule Rule(string account, string? to) => new() { Id = MailRule.NewId(), AccountId = account, Text = "x", MoveTo = to };
        var rules = new[] { Rule("work", "INBOX.Clients"), Rule("work", "INBOX.Clients.Karoo"), Rule("work", "INBOX.ClientsOld"), Rule("accounts", "INBOX.Clients"), Rule("work", null) };

        var after = MailRules.FolderRenamed(rules, "work", "INBOX.Clients", "INBOX.Customers");

        Assert.Equal(["INBOX.Customers", "INBOX.Customers.Karoo", "INBOX.ClientsOld", "INBOX.Clients", null], after.Select(r => r.MoveTo));
        Assert.Equal(2, MailRules.MovingInto(rules, "work", "INBOX.Clients").Count);
    }

    public void Dispose()
    {
        store.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(folder, recursive: true);
    }
}
