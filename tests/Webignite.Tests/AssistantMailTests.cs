using System.Security.Cryptography;
using MimeKit;
using Webignite.Core.Mail;
using Webignite.Data;
using Webignite.Mail;

namespace Webignite.Tests;

public sealed class AssistantMailTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("webignite-").FullName;
    private readonly LocalStore store;
    private readonly AssistantTools tools;

    private static readonly MailAccount Work = new()
    {
        Id = "work", DisplayName = "Eddie", Address = "eddie@webignite.co.za",
        ImapHost = "mail.webignite.co.za", SmtpHost = "smtp.webignite.co.za", Signature = "Eddie\nWebignite",
    };

    private static readonly MailAccount Accounts = Work with
    {
        Id = "accounts", DisplayName = "Webignite Accounts", Address = "accounts@webignite.co.za", Signature = null,
    };

    public AssistantMailTests()
    {
        store = new LocalStore(Path.Combine(folder, "test.db"), new Vault(RandomNumberGenerator.GetBytes(32)));
        // No password is saved, so nothing here can reach a mail server.
        tools = new AssistantTools(store, new MailService(store, new MemorySecretStore()));
    }

    [Theory]
    [InlineData("work/44/INBOX", "work", 44u, "INBOX")]
    [InlineData("work/7/INBOX/Clients/Karoo", "work", 7u, "INBOX/Clients/Karoo")]
    public void Mail_ids_round_trip(string id, string account, uint uid, string path)
    {
        Assert.Equal((account, uid, path), AssistantMail.ParseId(id));
        Assert.Equal(id, AssistantMail.Id(new MailSummary { AccountId = account, Folder = path, Uid = uid }));
    }

    [Theory]
    [InlineData("")]
    [InlineData("work/x/INBOX")]
    [InlineData("work/4")]
    public void Bad_ids_are_refused(string id) => Assert.Null(AssistantMail.ParseId(id));

    [Fact]
    public void Mailboxes_are_found_by_address_short_name_or_name()
    {
        MailAccount[] both = [Work, Accounts];
        Assert.Equal(Accounts, AssistantMail.FindMailbox(both, "accounts@webignite.co.za"));
        Assert.Equal(Accounts, AssistantMail.FindMailbox(both, "accounts"));
        Assert.Equal(Accounts, AssistantMail.FindMailbox(both, "Webignite Accounts"));
        Assert.Null(AssistantMail.FindMailbox(both, "info"));
    }

    [Fact]
    public async Task Assistants_only_see_shared_mailboxes()
    {
        Seed();
        store.SaveMailAccount(Accounts with { AssistantsMayRead = false });

        Assert.Equal(["eddie@webignite.co.za"], tools.ListMailboxes().Select(m => m.Address));
        var all = await tools.SearchAsync(null, null, null, false, 20, cancel: TestContext.Current.CancellationToken);
        Assert.All(all.Mail, m => Assert.Equal("eddie@webignite.co.za", m.Mailbox));
        await Assert.ThrowsAsync<AssistantException>(() => tools.ReadAsync("accounts/1/INBOX", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Search_uses_the_copy_on_this_PC_when_the_server_cannot_be_reached()
    {
        Seed();
        var result = await tools.SearchAsync("karoo", null, null, unreadOnly: false, limit: 10, cancel: TestContext.Current.CancellationToken);
        var found = Assert.Single(result.Mail);
        Assert.Equal("Proof of payment INV-0107", found.Subject);
        Assert.Equal("accounts@webignite.co.za", found.Mailbox);
        Assert.Contains("copy on the user's PC", result.Note);

        var unread = await tools.SearchAsync(null, "eddie", null, unreadOnly: true, limit: 10, cancel: TestContext.Current.CancellationToken);
        Assert.Equal(["Booking page"], unread.Mail.Select(m => m.Subject));
    }

    [Fact]
    public async Task Search_by_client_finds_mail_with_their_domain()
    {
        Seed();
        store.SaveClient(new Webignite.Core.Clients.Client { Id = "c", Name = "Fynbos Physio", Website = "fynbosphysio.co.za" });
        var result = await tools.SearchAsync(null, null, null, false, 20, client: "fynbos", cancel: TestContext.Current.CancellationToken);
        Assert.Equal(["Booking page"], result.Mail.Select(m => m.Subject));
        // X101: by the name they trade under as well.
        store.SaveClient(new Webignite.Core.Clients.Client { Id = "c", Name = "Amahle Dlamini", Company = "Fynbos Physio", Website = "fynbosphysio.co.za" });
        result = await tools.SearchAsync(null, null, null, false, 20, client: "fynbos", cancel: TestContext.Current.CancellationToken);
        Assert.Equal(["Booking page"], result.Mail.Select(m => m.Subject));
        var none = await tools.SearchAsync(null, null, null, false, 20, client: "Nobody", cancel: TestContext.Current.CancellationToken);
        Assert.Empty(none.Mail);
        Assert.Contains("No client called", none.Note);
    }

    [Fact]
    public async Task Reading_gives_plain_text_and_the_warning()
    {
        Seed();
        var mail = await tools.ReadAsync("work/41/INBOX", TestContext.Current.CancellationToken);
        Assert.Equal(AssistantMail.Warning, mail.Warning);
        Assert.Contains("It just spins.", mail.Text);
        Assert.DoesNotContain("<p>", mail.Text);
        Assert.Equal("Lerato <lerato@fynbosphysio.co.za>", mail.From);
    }

    [Fact]
    public async Task A_reply_draft_is_addressed_threaded_and_signed()
    {
        Seed();
        var (account, draft) = await tools.BuildDraftAsync(null, "work/41/INBOX", false, null, null, null, "Hi Lerato,\n\nLooking at it now.",
            TestContext.Current.CancellationToken);
        Assert.Equal("work", account.Id);
        Assert.Equal(["lerato@fynbosphysio.co.za"], draft.To.Select(p => p.Address));
        Assert.Equal("Re: Booking page", draft.Subject);
        Assert.Equal("booking@fynbosphysio.co.za", draft.InReplyTo);
        Assert.EndsWith("Looking at it now.\n\nEddie\nWebignite", draft.Body);
    }

    [Fact]
    public async Task A_new_draft_needs_a_mailbox_when_several_are_shared_and_valid_addresses()
    {
        Seed();
        var cancel = TestContext.Current.CancellationToken;
        var problem = await Assert.ThrowsAsync<AssistantException>(() => tools.BuildDraftAsync(null, null, false, ["a@b.co.za"], null, "Hi", "Text", cancel));
        Assert.Contains("accounts@webignite.co.za", problem.Message);
        await Assert.ThrowsAsync<AssistantException>(() => tools.BuildDraftAsync("accounts", null, false, ["nope"], null, "Hi", "Text", cancel));
        await Assert.ThrowsAsync<AssistantException>(() => tools.BuildDraftAsync("accounts", null, false, null, null, "Hi", "  ", cancel));

        var (account, draft) = await tools.BuildDraftAsync("accounts", null, false, ["Thandi <thandi@karoocoffee.co.za>"], null, "Statement", "Hi Thandi", cancel);
        Assert.Equal("accounts", account.Id);
        Assert.Equal("Hi Thandi", draft.Body);
    }

    [Fact]
    public void Drafts_saved_by_an_assistant_say_who_wrote_them()
    {
        var message = MailComposer.Build(new OutgoingMail { AccountId = "work", Body = "Hi" }, Work);
        message.Headers.Add(MailComposer.DraftedByHeader, "ChatGPT");
        Assert.Equal("ChatGPT", MailReader.Read(MailComposer.ToBytes(message), false).DraftedBy);
    }

    [Fact]
    public void Claude_settings_keep_everything_else_and_gain_the_connector()
    {
        var existing = """
            {
              // Claude adds comments sometimes
              "mcpServers": { "files": { "command": "npx", "args": ["files"] } },
              "theme": "dark",
            }
            """;
        var updated = ClaudeDesktopConfig.WithConnector(existing, @"C:\Webignite\Webignite.Connector.exe");
        var json = System.Text.Json.Nodes.JsonNode.Parse(updated)!;
        Assert.Equal("dark", json["theme"]!.GetValue<string>());
        Assert.Equal("npx", json["mcpServers"]!["files"]!["command"]!.GetValue<string>());
        Assert.True(ClaudeDesktopConfig.HasConnector(updated, @"C:\Webignite\Webignite.Connector.exe"));
        Assert.False(ClaudeDesktopConfig.HasConnector(updated, @"D:\Other\Webignite.Connector.exe"));

        Assert.True(ClaudeDesktopConfig.HasConnector(ClaudeDesktopConfig.WithConnector(null, "x.exe"), "x.exe"));
        Assert.Throws<FormatException>(() => ClaudeDesktopConfig.WithConnector("{ not json", "x.exe"));
    }

    // Folders as the disk would list them, so the rule is tested without touching it.
    private static Func<string, string, IEnumerable<string>> Disk(params string[] folders) => (parent, pattern) =>
        folders.Where(f => Path.GetDirectoryName(f) == parent
            && System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(pattern, Path.GetFileName(f)));

    [Fact]
    public void Claude_desktop_settings_are_looked_for_in_the_classic_packaged_and_store_folders()
    {
        var roaming = Path.Combine("C:", "Roaming");
        var local = Path.Combine("C:", "Local");
        // The install from claude.ai keeps its settings under Claude-Data, one folder per install.
        var disk = Disk(
            Path.Combine(local, "Claude-Data", "claude_pzs8sxrjxfjjc"),
            Path.Combine(local, "Packages", "Claude_pzs8sxrjxfjjc"),
            Path.Combine(local, "Packages", "Microsoft.Something_123"));

        Assert.Equal(
        [
            Path.Combine(roaming, "Claude", "claude_desktop_config.json"),
            Path.Combine(local, "Claude-Data", "claude_pzs8sxrjxfjjc", "claude_desktop_config.json"),
            Path.Combine(local, "Packages", "Claude_pzs8sxrjxfjjc", "LocalCache", "Roaming", "Claude", "claude_desktop_config.json"),
        ], ClaudeDesktopConfig.Paths(roaming, local, disk));
    }

    [Fact]
    public void Claude_desktop_settings_paths_skip_folders_that_are_not_there()
    {
        Assert.Equal([Path.Combine("C:", "Roaming", "Claude", "claude_desktop_config.json")],
            ClaudeDesktopConfig.Paths(Path.Combine("C:", "Roaming"), Path.Combine("C:", "Local"), Disk()));
        Assert.Empty(ClaudeDesktopConfig.Paths("", null, Disk()));
    }

    [Fact]
    public void Client_mail_matches_their_addresses_and_their_own_domain_only()
    {
        var physio = new ClientMail(new Webignite.Core.Clients.Client
        {
            Id = "c", Name = "Fynbos Physio", Email = "admin@fynbosphysio.co.za; lerato.d@gmail.com", Website = "https://www.fynbosphysio.co.za/book",
        });
        Assert.Equal(["fynbosphysio.co.za"], physio.Domains);
        Assert.True(physio.Matches(new MailPerson(null, "desk@fynbosphysio.co.za")));
        Assert.True(physio.Matches(new MailPerson(null, "Lerato.D@gmail.com")));
        Assert.False(physio.Matches(new MailPerson(null, "someone.else@gmail.com")));
        Assert.True(physio.Matches(new MailSummary { AccountId = "a", Folder = "Sent", Uid = 1, From = new(null, "eddie@webignite.co.za"), To = [new(null, "admin@fynbosphysio.co.za")] }));

        var gmailOnly = new ClientMail(new Webignite.Core.Clients.Client { Id = "g", Name = "Joe", Email = "joe@gmail.com" });
        Assert.Empty(gmailOnly.Domains);
        Assert.True(new ClientMail(new Webignite.Core.Clients.Client { Id = "n", Name = "Nobody" }).IsEmpty);
        Assert.Equal("karoocoffee.co.za", Webignite.Core.Web.Domains.Of("www.karoocoffee.co.za"));
    }

    [Fact]
    public void Days_are_whole_days_on_this_PCs_clock_and_bad_ones_are_explained()
    {
        var sast = TimeZoneInfo.CreateCustomTimeZone("SAST", TimeSpan.FromHours(2), "SAST", "SAST");
        var march = AssistantMail.Days("2026-03-01", "2026-03-31", sast, out var problem);
        Assert.Null(problem);
        Assert.Equal(new DateTimeOffset(2026, 3, 1, 0, 0, 0, TimeSpan.FromHours(2)), march!.From);
        Assert.Equal(new DateTimeOffset(2026, 4, 1, 0, 0, 0, TimeSpan.FromHours(2)), march.Before);
        Assert.True(march.Contains(new DateTimeOffset(2026, 3, 31, 23, 59, 0, TimeSpan.FromHours(2))));
        Assert.False(march.Contains(new DateTimeOffset(2026, 2, 28, 23, 59, 0, TimeSpan.FromHours(2))));

        Assert.False(AssistantMail.Days(null, null, sast, out _)!.IsAny);
        Assert.Null(AssistantMail.Days("last week", null, sast, out problem));
        Assert.Contains("isn't a date", problem);
        Assert.Null(AssistantMail.Days("2026-04-01", "2026-03-01", sast, out problem));
        Assert.Contains("Swap them", problem);
    }

    [Fact]
    public void Older_mail_is_fetched_only_when_the_copy_here_stops_short_of_the_days()
    {
        var march = new MailDays(new DateTimeOffset(2026, 3, 1, 0, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 4, 1, 0, 0, 0, TimeSpan.Zero));
        var april = new DateTimeOffset(2026, 4, 10, 0, 0, 0, TimeSpan.Zero);
        var february = new DateTimeOffset(2026, 2, 10, 0, 0, 0, TimeSpan.Zero);
        Assert.True(AssistantMail.NeedsOlder(march, kept: 300, onServer: 4000, oldestKept: april));
        Assert.False(AssistantMail.NeedsOlder(march, kept: 300, onServer: 4000, oldestKept: february));
        Assert.False(AssistantMail.NeedsOlder(march, kept: 300, onServer: 300, oldestKept: april));
        Assert.True(AssistantMail.NeedsOlder(march with { From = null }, kept: 300, onServer: 4000, oldestKept: april));
        Assert.False(AssistantMail.NeedsOlder(march with { From = null }, kept: 300, onServer: 4000, oldestKept: february));
    }

    [Fact]
    public async Task A_period_is_searched_page_by_page_with_no_ceiling()
    {
        var utc = new AssistantTools(store, new MailService(store, new MemorySecretStore()), new UtcClock());
        SeedYear(onServer: 80);
        var cancel = TestContext.Current.CancellationToken;

        var seen = new List<DateTimeOffset>();
        int? offset = 0;
        var pages = 0;
        while (offset is { } at)
        {
            var page = await utc.SearchAsync(null, "eddie", null, false, 10, fromDate: "2026-02-01", toDate: "2026-02-28", offset: at, cancel: cancel);
            seen.AddRange(page.Mail.Select(m => m.Date));
            offset = page.NextOffset;
            pages++;
        }
        Assert.Equal(3, pages);
        Assert.Equal(28, seen.Count);
        Assert.All(seen, d => Assert.Equal(2, d.UtcDateTime.Month));
        Assert.Equal(seen.OrderByDescending(d => d), seen);

        var invoices = await utc.SearchAsync("invoice", null, null, false, 50, fromDate: "2026-02-01", toDate: "2026-02-28", cancel: cancel);
        Assert.Equal(14, invoices.Mail.Count);
        Assert.Null(invoices.NextOffset);

        var bad = await utc.SearchAsync(null, null, null, false, 10, fromDate: "Feb", cancel: cancel);
        Assert.Empty(bad.Mail);
        Assert.Contains("isn't a date", bad.Note);
    }

    [Fact]
    public async Task Days_before_the_copy_here_say_how_far_back_it_goes()
    {
        var utc = new AssistantTools(store, new MailService(store, new MemorySecretStore()), new UtcClock());
        SeedYear(onServer: 900);
        var result = await utc.SearchAsync(null, "eddie", "Inbox", false, 10, fromDate: "2025-11-01", toDate: "2025-12-31",
            cancel: TestContext.Current.CancellationToken);
        Assert.Empty(result.Mail);
        Assert.Contains("Couldn't fetch older mail", result.Note);
        Assert.Contains("only goes back to 2026-01-01", result.Note);
    }

    // Eighty days of mail from 1 January 2026, one a day at 10:00 UTC, every other one an invoice.
    private void SeedYear(int onServer)
    {
        store.SaveMailAccount(Work);
        store.SaveMailFolder(new MailFolder { AccountId = "work", Path = "INBOX", Name = "Inbox", Role = FolderRole.Inbox, Total = onServer });
        var first = new DateTimeOffset(2026, 1, 1, 10, 0, 0, TimeSpan.Zero);
        store.SaveMailSummaries([.. Enumerable.Range(0, 80).Select(i => new MailSummary
        {
            AccountId = "work", Folder = "INBOX", Uid = (uint)(100 + i), Date = first.AddDays(i), Seen = true,
            Subject = i % 2 == 0 ? $"Invoice {i}" : $"Hello {i}", From = new("Client", "client@example.co.za"),
        })]);
    }

    private sealed class UtcClock : TimeProvider
    {
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    private void Seed()
    {
        store.SaveMailAccount(Work);
        store.SaveMailAccount(Accounts);
        foreach (var id in new[] { "work", "accounts" })
            store.SaveMailFolder(new MailFolder { AccountId = id, Path = "INBOX", Name = "Inbox", Role = FolderRole.Inbox });
        var now = DateTimeOffset.Now;
        store.SaveMailSummaries(
        [
            new MailSummary { AccountId = "work", Folder = "INBOX", Uid = 41, Date = now, Subject = "Booking page", From = new("Lerato", "lerato@fynbosphysio.co.za"), Preview = "It just spins." },
            new MailSummary { AccountId = "work", Folder = "INBOX", Uid = 40, Date = now.AddDays(-1), Subject = "Renewal", From = new("xneelo", "noreply@xneelo.co.za"), Seen = true },
            new MailSummary { AccountId = "accounts", Folder = "INBOX", Uid = 1, Date = now, Subject = "Proof of payment INV-0107", From = new("Karoo Coffee Roasters", "accounts@karoocoffee.co.za"), Seen = true },
        ]);

        var message = new MimeMessage { Subject = "Booking page", MessageId = "booking@fynbosphysio.co.za" };
        message.From.Add(new MailboxAddress("Lerato", "lerato@fynbosphysio.co.za"));
        message.To.Add(new MailboxAddress(null, "eddie@webignite.co.za"));
        message.Body = new BodyBuilder { HtmlBody = "<p>Morning Eddie,</p><p>It just spins.</p>" }.ToMessageBody();
        store.SaveMailBody("work", "INBOX", 41, MailComposer.ToBytes(message));
    }

    public void Dispose()
    {
        store.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(folder, recursive: true);
    }
}
