using Webignite.Core;

namespace Webignite.Tests;

public sealed class UndoJournalTests
{
    [Fact]
    public void Ctrl_z_undoes_the_newest_first_and_each_only_once()
    {
        var journal = new UndoJournal();
        var undone = new List<string>();
        var first = journal.Add("Ticked off A", () => undone.Add("A"));
        journal.Add("B is due Friday", () => undone.Add("B"));

        Assert.Equal("B is due Friday", journal.UndoLast());
        Assert.True(journal.Undo(first));
        Assert.False(journal.Undo(first));
        Assert.Null(journal.UndoLast());
        Assert.Equal(["B", "A"], undone);
    }

    [Fact]
    public void Only_the_last_so_many_are_kept()
    {
        var journal = new UndoJournal();
        for (var i = 0; i < UndoJournal.Most + 5; i++)
            journal.Add($"Change {i}", () => { });

        Assert.Equal(UndoJournal.Most, journal.Count);
        Assert.Equal($"Change {UndoJournal.Most + 4}", journal.Next);
    }
}
