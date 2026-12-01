namespace Webignite.Core;

/// <summary>
/// The changes that can still be undone, newest last: each offered once in a note and kept for Ctrl+Z. Undoing one
/// takes it off, so clicking the note and pressing Ctrl+Z never undo the same thing twice.
/// </summary>
public sealed class UndoJournal
{
    /// <summary>How many changes Ctrl+Z can go back through.</summary>
    public const int Most = 30;

    private readonly List<UndoEntry> entries = [];

    public int Count => entries.Count;

    /// <summary>What Ctrl+Z would undo next, or null.</summary>
    public string? Next => entries.Count > 0 ? entries[^1].What : null;

    public UndoEntry Add(string what, Action putBack)
    {
        var entry = new UndoEntry(what, putBack);
        entries.Add(entry);
        if (entries.Count > Most)
            entries.RemoveAt(0);
        return entry;
    }

    /// <summary>Undoes this change if it hasn't been already. Says whether it did.</summary>
    public bool Undo(UndoEntry entry)
    {
        if (!entries.Remove(entry))
            return false;
        entry.PutBack();
        return true;
    }

    /// <summary>Ctrl+Z: undoes the newest change. Returns what it was, or null when there was nothing.</summary>
    public string? UndoLast()
    {
        if (entries.Count == 0)
            return null;
        var entry = entries[^1];
        Undo(entry);
        return entry.What;
    }
}

public sealed record UndoEntry(string What, Action PutBack);
