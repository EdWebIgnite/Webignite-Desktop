namespace Webignite.Core;

/// <summary>
/// What Claude or ChatGPT changed, in runs: one assistant's changes with no more than <see cref="Gap"/> between one
/// and the next make one run, as one request to it does ("sort my folders" makes folders, moves mail, removes the
/// old ones). A run can be put back all at once, newest first, so each step is undone before the one it built on.
/// </summary>
public static class AssistantRuns
{
    /// <summary>The longest quiet spell inside one run.</summary>
    public static readonly TimeSpan Gap = TimeSpan.FromMinutes(20);

    /// <summary>The changes in runs, newest run first, each newest first as given.</summary>
    public static IReadOnlyList<IReadOnlyList<T>> Group<T>(IReadOnlyList<T> newestFirst, Func<T, string> who, Func<T, DateTimeOffset> at)
    {
        var runs = new List<IReadOnlyList<T>>();
        var run = new List<T>();
        foreach (var change in newestFirst)
        {
            if (run.Count > 0 && (!string.Equals(who(run[^1]), who(change), StringComparison.Ordinal) || at(run[^1]) - at(change) > Gap))
            {
                runs.Add(run);
                run = [];
            }
            run.Add(change);
        }
        if (run.Count > 0)
            runs.Add(run);
        return runs;
    }

    /// <summary>
    /// The newest runs to list: whole ones, until <paramref name="most"/> changes are reached, so Put back all is never
    /// offered for only the part of a run that fitted.
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<T>> Newest<T>(IReadOnlyList<T> newestFirst, int most, Func<T, string> who, Func<T, DateTimeOffset> at)
    {
        var shown = new List<IReadOnlyList<T>>();
        var count = 0;
        foreach (var run in Group(newestFirst, who, at))
        {
            if (count >= most)
                break;
            shown.Add(run);
            count += run.Count;
        }
        return shown;
    }

    /// <summary>How a run is headed: who, and when it started and ended, in the PC's own way of writing times.</summary>
    public static string Heading(string who, DateTimeOffset first, DateTimeOffset last, int changes)
    {
        var (from, to) = (first.ToLocalTime(), last.ToLocalTime());
        var when = from.Date == to.Date && to - from < TimeSpan.FromMinutes(1)
            ? from.ToString("d MMM HH:mm", System.Globalization.CultureInfo.CurrentCulture)
            : from.Date == to.Date
                ? $"{from.ToString("d MMM HH:mm", System.Globalization.CultureInfo.CurrentCulture)} to {to.ToString("HH:mm", System.Globalization.CultureInfo.CurrentCulture)}"
                : $"{from.ToString("d MMM HH:mm", System.Globalization.CultureInfo.CurrentCulture)} to {to.ToString("d MMM HH:mm", System.Globalization.CultureInfo.CurrentCulture)}";
        return $"{who}, {when}, {changes} change{(changes == 1 ? "" : "s")}";
    }

    /// <summary>What Put back all said: all of them, or how far it got and why it stopped.</summary>
    public static string PutBackSaid(int done, int wanted, string? stoppedAt, string? problem) => problem is null
        ? $"Put back {(wanted == 1 ? "1 change" : $"all {wanted} changes")}."
        : $"Put back {done} of {wanted}, then stopped at \"{stoppedAt}\": {problem}";
}
