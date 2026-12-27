using System.Runtime.InteropServices;
using Webignite.Core.Writing;
using Webignite.Data;

namespace Webignite.Desktop;

/// <summary>
/// A spell checker that is opened, asked and closed away from the screen's thread. Windows' checker runs in a program
/// of its own; asked on the screen's thread, Windows lets other messages in while it waits for the answer, which breaks
/// whatever the screen was in the middle of. Asked for a single word on the screen's thread (the right-click menu) it
/// hops off it and waits.
/// </summary>
public sealed class BackgroundSpelling(Func<ISpelling?> open) : ISpelling, IDisposable
{
    private readonly Lock one = new();
    private ISpelling? checker;
    private bool opened;
    private bool closed;
    private int revision;

    public bool OffScreen => true;

    /// <summary>Counted here, so drawing can read it without waiting for the checker.</summary>
    public int Revision => Volatile.Read(ref revision);

    public string Language => Ask(c => c.Language, "");

    public bool IsWrong(string word) => Ask(c => c.IsWrong(word), false);

    public IReadOnlyList<string> Suggest(string word) => Ask(c => c.Suggest(word), []);

    public void Add(string word) => Change(c => c.Add(word));

    public void Ignore(string word) => Change(c => c.Ignore(word));

    private void Change(Action<ISpelling> change)
    {
        Ask(c =>
        {
            change(c);
            return true;
        }, false);
        Interlocked.Increment(ref revision);
    }

    private T Ask<T>(Func<ISpelling, T> question, T without) =>
        Thread.CurrentThread.IsThreadPoolThread ? Answer(question, without) : Task.Run(() => Answer(question, without)).GetAwaiter().GetResult();

    private T Answer<T>(Func<ISpelling, T> question, T without)
    {
        lock (one)
        {
            if (!opened && !closed)
            {
                opened = true;
                try
                {
                    checker = open();
                }
                catch (Exception e) when (e is COMException or InvalidCastException or TypeLoadException)
                {
                    AppLog.Write("The spell checker couldn't be opened", e);
                }
            }
            return checker is { } there ? question(there) : without;
        }
    }

    /// <summary>Closes the checker once any check still running lets go of it; nothing waits for that.</summary>
    public void Dispose() => Task.Run(() =>
    {
        lock (one)
        {
            closed = true;
            (checker as IDisposable)?.Dispose();
            checker = null;
        }
    }).Forget("Closing the spell checker");
}
