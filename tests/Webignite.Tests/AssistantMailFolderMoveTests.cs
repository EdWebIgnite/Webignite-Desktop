using System.Security.Cryptography;
using Webignite.Core.Mail;
using Webignite.Data;
using Webignite.Mail;

namespace Webignite.Tests;

/// <summary>
/// Claude and ChatGPT moving a folder Eddie made into another (move_mail_folder): the folder goes with its mail and
/// the folders inside it, in one step on the server, instead of making a new folder, moving the mail and removing the old.
/// </summary>
public sealed class AssistantMailFolderMoveTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("webignite-").FullName;
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private static MailFolder Folder(string path, FolderRole role = FolderRole.Other) =>
        new() { AccountId = "eddie", Path = path, Name = path[(path.LastIndexOf('.') + 1)..], Role = role };

    private static readonly MailFolder[] Folders =
    [
        Folder("INBOX", FolderRole.Inbox), Folder("INBOX.Trash", FolderRole.Trash), Folder("INBOX.Sent", FolderRole.Sent),
        Folder("INBOX.Banking"), Folder("INBOX.Banking.Old"), Folder("INBOX.Finance"), Folder("INBOX.Finance.Old"),
    ];

    [Theory]
    [InlineData("INBOX.Banking", "INBOX.Finance", "INBOX.Finance.Banking")]
    [InlineData("INBOX.Finance.Banking", "INBOX", "INBOX.Banking")]
    [InlineData("Clients/Karoo", "Archive", "Archive/Karoo")]
    [InlineData("Clients/Karoo", "", "Karoo")]
    public void A_moved_folder_keeps_its_name_and_the_servers_separator(string path, string into, string now) =>
        Assert.Equal(now, FolderNames.MovedInto(path, into));

    [Theory]
    [InlineData("INBOX.Banking", "INBOX.Finance", null)]
    [InlineData("INBOX.Banking", "INBOX", null)]
    [InlineData("INBOX.Banking", "INBOX.Banking", "can't go inside itself")]
    [InlineData("INBOX.Banking", "INBOX.Banking.Old", "can't go inside itself")]
    [InlineData("INBOX.Banking", "INBOX.Trash", "Folders don't go inside Trash")]
    [InlineData("INBOX.Banking", "INBOX.Sent", "Folders don't go inside Sent")]
    [InlineData("INBOX.Banking.Old", "INBOX.Finance", "Finance already has a folder called Old")]
    public void Where_a_folder_can_go(string moving, string into, string? problem)
    {
        var said = AssistantMailMoves.CheckFolderMove(Folders.Single(f => f.Path == moving), Folders.Single(f => f.Path == into), Folders);
        if (problem is null)
            Assert.Null(said);
        else
            Assert.Contains(problem, said);
    }

    [Fact]
    public void What_is_kept_takes_the_folder_back_where_it_was()
    {
        Assert.Equal(("INBOX.Finance.Banking", "INBOX"), AssistantMailMoves.FolderBack(AssistantMailMoves.KeepFolder("INBOX.Finance.Banking", "INBOX")));
        Assert.Null(AssistantMailMoves.FolderBack("not json"));
        Assert.Null(AssistantMailMoves.FolderBack(null));
    }

    [Fact]
    public async Task A_folder_moves_with_its_mail_and_folders_and_its_rules_follow_then_goes_back()
    {
        await using var server = new FakeImapServer("INBOX", "INBOX.Trash", "INBOX.Banking", "INBOX.Banking.Old", "INBOX.Finance");
        server.Add("INBOX.Banking", "1@fnb");
        server.Add("INBOX.Banking.Old", "2@fnb");
        var (store, tools, mail, account) = Open(server.Port);
        using (store)
        await using (mail)
        {
            await mail.SyncAccountAsync(account, Cancel);
            tools.CreateRule("eddie@webignite.co.za", "domain", "fnb.co.za", "INBOX.Banking.Old", null, false, false, "Claude");

            var moved = await tools.MoveFolderAsync(null, "Banking", "Finance", "ChatGPT", Cancel);

            Assert.Equal(("INBOX", "INBOX.Finance.Banking", 1), (moved.From, moved.Path, moved.RulesFollowed));
            Assert.Equal(["1@fnb"], server.MessageIds("INBOX.Finance.Banking"));
            Assert.Equal(["2@fnb"], server.MessageIds("INBOX.Finance.Banking.Old"));
            Assert.DoesNotContain("INBOX.Banking", server.FolderPaths());
            Assert.Contains("INBOX.Finance.Banking.Old", store.ListMailFolders("eddie").Select(f => f.Path));
            Assert.Equal("INBOX.Finance.Banking.Old", store.GetSetting<MailRuleSettings>(MailRuleSettings.SettingName)!.Rules.Single().MoveTo);
            var logged = AssistantLog.List(store).First();
            Assert.Equal(AssistantMailMoves.FolderMovedField, logged.Field);
            Assert.Equal("Moved the mail folder Banking into Finance in eddie@webignite.co.za", logged.What);

            var back = AssistantMailMoves.FolderBack(logged.Before)!.Value;
            Assert.Equal("INBOX.Banking", await mail.MoveFolderAsync(account, back.Path, back.Into, Cancel));
            Assert.Equal(["2@fnb"], server.MessageIds("INBOX.Banking.Old"));
        }
    }

    [Fact]
    public async Task Only_a_folder_eddie_made_moves_and_only_somewhere_it_can_go()
    {
        var (store, tools, mail, _) = Open(1);
        using (store)
        await using (mail)
        {
            foreach (var f in Folders)
                store.SaveMailFolder(f);
            Assert.Contains("can't be moved", (await Assert.ThrowsAsync<AssistantException>(() => tools.MoveFolderAsync(null, "Trash", "Finance", "Claude", Cancel))).Message);
            Assert.Contains("don't go inside Trash", (await Assert.ThrowsAsync<AssistantException>(() => tools.MoveFolderAsync(null, "Banking", "Trash", "Claude", Cancel))).Message);
            Assert.Contains("inside itself", (await Assert.ThrowsAsync<AssistantException>(() => tools.MoveFolderAsync(null, "Banking", "INBOX.Banking.Old", "Claude", Cancel))).Message);
            Assert.Contains("Say which folder", (await Assert.ThrowsAsync<AssistantException>(() => tools.MoveFolderAsync(null, "Banking", " ", "Claude", Cancel))).Message);
            // Already there: nothing to do, nothing listed.
            Assert.Equal("INBOX.Banking", (await tools.MoveFolderAsync(null, "Banking", "Inbox", "Claude", Cancel)).Path);
            Assert.Empty(AssistantLog.List(store));
        }
    }

    private (LocalStore Store, AssistantTools Tools, MailService Mail, MailAccount Account) Open(int port)
    {
        var store = new LocalStore(Path.Combine(folder, "test.db"), new Vault(RandomNumberGenerator.GetBytes(32)));
        var account = new MailAccount
        {
            Id = "eddie", DisplayName = "Eddie", Address = "eddie@webignite.co.za",
            ImapHost = "127.0.0.1", ImapPort = port, SmtpHost = "127.0.0.1", AssistantsMayRead = true,
        };
        store.SaveMailAccount(account);
        var secrets = new MemorySecretStore();
        secrets.Write(MailService.SecretName(account), "karoo");
        var mail = new MailService(store, secrets);
        return (store, new AssistantTools(store, mail), mail, account);
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(folder, recursive: true);
    }
}
