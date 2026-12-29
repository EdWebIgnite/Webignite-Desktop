using Webignite.Core.Mail;

namespace Webignite.Tests;

public sealed class MailOrderTests
{
    private static readonly DateTimeOffset Noon = new(2026, 12, 29, 12, 0, 0, TimeSpan.FromHours(2));

    private static MailThread Mail(uint uid, string from, int hoursAgo, bool seen = true) => new([new MailSummary
    {
        AccountId = "a", Folder = "INBOX", Uid = uid, Date = Noon.AddHours(-hoursAgo), Seen = seen,
        From = new MailPerson(from, from.ToLowerInvariant() + "@example.com"), Subject = "Mail " + uid,
    }]);

    private static readonly MailThread[] Inbox = [Mail(1, "Zanele", 1), Mail(2, "adam", 5, seen: false), Mail(3, "Bongi", 3), Mail(4, "Adam", 9)];

    private static uint[] Sorted(MailOrder order) => [.. MailOrders.Sort(Inbox, order, m => m.Date).Select(t => t.Latest.Uid)];

    [Fact]
    public void Newest_and_oldest_first_go_by_when_the_mail_came()
    {
        Assert.Equal([1u, 3, 2, 4], Sorted(MailOrder.Newest));
        Assert.Equal([4u, 2, 3, 1], Sorted(MailOrder.Oldest));
    }

    [Fact]
    public void Unread_first_puts_the_unread_on_top_and_the_rest_newest_first() =>
        Assert.Equal([2u, 1, 3, 4], Sorted(MailOrder.UnreadFirst));

    [Fact]
    public void By_sender_is_a_to_z_whatever_the_capitals_with_each_sender_newest_first() =>
        Assert.Equal([2u, 4, 3, 1], Sorted(MailOrder.Sender));

    [Fact]
    public void A_snoozed_mail_counts_from_when_it_came_back()
    {
        var back = MailOrders.Sort(Inbox, MailOrder.Newest, m => m.Uid == 4 ? Noon : m.Date);
        Assert.Equal(4u, back[0].Latest.Uid);
    }

    [Fact]
    public void Someone_without_a_name_is_placed_by_their_address()
    {
        var nameless = new MailThread([new MailSummary { AccountId = "a", Folder = "INBOX", Uid = 9, Date = Noon, From = new MailPerson("", "bob@example.com"), Subject = "x" }]);
        var sorted = MailOrders.Sort([.. Inbox, nameless], MailOrder.Sender, m => m.Date);
        Assert.Equal([2u, 4, 9, 3, 1], sorted.Select(t => t.Latest.Uid));
    }
}
