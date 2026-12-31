using System.Globalization;
using System.Text;
using Webignite.Core.Mail;
using Webignite.Data;
using Webignite.Mail;

namespace Webignite.Tests;

/// <summary>The rules behind the third pass over Mail in docs/bug-review.md; each test names its finding.</summary>
public sealed class MailThirdPassTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 30, 10, 0, 0, TimeSpan.Zero);
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private static MailSummary Mail(uint uid, string from = "info@fnb.co.za", string subject = "Site") => new()
    {
        AccountId = "a", Folder = "INBOX", Uid = uid, From = new MailPerson(null, from), To = [new MailPerson("Mokoena, Thandi", "thandi@karoo.co.za")],
        Subject = subject, MessageId = $"m{uid}@x", Date = Now,
    };

    [Fact] // M78
    public void A_folder_can_be_renamed_in_its_capitals_only()
    {
        Assert.Null(FolderNames.Check("Clients", ["clients", "Banking"], "clients"));
        Assert.NotNull(FolderNames.Check("banking", ["clients", "Banking"], "clients"));
        Assert.NotNull(FolderNames.Check("Clients", ["clients"]));
    }

    [Theory] // M80
    [InlineData("info@fnb.co.za", "info@fnb.co.za", true)]
    [InlineData("info@fnb.co.za", "other@fnb.co.za", false)]
    [InlineData("@fnb.co.za", "other@fnb.co.za", true)]
    [InlineData("fnb.co.za", "alerts@mail.fnb.co.za", true)]
    public void A_whole_address_in_a_domain_rule_is_that_persons_mail(string typed, string from, bool matches) =>
        Assert.Equal(matches, MailRules.Matches(new MailRule { Id = "r", Match = RuleMatch.Domain, Text = typed, MarkRead = true }, Mail(1, from)));

    [Fact] // M82
    public void A_follow_up_greets_a_surname_first_name_cleanly()
    {
        var body = Unanswered.Chase(new UnansweredMail(Mail(1), 4, false), "Eddie").Body;
        Assert.DoesNotContain(",,", body, StringComparison.Ordinal);
        Assert.StartsWith("Hi Mokoena,\n", body, StringComparison.Ordinal);
    }

    [Theory] // M83
    [InlineData("<https://news.karoo.co.za/off?list=1,2&who=3>, <mailto:off@karoo.co.za>", "https://news.karoo.co.za/off?list=1,2&who=3")]
    [InlineData("https://news.karoo.co.za/off", "https://news.karoo.co.za/off")]
    public void An_unsubscribe_link_keeps_its_comma(string header, string page) =>
        Assert.Equal(page, MailReader.Unsubscribe(Encoding.UTF8.GetBytes($"From: a@karoo.co.za\r\nList-Unsubscribe: {header}\r\n\r\nHi\r\n"))!.Page!.AbsoluteUri);

    [Fact] // M84
    public void What_a_move_taught_is_taken_back_with_it()
    {
        var folder = MoneyMail.DefaultKinds[0].Folder;
        var (mail, other) = (Mail(1, "accounts@xneelo.co.za", "Your account 12"), Mail(2, "billing@fnb.co.za", "Your account 13"));
        var first = MoneyMail.Learn(new MoneySortSettings(), mail, folder, "Clients")!; // left alone from now on
        var second = MoneyMail.Learn(first, mail, "INBOX", folder)!;
        var since = MoneyMail.Learn(second, other, "INBOX", folder)!;
        var undone = MoneyMail.Unlearn(since, first, second);
        Assert.Equal(first.Lessons.Concat(since.Lessons.Except(second.Lessons)).ToHashSet(), undone.Lessons.ToHashSet());
        Assert.Equal(2, undone.Lessons.Count);
    }

    [Theory] // M86
    [InlineData(10)]
    [InlineData(2560)]
    [InlineData(2561)]
    [InlineData(9000)]
    public void A_sign_in_too_long_for_one_entry_is_kept_over_several(int length)
    {
        var entries = new Dictionary<string, byte[]>();
        byte[]? Read(string name) => entries.GetValueOrDefault(name);
        void Write(string name, byte[] bytes)
        {
            Assert.InRange(bytes.Length, 0, SecretParts.MostBytes);
            entries[name] = bytes;
        }
        void Delete(string name) => entries.Remove(name);
        var secret = string.Concat(Enumerable.Range(0, length).Select(i => (i % 10).ToString(CultureInfo.InvariantCulture)));

        SecretParts.Write("Mail/a", secret, Read, Write, Delete);
        Assert.Equal(secret, SecretParts.Read("Mail/a", Read));
        // A short one after it leaves nothing of the long one behind.
        SecretParts.Write("Mail/a", "kort é", Read, Write, Delete);
        Assert.Equal("kort é", SecretParts.Read("Mail/a", Read));
        Assert.Single(entries);

        SecretParts.Write("Mail/a", secret, Read, Write, Delete);
        if (entries.Count > 1)
        {
            // Parts of two different saves are never put together.
            var old = entries["Mail/a#2"];
            SecretParts.Write("Mail/a", secret, Read, Write, Delete);
            entries["Mail/a#2"] = old;
            Assert.Null(SecretParts.Read("Mail/a", Read));
        }
        SecretParts.Delete("Mail/a", Read, Delete);
        Assert.Empty(entries);
    }

    [Fact] // M87
    public async Task One_mailboxs_sign_in_doesnt_wait_for_anothers()
    {
        using var slow = new SlowMicrosoft();
        using var tokens = new MailTokens(new MemorySecretStore(), slow, clientId: "app");
        MailAccount Box(string address) => new() { Id = address, DisplayName = "", Address = address, ImapHost = "i", SmtpHost = "s", SignInWith = MicrosoftMail.Name };
        var waiting = tokens.ForSignInAsync(Box("a@outlook.com"), "slow", Cancel);
        tokens.Forget(Box("b@outlook.com"));
        Assert.Equal("access", await tokens.ForSignInAsync(Box("b@outlook.com"), "quick", Cancel).WaitAsync(TimeSpan.FromSeconds(20), Cancel));
        Assert.False(waiting.IsCompleted);
        slow.Go.SetResult();
        Assert.Equal("access", await waiting);
    }

    [Fact] // M88
    public void A_calendar_too_big_to_be_an_invite_isnt_read()
    {
        static MimeKit.MimeMessage With(int length) => new([new MimeKit.MailboxAddress("", "a@karoo.co.za")], [], "Meeting",
            new MimeKit.TextPart("calendar") { Text = "BEGIN:VCALENDAR" + new string('x', length) });
        Assert.StartsWith("BEGIN:VCALENDAR", MailReader.Calendar(With(100))!, StringComparison.Ordinal);
        Assert.Null(MailReader.Calendar(With(600 * 1024)));
        Assert.Null(MailReader.Calendar(With(3 * 1024 * 1024)));
    }

    [Fact] // M88
    public void Marks_changed_while_the_server_was_busy_are_left_as_they_are()
    {
        Dictionary<string, uint> before = new() { ["a"] = 5, ["b"] = 7, ["c"] = 1 };
        Dictionary<string, uint> after = new() { ["a"] = 9, ["b"] = 8, ["c"] = 1, ["d"] = 3 };
        Dictionary<string, uint> now = new() { ["a"] = 5, ["c"] = 1 }; // b was removed meanwhile
        Assert.Equal(new Dictionary<string, uint> { ["a"] = 9, ["c"] = 1, ["d"] = 3 }, MailRules.MarksNow(now, before, after));
    }

    // Answers one mailbox at once and keeps the other waiting.
    private sealed class SlowMicrosoft : HttpMessageHandler
    {
        public TaskCompletionSource Go { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if ((await request.Content!.ReadAsStringAsync(cancellationToken)).Contains("refresh_token=slow", StringComparison.Ordinal))
                await Go.Task;
            return new HttpResponseMessage { Content = new StringContent("""{"expires_in":3600,"access_token":"access","refresh_token":"next"}""") };
        }
    }
}
