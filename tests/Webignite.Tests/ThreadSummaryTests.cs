using Webignite.Core.Mail;

namespace Webignite.Tests;

/// <summary>Summarise this conversation: who wants what, what was agreed, what's still open, the dates.</summary>
public sealed class ThreadSummaryTests
{
    private static readonly DateTimeOffset Start = new(2026, 11, 27, 9, 0, 0, TimeSpan.Zero); // a Friday

    private static readonly ThreadMessage[] Furniture =
    [
        new("Daniel Ashby", "daniel@ashbycole.example", Start,
            "Hi all,\n\nThe furniture can come on Tuesday or Thursday next week. Which day suits you? We need to confirm with the van company by Friday.\n\nDaniel"),
        new("Priya Shah", "priya@mercerstudio.example", Start.AddHours(12),
            "Thursday is better, as the rugs arrive on Wednesday. Could someone check the lift is booked?\n\nPriya\n\nOn Fri, Daniel wrote:\n> Which day suits you?"),
        new("Sam Mercer", "sam@mercerstudio.example", Start.AddDays(1),
            "Agreed, let's go with Thursday. Can you also send me the photographer's quote before the 12th?\n\nThanks,\nSam"),
        new("Daniel Ashby", "daniel@ashbycole.example", Start.AddDays(3),
            "Thursday is confirmed with the van company and the lift is booked from 9am. I still need the code for the side gate. Can you send it over by end of the day?"),
    ];

    private static ThreadSummary Summary() => ThreadSummaries.Summarise(Furniture, ["assistant@mercerstudio.example"], dayFirst: true);

    [Fact]
    public void It_names_who_is_in_it_once_each()
    {
        var summary = Summary();
        Assert.Equal(["Daniel Ashby", "Priya Shah", "Sam Mercer"], summary.People);
        Assert.Equal(4, summary.Count);
    }

    [Fact]
    public void Each_person_s_latest_ask_is_kept()
    {
        var wants = Summary().Wants;
        Assert.Equal(3, wants.Count);
        Assert.Contains(wants, w => w.Who == "Daniel Ashby" && w.Said.Contains("Can you send it over", StringComparison.Ordinal));
        Assert.Contains(wants, w => w.Who == "Sam Mercer" && w.Said.Contains("photographer", StringComparison.Ordinal));
    }

    [Fact]
    public void What_was_agreed_and_what_is_still_open()
    {
        var summary = Summary();
        Assert.Contains(summary.Agreed, a => a.Who == "Sam Mercer" && a.Said.StartsWith("Agreed", StringComparison.Ordinal));
        Assert.Contains(summary.Agreed, a => a.Who == "Daniel Ashby" && a.Said.Contains("confirmed", StringComparison.Ordinal));
        // Daniel's last ask came after everything was settled, so it is open; Priya's lift was answered by Daniel's confirmation.
        Assert.Contains(summary.Open, o => o.Who == "Daniel Ashby");
        Assert.DoesNotContain(summary.Open, o => o.Who == "Priya Shah");
    }

    [Fact]
    public void Dates_are_read_from_each_mail_s_own_day()
    {
        var dates = Summary().Dates.Select(d => d.Day).ToList();
        Assert.Contains(new DateOnly(2026, 11, 27), dates); // "by Friday", written on the Friday
        Assert.Contains(new DateOnly(2026, 12, 11), dates); // "before the 12th"
        Assert.Contains(new DateOnly(2026, 11, 30), dates); // "by end of the day", written on the Monday
    }

    [Fact]
    public void Quoted_mail_and_signatures_are_left_out()
    {
        var fresh = ThreadSummaries.Fresh("Sounds good.\n\nKind regards,\nPriya\nStudio manager\n\nOn Fri, Daniel wrote:\n> Which day?");
        Assert.Equal("Sounds good.", fresh);
    }

    [Fact]
    public void The_text_is_a_few_plain_lines()
    {
        var text = ThreadSummaries.Text(Summary());
        Assert.StartsWith("Between Daniel Ashby, Priya Shah and Sam Mercer (4 mails, 27 Nov to 30 Nov).", text, StringComparison.Ordinal);
        Assert.Contains("Who wants what:", text, StringComparison.Ordinal);
        Assert.Contains("Agreed:", text, StringComparison.Ordinal);
        Assert.Contains("Still open:", text, StringComparison.Ordinal);
        Assert.Contains("Friday 11 Dec", text, StringComparison.Ordinal);
        Assert.DoesNotContain("—", text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_brief_carries_the_summary_to_the_person()
    {
        var (subject, body) = ThreadSummaries.Brief(Summary(), "Re: Plot 6 show flat: furniture delivery", "Sam Mercer");
        Assert.Equal("Catch-up: Plot 6 show flat: furniture delivery", subject);
        Assert.StartsWith("Hi Sam,", body, StringComparison.Ordinal);
        Assert.Contains("Who wants what:", body, StringComparison.Ordinal);
    }

    [Fact]
    public void Mail_I_sent_reads_as_you()
    {
        var mine = new ThreadMessage("Me", "assistant@mercerstudio.example", Start.AddDays(4), "Could you confirm the time?");
        var summary = ThreadSummaries.Summarise([.. Furniture, mine], ["assistant@mercerstudio.example"], true);
        Assert.Contains("You", summary.People);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(3, true)]
    public void Only_a_longer_conversation_offers_a_summary(int mails, bool offered) => Assert.Equal(offered, ThreadSummaries.WorthIt(mails));

    [Fact]
    public void Nothing_to_summarise_says_nothing() => Assert.Equal("", ThreadSummaries.Text(ThreadSummaries.Summarise([], [], true)));
}

/// <summary>The connector's thread_summary_request: the conversation for Claude to summarise, with a summary only asked for.</summary>
public sealed class ThreadSummaryRequestTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("webignite-thread-").FullName;
    private readonly Webignite.Data.LocalStore store;

    public ThreadSummaryRequestTests() =>
        store = new Webignite.Data.LocalStore(Path.Combine(folder, "t.db"), new Webignite.Data.Vault(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)));

    public void Dispose()
    {
        store.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(folder, recursive: true);
    }

    private void Add(uint uid, string from, string subject, string body, int hours)
    {
        var message = new MimeKit.MimeMessage();
        message.From.Add(new MimeKit.MailboxAddress(from, from.ToLowerInvariant().Replace(' ', '.') + "@example.com"));
        message.To.Add(new MimeKit.MailboxAddress("Me", "me@example.com"));
        message.Subject = subject;
        message.Body = new MimeKit.TextPart("plain") { Text = body };
        using var stream = new MemoryStream();
        message.WriteTo(stream);
        store.SaveMailSummaries([new MailSummary
        {
            AccountId = "work", Folder = "INBOX", Uid = uid, Subject = subject, Date = new DateTimeOffset(2026, 11, 30, 8, 0, 0, TimeSpan.Zero).AddHours(hours),
            From = new MailPerson(from, from.ToLowerInvariant().Replace(' ', '.') + "@example.com"),
            To = [new MailPerson("Me", "me@example.com"), new MailPerson("Tom Reid", "tom.reid@example.com"), new MailPerson("Alex Mercer", "alex.mercer@example.com")], MessageId = $"m{uid}@example.com",
        }]);
        store.SaveMailBody("work", "INBOX", uid, stream.ToArray());
    }

    [Fact]
    public async Task It_gives_the_whole_conversation_and_asks_for_a_summary_only()
    {
        store.SaveMailAccount(new MailAccount { Id = "work", DisplayName = "Me", Address = "me@example.com", ImapHost = "imap.example.com", SmtpHost = "smtp.example.com" });
        store.SaveMailFolder(new MailFolder { AccountId = "work", Path = "INBOX", Name = "Inbox", Role = FolderRole.Inbox });
        Add(1, "Tom Reid", "Kitchen quotes", "Which of the two quotes shall we take? I need a yes by Friday.", 0);
        Add(2, "Alex Mercer", "Re: Kitchen quotes", "Let's go with the cheaper one.", 2);
        Add(3, "Tom Reid", "Re: Kitchen quotes", "Booked. Can you send the deposit?", 4);
        Add(4, "Someone Else", "Newsletter", "Nothing to do with it.", 5);
        var tools = new Webignite.Mail.AssistantTools(store, new Webignite.Mail.MailService(store, new Webignite.Data.MemorySecretStore()));

        var request = await tools.ThreadSummaryAsync("work/2/INBOX", TestContext.Current.CancellationToken);

        Assert.Equal(3, request.Mails);
        Assert.Contains("A summary only", request.Instructions, StringComparison.Ordinal);
        Assert.Contains("don't reply, draft or send", request.Instructions, StringComparison.Ordinal);
        Assert.StartsWith("Between Tom Reid and Alex Mercer", request.SummaryFromThePc, StringComparison.Ordinal);
        Assert.DoesNotContain(request.Mail, m => m.Text.Contains("Nothing to do", StringComparison.Ordinal));
    }
}
