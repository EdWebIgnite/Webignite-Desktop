using System.Security.Cryptography;
using Webignite.Core.Mail;
using Webignite.Data;
using Webignite.Mail;

namespace Webignite.Tests;

/// <summary>Claude and ChatGPT making mail folders and moving mail: what they may ask for, and putting it back.</summary>
public sealed class AssistantMailFilingTests : IDisposable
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

    public AssistantMailFilingTests()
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
            store.SaveMailFolder(new MailFolder { AccountId = id, Path = "INBOX.spam", Name = "spam", Role = FolderRole.Junk });
        }
        store.SaveMailFolder(new MailFolder { AccountId = "work", Path = "INBOX.Clients", Name = "Clients", Role = FolderRole.Other });
        store.SaveMailFolder(new MailFolder { AccountId = "work", Path = "INBOX.Clients.Karoo", Name = "Karoo", Role = FolderRole.Other });
        store.SaveMailFolder(new MailFolder { AccountId = "work", Path = "INBOX.Old.Karoo", Name = "Karoo", Role = FolderRole.Other });
        store.SaveMailSummaries(
        [
            new MailSummary { AccountId = "work", Folder = "INBOX", Uid = 41, Date = DateTimeOffset.Now, Subject = "Booking page" },
            new MailSummary { AccountId = "work", Folder = "INBOX.Clients", Uid = 9, Date = DateTimeOffset.Now, Subject = "Sitemap" },
            new MailSummary { AccountId = "accounts", Folder = "INBOX", Uid = 1, Date = DateTimeOffset.Now, Subject = "Proof of payment" },
        ]);
    }

    [Theory]
    [InlineData("Karoo Coffee", null)]
    [InlineData("", "Give the folder a name.")]
    [InlineData("Clients/Karoo", "Use a plain name")]
    [InlineData("Clients.Karoo", "Use a plain name")]
    [InlineData("Trash", "Trash is the name of one of the mailbox's own folders")]
    [InlineData(" inbox ", "inbox is the name of one of the mailbox's own folders")]
    [InlineData("Deleted Items", "Deleted Items is the name of one of the mailbox's own folders")]
    [InlineData("Junk E-mail", "Junk E-mail is the name of one of the mailbox's own folders")]
    [InlineData("To Delete", null)]
    public void Folder_names_are_plain(string name, string? problem)
    {
        var said = AssistantMailMoves.CheckFolderName(name);
        if (problem is null)
            Assert.Null(said);
        else
            Assert.StartsWith(problem, said);
    }

    [Fact]
    public void Ids_are_taken_once_and_at_most_a_hundred()
    {
        Assert.Equal(["a/1/INBOX"], AssistantMailMoves.CheckIds(["a/1/INBOX", " a/1/INBOX ", ""]).Ids);
        Assert.NotNull(AssistantMailMoves.CheckIds([]).Problem);
        Assert.NotNull(AssistantMailMoves.CheckIds([.. Enumerable.Range(1, 101).Select(i => $"a/{i}/INBOX")]).Problem);
    }

    [Fact]
    public void What_is_kept_puts_each_mail_back_to_the_folder_it_left()
    {
        MailSummary Mail(string folder, uint uid) => new() { AccountId = "work", Folder = folder, Uid = uid, MessageId = $"{uid}@x" };
        var kept = AssistantMailMoves.Keep(
        [
            new MailMoved(Mail("INBOX", 41), Mail("INBOX.Trash", 7)),
            new MailMoved(Mail("INBOX", 42), Mail("INBOX.Trash", 8)),
            new MailMoved(Mail("INBOX.Clients", 9), Mail("INBOX.Trash", 9)),
        ]);

        var back = AssistantMailMoves.PutBack("work", kept);

        Assert.Equal(["INBOX", "INBOX.Clients"], back.Select(b => b.Folder));
        Assert.Equal([7u, 8u], back[0].Mail.Select(m => m.Uid));
        Assert.All(back.SelectMany(b => b.Mail), m => Assert.Equal("INBOX.Trash", m.Folder));
        Assert.Equal("7@x", back[0].Mail[0].MessageId);
        Assert.Empty(AssistantMailMoves.PutBack("work", "not json"));
    }

    [Fact]
    public async Task Mail_from_two_mailboxes_is_refused()
    {
        var e = await Assert.ThrowsAsync<AssistantException>(() => tools.MoveAsync(["work/41/INBOX", "accounts/1/INBOX"], "Clients", "Claude", Cancel));
        Assert.Contains("more than one mailbox", e.Message);
    }

    [Fact]
    public async Task A_folder_that_isnt_there_or_is_in_two_places_is_refused()
    {
        var missing = await Assert.ThrowsAsync<AssistantException>(() => tools.MoveAsync(["work/41/INBOX"], "Receipts", "Claude", Cancel));
        Assert.Contains("create_mail_folder", missing.Message);
        var twice = await Assert.ThrowsAsync<AssistantException>(() => tools.MoveAsync(["work/41/INBOX"], "Karoo", "Claude", Cancel));
        Assert.Contains("INBOX.Clients.Karoo", twice.Message);
        Assert.Contains("INBOX.Old.Karoo", twice.Message);
    }

    [Fact]
    public async Task A_folder_called_other_is_that_folder_not_every_folder_made()
    {
        store.SaveMailFolder(new MailFolder { AccountId = "work", Path = "INBOX.Other", Name = "Other", Role = FolderRole.Other, Synced = DateTimeOffset.UtcNow });
        store.SaveMailFolder(store.ListMailFolders("work").Single(f => f.Path == "INBOX.Clients") with { Synced = DateTimeOffset.UtcNow });
        store.SaveMailSummaries([new MailSummary { AccountId = "work", Folder = "INBOX.Other", Uid = 3, Date = DateTimeOffset.Now, Subject = "Plugin update" }]);

        var found = await tools.SearchAsync(null, "eddie@webignite.co.za", "Other", false, 50, cancel: Cancel);

        Assert.Equal(["Plugin update"], found.Mail.Select(m => m.Subject));
    }

    [Theory]
    [InlineData("Trash")]
    [InlineData("trash")]
    [InlineData("INBOX.Trash")]
    [InlineData("Junk")]
    [InlineData("spam")]
    public async Task Assistants_never_put_mail_in_trash_or_junk(string folder)
    {
        var e = await Assert.ThrowsAsync<AssistantException>(() => tools.MoveAsync(["work/41/INBOX"], folder, "ChatGPT", Cancel));

        Assert.Contains("To Delete", e.Message);
        Assert.Empty(AssistantLog.List(store));
        Assert.Equal("INBOX", store.ListMailSummaries("work", "INBOX", 10).Single().Folder);
    }

    [Fact]
    public async Task Mail_already_in_the_folder_isnt_moved_or_listed()
    {
        var filed = await tools.MoveAsync(["work/9/INBOX.Clients"], "Clients", "Claude", Cancel);

        Assert.Equal(0, filed.Moved);
        Assert.Equal(1, filed.AlreadyThere);
        Assert.Empty(AssistantLog.List(store));
    }

    [Fact]
    public async Task A_mailbox_not_shared_with_assistants_is_out_of_reach()
    {
        store.SaveMailAccount(Accounts with { AssistantsMayRead = false });
        await Assert.ThrowsAsync<AssistantException>(() => tools.MoveAsync(["accounts/1/INBOX"], "Inbox", "Claude", Cancel));
        await Assert.ThrowsAsync<AssistantException>(() => tools.CreateFolderAsync("accounts", "Receipts", null, "Claude", Cancel));
    }

    [Fact]
    public async Task A_folder_already_there_is_used_as_it_is()
    {
        var made = await tools.CreateFolderAsync("eddie", "karoo", "Clients", "ChatGPT", Cancel);

        Assert.True(made.AlreadyThere);
        Assert.Equal("INBOX.Clients.Karoo", made.Path);
        Assert.Empty(AssistantLog.List(store));
    }

    [Fact]
    public async Task With_two_mailboxes_shared_the_mailbox_has_to_be_named()
    {
        var e = await Assert.ThrowsAsync<AssistantException>(() => tools.CreateFolderAsync(null, "Receipts", null, "Claude", Cancel));
        Assert.Contains("which mailbox", e.Message);
    }

    public void Dispose()
    {
        store.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(folder, recursive: true);
    }
}
