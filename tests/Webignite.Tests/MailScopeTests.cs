using Webignite.Core.Layout;
using Webignite.Core.Mail;

namespace Webignite.Tests;

/// <summary>Whose mail a mailbox shows, as kept with it, and its All, Received, Sent and Unread.</summary>
public sealed class MailScopeTests
{
    private static readonly MyPage Empty = new() { Id = "page", Name = "Morning" };

    [Theory]
    [InlineData("inbox", MailScopeKind.Inbox, null)]
    [InlineData("client:abc", MailScopeKind.Client, "abc")]
    [InlineData("project:a:b", MailScopeKind.Project, "a:b")]
    public void It_is_kept_as_words_and_read_back(string key, MailScopeKind kind, string? id)
    {
        Assert.Equal(new MailScope(kind, id), MailScope.Parse(key));
        Assert.Equal(key, new MailScope(kind, id).Key);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("client:")]
    [InlineData("folder:x")]
    public void Anything_else_is_nothing_picked(string? key) => Assert.Null(MailScope.Parse(key));

    [Fact]
    public void A_mailbox_starts_on_the_pages_project_then_its_client_and_keeps_what_is_picked()
    {
        static MailScope Of(MyPage page) => MyPages.MailOf(page, page.Widgets[0]);
        Assert.Equal(MailScope.Inbox, Of(MyPages.Add(Empty, WidgetKind.Mail)));
        Assert.Equal(MailScope.Client("v"), Of(MyPages.Add(Empty with { ClientId = "v" }, WidgetKind.Mail)));
        Assert.Equal(MailScope.Client("x"), Of(MyPages.Add(Empty with { ProjectId = "bo" }, WidgetKind.ClientMail, "x")));
        var page = MyPages.Add(Empty with { ClientId = "v", ProjectId = "bo" }, WidgetKind.Mail);
        Assert.Equal(MailScope.Project("bo"), Of(page));
        // Switched to everything before there was a choice: still the whole inbox.
        Assert.Equal(MailScope.Inbox, Of(MyPages.SetEverything(page, page.Widgets[0].Id, true)));
        Assert.Equal(MailScope.Client("z"), Of(MyPages.SetMailOf(page, page.Widgets[0].Id, MailScope.Client("z"))));
    }

    [Fact]
    public void Sent_is_mail_from_one_of_our_own_addresses()
    {
        HashSet<string> own = new(StringComparer.OrdinalIgnoreCase) { "sam@bosveld.example" };
        MailSummary Mail(string from, bool seen) => new() { AccountId = "a", Folder = "INBOX", Uid = 1, Seen = seen, From = new MailPerson(null, from) };
        var (sent, got) = (Mail("Sam@bosveld.example", true), Mail("t@karoo.example", false));
        Assert.Equal([true, false, true, false], Enum.GetValues<MailSide>().Select(s => MailSides.Keep(sent, s, own)));
        Assert.Equal([true, true, false, true], Enum.GetValues<MailSide>().Select(s => MailSides.Keep(got, s, own)));
    }
}
