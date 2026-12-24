using System.Security.Cryptography;
using Webignite.Core.Clients;
using Webignite.Core.Mail;
using Webignite.Data;
using Webignite.Mail;

namespace Webignite.Tests;

/// <summary>Asking the mail servers about mail that isn't on this PC: what is asked, what comes back and what is remembered of it.</summary>
public sealed class MailAskTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 11, 20, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = new(2026, 11, 20);
    private readonly string folder = Directory.CreateTempSubdirectory("webignite-tests-").FullName;

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(folder, recursive: true);
    }

    private static MailSummary Mail(string id, string from, DateTimeOffset date, string subject = "Snagging dates", string? answers = null, string to = "sam@bosveld.example") => new()
    {
        AccountId = "sam", Folder = "INBOX", Uid = 1, MessageId = id, From = new MailPerson(null, from), To = [new MailPerson(null, to)], Date = date, Subject = subject, InReplyTo = answers,
    };

    // The rules

    [Fact]
    public void An_answer_found_on_the_server_ends_the_wait_and_other_mail_does_not()
    {
        var sent = Mail("ask@bosveld", "sam@bosveld.example", Now.AddDays(-6), "Could you confirm the snagging dates?", to: "daniel@karoo.example");
        IReadOnlyList<UnansweredMail> Waiting(WaitingSettings waiting) => Unanswered.Find([sent], [], ["sam@bosveld.example"], waiting, Now);
        Assert.Single(Waiting(new()));

        MailSummary[] no =
        [
            Mail("a", "daniel@karoo.example", Now.AddDays(-7), answers: "ask@bosveld"), // before it was asked
            Mail("b", "daniel@karoo.example", Now.AddDays(-2), "Something else"),
            Mail("c", "someone@karoo.example", Now.AddDays(-2), answers: "ask@bosveld"),
            Mail("d", "daniel@karoo.example", Now.AddDays(-2), "Automatic reply: Could you confirm the snagging dates?", "ask@bosveld"),
        ];
        var none = new WaitingSettings();
        Assert.Same(none, Unanswered.AnsweredBy(none, sent, no));

        var known = Unanswered.AnsweredBy(none, sent, [.. no, Mail("e", "Daniel@karoo.example", Now.AddDays(-1), "RE: Could you confirm the snagging dates?")]);
        Assert.Empty(Waiting(known));
        // Found again at the next look: nothing new to keep.
        Assert.Same(known, Unanswered.AnsweredBy(known, sent, [Mail("f", "daniel@karoo.example", Now, answers: "ask@bosveld")]));
    }

    private static Person Someone(string id, params string[] emails) => new() { Id = id, Name = id, KeepInTouchMonths = 3, Emails = [.. emails.Select(e => new ContactWay("Work", e))] };

    [Fact]
    public void People_due_are_asked_about_once_a_day_and_the_newest_day_is_kept()
    {
        var (thandi, pieter) = (Someone("thandi", "thandi@karoo.example"), Someone("pieter"));
        TouchDue[] due = [new(thandi, null), new(pieter, null)];
        // Nobody without an address can be asked about.
        Assert.Equal([thandi], MailAsks.ToAsk(due, [], Today));

        var seen = MailAsks.With([], "thandi", new DateOnly(2026, 11, 2), Today);
        Assert.Empty(MailAsks.ToAsk(due, seen, Today));
        Assert.Equal([thandi], MailAsks.ToAsk(due, seen, Today.AddDays(1)));
        Assert.Equal(new DateOnly(2026, 11, 2), Assert.Single(MailAsks.With(seen, "thandi", null, Today.AddDays(1))).Last);
        Assert.Equal(new DateOnly(2026, 11, 2), Assert.Single(MailAsks.With(seen, "thandi", new DateOnly(2026, 10, 1), Today)).Last);
        Assert.Equal(["pieter"], MailAsks.With(seen, "pieter", null, Today.AddDays(MailAsks.TouchDays + 1)).Select(s => s.PersonId));

        Assert.Equal(new DateOnly(2026, 11, 18), MailAsks.LastOf(thandi, [Mail("a", "thandi@karoo.example", Now.AddDays(-2)), Mail("b", "other@karoo.example", Now)], Today));
    }

    [Fact]
    public void A_client_is_asked_about_by_domain_and_by_addresses_at_a_shared_provider()
    {
        var karoo = new ClientMail(new Client { Id = "k", Name = "Karoo", Email = "accounts@karoo.example, karoobooks@gmail.com" });
        Assert.Equal(["karoo.example", "karoobooks@gmail.com"], MailAsks.Of(karoo).Order(StringComparer.Ordinal));
    }

    // The server

    private (LocalStore Store, MailService Mail, MailAccount Account) Open(int port)
    {
        var store = new LocalStore(Path.Combine(folder, "test.db"), new Vault(RandomNumberGenerator.GetBytes(32)));
        var account = new MailAccount { Id = "sam", DisplayName = "Sam", Address = "sam@bosveld.example", ImapHost = "127.0.0.1", ImapPort = port, SmtpHost = "127.0.0.1" };
        store.SaveMailAccount(account);
        var secrets = new MemorySecretStore();
        secrets.Write(MailService.SecretName(account), "bosveld");
        foreach (var (path, role) in new[] { ("INBOX", FolderRole.Inbox), ("INBOX.Sent", FolderRole.Sent), ("INBOX.Karoo", FolderRole.Other), ("INBOX.Trash", FolderRole.Trash), ("INBOX.Junk", FolderRole.Junk), ("INBOX.Gone", FolderRole.Other) })
            store.SaveMailFolder(new MailFolder { AccountId = "sam", Path = path, Name = path, Role = role });
        return (store, new MailService(store, secrets), account);
    }

    private static FakeImapServer Server()
    {
        var server = new FakeImapServer("INBOX", "INBOX.Sent", "INBOX.Karoo", "INBOX.Trash", "INBOX.Junk");
        server.Write("INBOX", "here", "thandi@karoo.example", "sam@bosveld.example", "On this PC", Now.AddDays(-1));
        server.Write("INBOX.Sent", "sent", "sam@bosveld.example", "thandi@karoo.example", "Quote", Now.AddDays(-30));
        server.Write("INBOX.Karoo", "old", "thandi@karoo.example", "sam@bosveld.example", "Old plans", Now.AddDays(-300));
        server.Write("INBOX.Karoo", "filed", "thandi@karoo.example", "sam@bosveld.example", "Re: Quote", Now.AddDays(-20), "sent");
        server.Write("INBOX.Karoo", "other", "pieter@veld.example", "sam@bosveld.example", "Nothing to do with it", Now.AddDays(-3));
        server.Write("INBOX.Trash", "deleted", "thandi@karoo.example", "sam@bosveld.example", "Re: Quote", Now.AddDays(-5), "sent");
        server.Write("INBOX.Junk", "junk", "thandi@karoo.example", "sam@bosveld.example", "Win", Now.AddDays(-2));
        return server;
    }

    [Fact]
    public async Task For_a_page_the_server_gives_mail_not_kept_here_newest_first_and_none_from_trash()
    {
        await using var server = Server();
        var (store, mail, account) = Open(server.Port);
        using (store)
        await using (mail)
        {
            store.SaveMailSummaries([Mail("here", "thandi@karoo.example", Now.AddDays(-1))]);
            var found = Assert.Single(await mail.AskAsync(account, [new MailAsk(["karoo.example"], null, false, 12)], toShow: true, Cancel));
            Assert.Equal(["filed", "sent", "old"], found.Select(m => m.MessageId));
            Assert.Equal(("INBOX.Karoo", "Re: Quote", "thandi@karoo.example", "sent"), (found[0].Folder, found[0].Subject, found[0].From!.Address, found[0].InReplyTo));
            // Only shown, never kept: the next check would take it for mail of its own.
            Assert.Single(store.ListMailSummaries("sam", "INBOX", 10));
            Assert.Empty(store.ListMailSummaries("sam", "INBOX.Karoo", 10));
        }
    }

    [Fact]
    public async Task Several_questions_go_in_one_pass_and_each_gets_its_own_answer_trash_too()
    {
        await using var server = Server();
        var (store, mail, account) = Open(server.Port);
        using (store)
        await using (mail)
        {
            var found = await mail.AskAsync(account,
            [
                new MailAsk(["thandi@karoo.example"], new(2026, 10, 21), FromOnly: true, 20),
                new MailAsk([], null, false, 5),
                new MailAsk(["pieter@veld.example"], null, false, 5),
            ], toShow: false, Cancel);
            Assert.Equal(["here", "deleted", "filed"], found[0].Select(m => m.MessageId));
            Assert.Empty(found[1]);
            Assert.Equal(["other"], found[2].Select(m => m.MessageId));
            Assert.DoesNotContain(server.Searched, s => s.StartsWith("INBOX.Junk", StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task Leaving_the_page_stops_the_asking_and_the_mailbox_still_works()
    {
        await using var server = Server();
        var (store, mail, account) = Open(server.Port);
        using (store)
        await using (mail)
        {
            using var left = new CancellationTokenSource();
            await left.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => mail.AskAsync(account, [new MailAsk(["karoo.example"], null, false, 12)], true, left.Token));
            Assert.Empty(server.Searched);
            Assert.Equal(4, (await mail.AskAsync(account, [new MailAsk(["karoo.example"], null, false, 12)], true, Cancel))[0].Count);
        }
    }
}
