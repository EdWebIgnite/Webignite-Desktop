using System.Security.Cryptography;
using Webignite.Core;
using Webignite.Core.Mail;
using Webignite.Data;
using Webignite.Mail;

namespace Webignite.Tests;

/// <summary>
/// What Claude or ChatGPT changed is listed in runs, one request's changes together, and a run can be put back all at
/// once, newest first: the mailbox sort that went wrong (folders made, mail moved, old folders removed) undone in one go.
/// </summary>
public sealed class AssistantRunPutBackTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("webignite-").FullName;
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private sealed record Change(string Who, DateTimeOffset At);

    [Fact]
    public void One_assistants_changes_close_together_make_one_run()
    {
        var start = new DateTimeOffset(2026, 12, 14, 10, 0, 0, TimeSpan.Zero);
        Change At(string who, int minutes) => new(who, start.AddMinutes(minutes));
        // Newest first, as the list is kept.
        Change[] changes = [At("ChatGPT", 70), At("ChatGPT", 55), At("Claude", 50), At("ChatGPT", 12), At("ChatGPT", 5), At("ChatGPT", 0)];

        var runs = AssistantRuns.Group(changes, c => c.Who, c => c.At);

        Assert.Equal([2, 1, 3], runs.Select(r => r.Count));
        Assert.Equal("Claude", runs[1][0].Who);
        Assert.Empty(AssistantRuns.Group(Array.Empty<Change>(), c => c.Who, c => c.At));
        // Over twenty minutes apart is a new run, even from the same assistant.
        Assert.Equal(2, AssistantRuns.Group([At("Claude", 30), At("Claude", 9)], c => c.Who, c => c.At).Count);
    }

    [Fact]
    public void Put_back_all_says_how_far_it_got()
    {
        Assert.Equal("Put back all 4 changes.", AssistantRuns.PutBackSaid(4, 4, null, null));
        Assert.Equal("Put back 2 of 4, then stopped at \"Made the mail folder Finance\": There's still mail in this folder.",
            AssistantRuns.PutBackSaid(2, 4, "Made the mail folder Finance", "There's still mail in this folder."));
        Assert.StartsWith("ChatGPT, ", AssistantRuns.Heading("ChatGPT", DateTimeOffset.Now.AddMinutes(-9), DateTimeOffset.Now, 5));
        Assert.EndsWith(", 5 changes", AssistantRuns.Heading("ChatGPT", DateTimeOffset.Now.AddMinutes(-9), DateTimeOffset.Now, 5));
    }

    [Fact]
    public async Task A_mailbox_sort_is_put_back_newest_first_in_one_go()
    {
        await using var server = new FakeImapServer("INBOX", "INBOX.Trash", "INBOX.Banking Emails");
        server.Add("INBOX.Banking Emails", "1@fnb");
        server.Add("INBOX.Banking Emails", "2@fnb");
        using var store = new LocalStore(Path.Combine(folder, "test.db"), new Vault(RandomNumberGenerator.GetBytes(32)));
        var account = new MailAccount
        {
            Id = "eddie", DisplayName = "Eddie", Address = "eddie@webignite.co.za",
            ImapHost = "127.0.0.1", ImapPort = server.Port, SmtpHost = "127.0.0.1", AssistantsMayRead = true,
        };
        store.SaveMailAccount(account);
        var secrets = new MemorySecretStore();
        secrets.Write(MailService.SecretName(account), "karoo");
        await using var mail = new MailService(store, secrets);
        var tools = new AssistantTools(store, mail);
        await mail.SyncAccountAsync(account, Cancel);
        store.SaveMailSummaries(
        [
            new MailSummary { AccountId = "eddie", Folder = "INBOX.Banking Emails", Uid = 1, MessageId = "1@fnb", Date = DateTimeOffset.Now },
            new MailSummary { AccountId = "eddie", Folder = "INBOX.Banking Emails", Uid = 2, MessageId = "2@fnb", Date = DateTimeOffset.Now },
        ]);

        // What ChatGPT did on the day: a new folder inside a new folder, the mail moved in, the old folder removed, renamed once more.
        await tools.CreateFolderAsync(null, "Finance", null, "ChatGPT", Cancel);
        await tools.CreateFolderAsync(null, "Banking", "Finance", "ChatGPT", Cancel);
        await tools.MoveAsync(["eddie/1/INBOX.Banking Emails", "eddie/2/INBOX.Banking Emails"], "INBOX.Finance.Banking", "ChatGPT", Cancel);
        await tools.RemoveFolderAsync(null, "Banking Emails", "ChatGPT", Cancel);
        await tools.RenameFolderAsync(null, "INBOX.Finance.Banking", "Banking and Payments", "ChatGPT", Cancel);
        Assert.Equal(["1@fnb", "2@fnb"], server.MessageIds("INBOX.Finance.Banking and Payments"));
        Assert.DoesNotContain("INBOX.Banking Emails", server.FolderPaths());

        var run = Assert.Single(AssistantRuns.Group(AssistantLog.List(store), e => e.Who, e => e.At));
        Assert.Equal(5, run.Count);
        Assert.All(run, e => Assert.True(AssistantMailPutBack.Handles(e.Field)));

        var putBack = new AssistantMailPutBack(store, mail);
        foreach (var entry in run.OrderByDescending(e => e.At))
            Assert.Null(await putBack.ApplyAsync(entry, Cancel));

        Assert.Equal(["1@fnb", "2@fnb"], server.MessageIds("INBOX.Banking Emails"));
        Assert.Equal(["INBOX", "INBOX.Banking Emails", "INBOX.Trash"], server.FolderPaths());
        Assert.All(AssistantLog.List(store), e => Assert.True(e.PutBack));
        Assert.Equal("That has been put back already.", await putBack.ApplyAsync(AssistantLog.List(store)[0], Cancel));
    }

    [Fact]
    public async Task A_folder_made_with_mail_in_it_now_stays()
    {
        await using var server = new FakeImapServer("INBOX", "INBOX.Finance");
        server.Add("INBOX.Finance", "1@fnb");
        using var store = new LocalStore(Path.Combine(folder, "test.db"), new Vault(RandomNumberGenerator.GetBytes(32)));
        var account = new MailAccount { Id = "eddie", DisplayName = "Eddie", Address = "eddie@webignite.co.za", ImapHost = "127.0.0.1", ImapPort = server.Port, SmtpHost = "127.0.0.1" };
        store.SaveMailAccount(account);
        var secrets = new MemorySecretStore();
        secrets.Write(MailService.SecretName(account), "karoo");
        await using var mail = new MailService(store, secrets);
        var made = AssistantLog.Add(store, DateTimeOffset.UtcNow, "ChatGPT", "mail", "eddie", "Made the mail folder Finance in eddie@webignite.co.za",
            field: AssistantMailMoves.FolderMadeField, before: "INBOX.Finance");

        var problem = await new AssistantMailPutBack(store, mail).ApplyAsync(made, Cancel);

        Assert.Contains("still mail", problem);
        Assert.Contains("INBOX.Finance", server.FolderPaths());
        Assert.False(AssistantLog.List(store).Single().PutBack);
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(folder, recursive: true);
    }
}
