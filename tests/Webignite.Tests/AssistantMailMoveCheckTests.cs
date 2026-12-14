using System.Security.Cryptography;
using Webignite.Core.Mail;
using Webignite.Data;
using Webignite.Mail;

namespace Webignite.Tests;

/// <summary>
/// Mail Claude or ChatGPT moves is checked on the mail server afterwards: in the folder it went to, and gone from the
/// one it came from. They are told plainly when it isn't, so no folder is removed with mail still unaccounted for.
/// </summary>
public sealed class AssistantMailMoveCheckTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("webignite-").FullName;
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(2, 2, 0, "all 2 are in Banking and gone from where they were")]
    [InlineData(1, 1, 0, "it is in Banking and gone from where it was")]
    [InlineData(2, 2, 2, "2 of 2 are in Banking. 2 are still in the folder they came from too, so don't remove that folder.")]
    [InlineData(3, 1, 0, "1 of 3 are in Banking. 2 couldn't be found in either folder")]
    public void What_the_server_found_is_said_plainly(int asked, int landed, int stillThere, string said)
    {
        Assert.Contains(said, AssistantMailMoves.Checked(new MoveCheck(asked, landed, stillThere), "Banking"));
        Assert.Equal(landed == asked && stillThere == 0, AssistantMailMoves.AllLanded(new MoveCheck(asked, landed, stillThere)));
    }

    [Fact]
    public void A_check_that_couldnt_be_made_is_never_taken_for_a_yes()
    {
        Assert.Contains("Search Banking before removing", AssistantMailMoves.Checked(null, "Banking"));
        Assert.False(AssistantMailMoves.AllLanded(null));
    }

    [Fact]
    public async Task Mail_moved_is_found_in_its_new_folder_on_the_server_and_shown_there()
    {
        await using var server = new FakeImapServer("INBOX", "INBOX.Banking");
        server.Add("INBOX", "41@fnb", 41);
        server.Add("INBOX", "42@fnb", 42);
        var (store, tools, mail) = Open(server.Port);
        using (store)
        await using (mail)
        {
            var filed = await tools.MoveAsync(["eddie/41/INBOX", "eddie/42/INBOX"], "Banking", "ChatGPT", Cancel);

            Assert.Equal(2, filed.Moved);
            Assert.Contains("all 2 are in Banking and gone from where they were", filed.Checked);
            Assert.Equal(["41@fnb", "42@fnb"], server.MessageIds("INBOX.Banking"));
            Assert.Empty(server.MessageIds("INBOX"));
            // Shown in Banking on the PC straight away, so search_mail finds it there.
            Assert.Equal(["41@fnb", "42@fnb"], store.ListMailSummaries("eddie", "INBOX.Banking", 10).Select(m => m.MessageId).Order());
            Assert.Empty(store.ListMailSummaries("eddie", "INBOX", 10));
        }
    }

    [Fact]
    public async Task Mail_the_server_left_behind_is_said_so_the_folder_stays()
    {
        await using var server = new FakeImapServer("INBOX", "INBOX.Banking") { MoveLeavesMail = true };
        server.Add("INBOX", "41@fnb", 41);
        var (store, tools, mail) = Open(server.Port);
        using (store)
        await using (mail)
        {
            var filed = await tools.MoveAsync(["eddie/41/INBOX"], "Banking", "Claude", Cancel);

            Assert.Contains("1 is still in the folder it came from too, so don't remove that folder", filed.Checked);
        }
    }

    private (LocalStore Store, AssistantTools Tools, MailService Mail) Open(int port)
    {
        var store = new LocalStore(Path.Combine(folder, "test.db"), new Vault(RandomNumberGenerator.GetBytes(32)));
        var account = new MailAccount
        {
            Id = "eddie", DisplayName = "Eddie", Address = "eddie@webignite.co.za",
            ImapHost = "127.0.0.1", ImapPort = port, SmtpHost = "127.0.0.1", AssistantsMayRead = true,
        };
        store.SaveMailAccount(account);
        var synced = DateTimeOffset.UtcNow;
        store.SaveMailFolder(new MailFolder { AccountId = "eddie", Path = "INBOX", Name = "Inbox", Role = FolderRole.Inbox, UidValidity = 1, Synced = synced });
        store.SaveMailFolder(new MailFolder { AccountId = "eddie", Path = "INBOX.Banking", Name = "Banking", Role = FolderRole.Other, UidValidity = 1, Synced = synced });
        store.SaveMailSummaries(
        [
            new MailSummary { AccountId = "eddie", Folder = "INBOX", Uid = 41, MessageId = "41@fnb", Date = DateTimeOffset.Now, Subject = "Statement" },
            new MailSummary { AccountId = "eddie", Folder = "INBOX", Uid = 42, MessageId = "42@fnb", Date = DateTimeOffset.Now, Subject = "Payment" },
        ]);
        var secrets = new MemorySecretStore();
        secrets.Write(MailService.SecretName(account), "karoo");
        var mail = new MailService(store, secrets);
        return (store, new AssistantTools(store, mail), mail);
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(folder, recursive: true);
    }
}
