using System.Security.Cryptography;
using Webignite.Core.Mail;
using Webignite.Data;
using Webignite.Mail;

namespace Webignite.Tests;

/// <summary>
/// What the review of the phone's mail found in the mail engine the phone and the PC share, against a mail server on
/// this PC: the folder list read again by itself, Gmail's All Mail as its Archive, and a connection gone quiet.
/// </summary>
public sealed class MailPhoneReviewTests : IAsyncDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("webignite-mail-phone").FullName;
    private readonly List<IAsyncDisposable> open = [];
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private static readonly MailAccount Eddie = new()
    {
        Id = "eddie", DisplayName = "Eddie", Address = "eddie@webignite.co.za", ImapHost = "127.0.0.1", SmtpHost = "127.0.0.1", SmtpPort = 1,
    };

    public async ValueTask DisposeAsync()
    {
        foreach (var one in Enumerable.Reverse(open))
            await one.DisposeAsync();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(folder, recursive: true);
    }

    private (MailService Mail, LocalStore Store, MailAccount Account) Mailbox(FakeImapServer server, int answerWithin = 60_000)
    {
        open.Add(server);
        var store = new LocalStore(Path.Combine(folder, Guid.NewGuid().ToString("N") + ".db"), new Vault(RandomNumberGenerator.GetBytes(32)));
        var account = store.SaveMailAccount(Eddie with { ImapPort = server.Port });
        var secrets = new MemorySecretStore();
        secrets.Write(MailService.SecretName(account), "karoo");
        var mail = new MailService(store, secrets) { AnswerWithin = answerWithin };
        open.Add(new Closing(store));
        open.Add(mail);
        return (mail, store, account);
    }

    private sealed class Closing(LocalStore store) : IAsyncDisposable
    {
        public ValueTask DisposeAsync()
        {
            store.Dispose();
            return ValueTask.CompletedTask;
        }
    }

    [Fact]
    public async Task The_folder_list_is_read_again_without_fetching_mail_and_says_what_is_unread_where()
    {
        var server = new FakeImapServer("INBOX", "INBOX.Sent", "INBOX.Clients");
        var (mail, store, account) = Mailbox(server);
        await mail.SyncAccountAsync(account, Cancel);
        Assert.Equal(["INBOX", "INBOX.Clients", "INBOX.Sent"], store.ListMailFolders(account.Id).Select(f => f.Path).Order());

        // Since then: Trash and Junk were made by another mail program, Clients was removed, and mail was filed in a
        // folder that is never opened here.
        server.AddFolder("INBOX.Trash");
        server.AddFolder("INBOX.Junk");
        server.AddFolder("INBOX.Banking");
        await mail.DeleteFolderAsync(account, "INBOX.Clients", Cancel);
        var filed = new[] { server.Add("INBOX.Banking", "statement-1"), server.Add("INBOX.Banking", "statement-2"), server.Add("INBOX.Banking", "statement-3") };
        server.Unread.UnionWith(filed[..2]);
        store.KeepOnlyMailFolders(account.Id, ["INBOX", "INBOX.Sent", "INBOX.Clients"]);

        await mail.SyncFoldersAsync(account, counts: true, Cancel);

        var folders = store.ListMailFolders(account.Id).ToDictionary(f => f.Path);
        Assert.Equal(["INBOX", "INBOX.Banking", "INBOX.Junk", "INBOX.Sent", "INBOX.Trash"], folders.Keys.Order());
        Assert.Equal((FolderRole.Trash, FolderRole.Junk), (folders["INBOX.Trash"].Role, folders["INBOX.Junk"].Role));
        Assert.Equal((3, 2), (folders["INBOX.Banking"].Total, folders["INBOX.Banking"].Unread));
        // None of its mail was fetched for that.
        Assert.Empty(store.ListMailSummaries(account.Id, "INBOX.Banking"));

        // Read without the counts (the look every quarter of an hour), what was counted before stays.
        server.Unread.Clear();
        await mail.SyncFoldersAsync(account, cancel: Cancel);
        Assert.Equal(2, store.ListMailFolders(account.Id).Single(f => f.Path == "INBOX.Banking").Unread);
    }

    [Fact]
    public async Task Gmails_All_Mail_is_where_archived_mail_goes_rather_than_a_new_label()
    {
        var server = new FakeImapServer("INBOX", "INBOX.All Mail", "INBOX.Sent Mail") { IsGmail = true, Says = { ["INBOX.All Mail"] = "\\All", ["INBOX.Sent Mail"] = "\\Sent" } };
        var (mail, store, account) = Mailbox(server);
        server.Add("INBOX", "newsletter");
        await mail.SyncAccountAsync(account, Cancel);

        var all = store.ListMailFolders(account.Id).Single(f => f.Path == "INBOX.All Mail");
        Assert.Equal((FolderRole.Archive, "All Mail"), (all.Role, all.Name));
        Assert.Equal(all.Path, FolderNames.Archive(store.ListMailFolders(account.Id))!.Path);

        await mail.ArchiveAsync(account, store.ListMailSummaries(account.Id, "INBOX"), Cancel);
        Assert.Equal(["newsletter"], server.MessageIds("INBOX.All Mail"));
        Assert.Empty(server.MessageIds("INBOX"));
        Assert.DoesNotContain("INBOX.Archive", server.FolderPaths());
    }

    [Fact]
    public async Task Another_servers_folder_of_everything_is_left_alone_and_archive_makes_its_own_folder()
    {
        // Not Google's: a folder marked as holding everything is often one nothing can be moved into.
        var server = new FakeImapServer("INBOX", "INBOX.Everything") { Says = { ["INBOX.Everything"] = "\\All" } };
        var (mail, store, account) = Mailbox(server);
        server.Add("INBOX", "newsletter");
        await mail.SyncAccountAsync(account, Cancel);
        Assert.Equal(FolderRole.Other, store.ListMailFolders(account.Id).Single(f => f.Path == "INBOX.Everything").Role);

        await mail.ArchiveAsync(account, store.ListMailSummaries(account.Id, "INBOX"), Cancel);
        Assert.Equal(["newsletter"], server.MessageIds("INBOX.Archive"));
    }

    [Fact]
    public void All_Mail_is_the_archive_only_where_the_mailbox_has_none_of_its_own()
    {
        (string, char, FolderRole?)[] gmail = [("INBOX", '/', null), ("[Gmail]/All Mail", '/', null), ("[Gmail]/Sent Mail", '/', FolderRole.Sent), ("Clients", '/', null)];
        Assert.Equal(FolderRole.Archive, MailFolders.Roles(gmail, "[Gmail]/All Mail")["[Gmail]/All Mail"]);
        Assert.Equal(FolderRole.Other, MailFolders.Roles(gmail)["[Gmail]/All Mail"]);
        // The Archive Ignis made under Inbox before it knew of All Mail goes on being the one that is used.
        var before = MailFolders.Roles([.. gmail, ("INBOX/Archive", '/', null)], "[Gmail]/All Mail");
        Assert.Equal((FolderRole.Archive, FolderRole.Other), (before["INBOX/Archive"], before["[Gmail]/All Mail"]));
    }

    [Fact]
    public void A_connection_gone_quiet_is_tried_once_more_only_for_work_that_can_be_done_twice()
    {
        var quiet = new TimeoutException();
        Assert.True(MailRetry.TryAgain(0, jobStarted: true, repeatable: true, quiet, reused: true));
        // Saving a copy may have landed before the line went quiet, and a second try could leave two.
        Assert.False(MailRetry.TryAgain(0, jobStarted: true, repeatable: false, quiet, reused: true));
        Assert.False(MailRetry.TryAgain(0, jobStarted: false, repeatable: false, quiet, reused: true));
        // A server that doesn't answer a fresh connection isn't waited for twice, and nothing is tried a third time.
        Assert.False(MailRetry.TryAgain(0, jobStarted: true, repeatable: true, quiet, reused: false));
        Assert.False(MailRetry.TryAgain(0, jobStarted: true, repeatable: true, quiet));
        Assert.False(MailRetry.TryAgain(1, jobStarted: true, repeatable: true, quiet, reused: true));
    }

    [Fact]
    public async Task A_check_for_mail_on_a_connection_the_network_forgot_goes_through_on_a_new_one()
    {
        var server = new FakeImapServer("INBOX", "INBOX.Drafts");
        var (mail, store, account) = Mailbox(server, answerWithin: 700);
        store.SaveMailFolder(new MailFolder { AccountId = account.Id, Path = "INBOX.Drafts", Name = "Drafts", Role = FolderRole.Drafts });
        server.Add("INBOX", "first");
        await mail.SyncFolderAsync(account, "INBOX", cancel: Cancel);
        Assert.Single(store.ListMailSummaries(account.Id, "INBOX"));

        // The connection is still open on both sides, but nothing sent on it is answered any more.
        server.GoQuiet();
        server.Add("INBOX", "second");
        await mail.SyncFolderAsync(account, "INBOX", cancel: Cancel);
        Assert.Equal(2, store.ListMailSummaries(account.Id, "INBOX").Count);

        // Keeping a draft is never tried twice by itself: it says the server didn't answer, and nothing is there twice.
        server.GoQuiet();
        var draft = new MimeKit.MimeMessage { Subject = "Quote", Body = new MimeKit.TextPart("plain") { Text = "Here it is." }, MessageId = "draft@webignite.co.za" };
        var failed = await Assert.ThrowsAsync<MailException>(() => mail.SaveDraftAsync(account, draft, cancel: Cancel));
        Assert.Contains("didn't answer", failed.Message, StringComparison.Ordinal);
        Assert.Empty(server.MessageIds("INBOX.Drafts"));
    }

    [Fact]
    public void Unread_counts_move_by_what_was_read_and_filed_and_never_go_under_nought()
    {
        static MailSummary Mail(string folder, uint uid, bool seen) => new() { AccountId = "eddie", Folder = folder, Uid = uid, Seen = seen };
        MailFolder[] folders =
        [
            new() { AccountId = "eddie", Path = "INBOX", Name = "Inbox", Role = FolderRole.Inbox, Unread = 3, Total = 9 },
            new() { AccountId = "eddie", Path = "INBOX.Archive", Name = "Archive", Role = FolderRole.Archive },
            new() { AccountId = "eddie", Path = "INBOX.Clients", Name = "Clients", Unread = 1 },
        ];

        // Two unread mails and one read one are marked read: two fewer, and the rest of the folder's record stays.
        var read = MailFolders.Recounted(folders, MailFolders.ReadChange([Mail("INBOX", 1, false), Mail("INBOX", 2, false), Mail("INBOX", 3, true)], read: true));
        Assert.Equal(("INBOX", 1, 9), (Assert.Single(read).Path, read[0].Unread, read[0].Total));
        // Marked unread again, one more; a mail already unread changes nothing.
        Assert.Equal(4, Assert.Single(MailFolders.Recounted(folders, MailFolders.ReadChange([Mail("INBOX", 3, true), Mail("INBOX", 1, false)], read: false))).Unread);

        // An unread mail and a read one are archived: the unread one counts where it is now.
        MailSummary[] left = [Mail("INBOX", 1, false), Mail("INBOX", 3, true)];
        var moved = MailFolders.Recounted(folders, MailFolders.MoveChange(left, MailMoves.Moved(left, "INBOX.Archive", new Dictionary<(string, uint), uint> { [("INBOX", 1)] = 70, [("INBOX", 3)] = 71 })));
        Assert.Equal([("INBOX", 2), ("INBOX.Archive", 1)], moved.Select(f => (f.Path, f.Unread)));
        // The server didn't say where it put it: it is still off the folder it left.
        Assert.Equal([("INBOX", 2)], MailFolders.Recounted(folders, MailFolders.MoveChange(left, [])).Select(f => (f.Path, f.Unread)));

        // Never under nought, and a folder that comes out the same isn't given back.
        Assert.Equal(0, Assert.Single(MailFolders.Recounted(folders, [("INBOX.Clients", -5)])).Unread);
        Assert.Empty(MailFolders.Recounted(folders, [("INBOX.Archive", -1), ("INBOX.Gone", 2)]));
    }
}
