using System.Diagnostics;

namespace Webignite.Phone;

/// <summary>Work left to finish on its own, as the PC's <c>Background.Forget</c>: a failure is written down, never lost.</summary>
public static class PhoneBackground
{
    /// <summary>The last few things that went wrong, newest last, for the About screen and the tests.</summary>
    public static IReadOnlyList<string> Problems => problems;

    private static readonly List<string> problems = [];

    public static void Forget(this Task task, string what)
    {
        ArgumentNullException.ThrowIfNull(task);
        task.ContinueWith(done => Note(what, done.Exception!), CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
    }

    public static void Note(string what, Exception problem)
    {
        var line = what + ": " + problem.GetBaseException().Message;
        Trace.WriteLine("Ignis: " + line);
        lock (problems)
        {
            problems.Add(line);
            if (problems.Count > 50)
                problems.RemoveAt(0);
        }
    }
}
