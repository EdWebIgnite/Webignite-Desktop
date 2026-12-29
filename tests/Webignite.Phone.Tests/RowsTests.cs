using System.Collections.Specialized;
using Webignite.Core.Mail;

namespace Webignite.Phone.Tests;

/// <summary>Lists brought up to date in place, and what the person has done that the server hasn't answered to.</summary>
public sealed class RowsTests
{
    private sealed class Row(int id, string text)
    {
        public int Id { get; } = id;
        public string Text { get; set; } = text;
    }

    private static Rows<Row> Rows() => new(r => r.Id, (here, newer) => here.Text = newer.Text);

    private static List<Row> List(params int[] ids) => [.. ids.Select(id => new Row(id, "new " + id))];

    [Fact]
    public void More_of_the_same_list_comes_after_it_without_the_list_starting_over()
    {
        var rows = Rows();
        rows.Show(List([.. Enumerable.Range(1, 50)]));
        var first = rows[0];
        List<NotifyCollectionChangedEventArgs> changes = [];
        rows.CollectionChanged += (_, e) => changes.Add(e);

        // As scrolling down brings: 300 more, far over what would otherwise swap the whole list.
        rows.Show(List([.. Enumerable.Range(1, 350)]));

        Assert.Equal(350, rows.Count);
        Assert.Same(first, rows[0]);
        var added = Assert.Single(changes);
        Assert.Equal((NotifyCollectionChangedAction.Add, 50, 300), (added.Action, added.NewStartingIndex, added.NewItems!.Count));
    }

    [Fact]
    public void Rows_that_stay_are_kept_and_brought_up_to_date()
    {
        var rows = Rows();
        rows.Show(List(1, 2, 3, 4));
        var (two, four) = (rows[1], rows[3]);
        two.Text = "old";
        var resets = 0;
        rows.CollectionChanged += (_, e) => resets += e.Action == NotifyCollectionChangedAction.Reset ? 1 : 0;

        rows.Show(List(5, 4, 2, 6));

        Assert.Equal([5, 4, 2, 6], rows.Select(r => r.Id));
        Assert.Same(four, rows[1]);
        Assert.Same(two, rows[2]);
        Assert.Equal("new 2", two.Text);
        Assert.Equal(0, resets);
    }

    [Fact]
    public void Any_order_comes_out_as_asked()
    {
        var random = new Random(7);
        var rows = Rows();
        for (var i = 0; i < 200; i++)
        {
            var next = Enumerable.Range(0, 30).OrderBy(_ => random.Next()).Take(random.Next(31)).ToArray();
            rows.Show(List(next));
            Assert.Equal(next, rows.Select(r => r.Id));
        }
    }

    [Fact]
    public void A_list_mostly_different_is_swapped_in_one_go()
    {
        var rows = Rows();
        rows.Show(List([.. Enumerable.Range(0, 100)]));
        var changes = new List<NotifyCollectionChangedAction>();
        rows.CollectionChanged += (_, e) => changes.Add(e.Action);
        rows.Show(List([.. Enumerable.Range(200, 100)]));
        Assert.Equal([NotifyCollectionChangedAction.Reset], changes);
    }

    [Fact]
    public void What_was_just_done_to_a_mail_shows_until_its_hold_is_let_go()
    {
        var pending = new MailPending();
        var mail = new MailSummary { AccountId = "a", Folder = "INBOX", Uid = 3, From = new MailPerson("L", "l@example.com") };

        var leaving = pending.Leave(mail);
        Assert.Null(pending.Now(mail));
        Assert.NotNull(pending.Now(mail with { Uid = 4 }));
        leaving.Dispose();
        leaving.Dispose();
        Assert.Same(mail, pending.Now(mail));

        var read = pending.Set(mail, seen: true);
        var unread = pending.Set(mail, seen: false);
        var flag = pending.Set(mail, flagged: true);
        // The newest mark counts, whichever the server answers first.
        Assert.False(pending.Now(mail)!.Seen);
        Assert.True(pending.Now(mail)!.Flagged);
        unread.Dispose();
        Assert.True(pending.Now(mail)!.Seen);
        read.Dispose();
        flag.Dispose();
        Assert.Same(mail, pending.Now(mail));
    }
}
