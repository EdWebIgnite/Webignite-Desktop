using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

namespace Webignite.Phone;

/// <summary>
/// A list on the screen that is brought up to date in place: rows that stay are kept (so the list doesn't blink or lose
/// its place), and only what came, went or changed is touched. A list that is mostly different is swapped in one go.
/// </summary>
public sealed class Rows<T>(Func<T, object> key, Action<T, T> update) : ObservableCollection<T> where T : class
{
    /// <summary>More rows coming and going than this, and swapping the whole list is quicker than touching each.</summary>
    private const int Most = 40;

    public void Show(IReadOnlyList<T> now)
    {
        var next = now.Select(key).ToHashSet();
        var here = this.Select(key).ToHashSet();
        var goes = here.Count(k => !next.Contains(k));
        var comes = next.Count(k => !here.Contains(k));
        // More of the same list, as scrolling down brings: the rows there stay as they are and the rest comes after them,
        // rather than every row on the screen being made again in the middle of a scroll.
        if (Count > 0 && goes == 0 && now.Count > Count && Enumerable.Range(0, Count).All(i => key(this[i]).Equals(key(now[i]))))
        {
            for (var i = 0; i < Count; i++)
                update(this[i], now[i]);
            var from = Count;
            List<T> more = [.. now.Skip(from)];
            foreach (var row in more)
                Items.Add(row);
            OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
            OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
            OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Add, more, from));
            return;
        }
        if (Count == 0 || goes + comes > Most)
        {
            Swap(now);
            return;
        }
        for (var i = Count - 1; i >= 0; i--)
            if (!next.Contains(key(this[i])))
                RemoveAt(i);
        for (var i = 0; i < now.Count; i++)
        {
            var wanted = key(now[i]);
            if (i < Count && key(this[i]).Equals(wanted))
            {
                update(this[i], now[i]);
                continue;
            }
            var at = here.Contains(wanted) ? Find(wanted, i + 1) : -1;
            if (at < 0)
            {
                Insert(i, now[i]);
                continue;
            }
            Move(at, i);
            update(this[i], now[i]);
        }
        while (Count > now.Count)
            RemoveAt(Count - 1);
    }

    private int Find(object wanted, int from)
    {
        for (var i = from; i < Count; i++)
            if (key(this[i]).Equals(wanted))
                return i;
        return -1;
    }

    private void Swap(IReadOnlyList<T> now)
    {
        Items.Clear();
        foreach (var row in now)
            Items.Add(row);
        OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
        OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }
}

/// <summary>Whether a list read again would look the same, so the one on the screen can be left alone.</summary>
internal static class ShownRows
{
    public static bool Same<T, TShown>(IReadOnlyList<T> was, IReadOnlyList<T> now, Func<T, TShown> shown) =>
        ReferenceEquals(was, now) || was.Select(shown).SequenceEqual(now.Select(shown));
}
