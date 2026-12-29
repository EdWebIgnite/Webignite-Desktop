namespace Webignite.Core.Alerts;

/// <summary>
/// Work done once a day, week or month (the morning sweep, the Friday reconcile, the month-end) that failed: tried again
/// half an hour on, three times in all, instead of waiting for the next day, week or month.
/// </summary>
public sealed class RunTries
{
    public static readonly TimeSpan Wait = TimeSpan.FromMinutes(30);
    public const int Most = 3;

    private int failed;
    private DateTimeOffset? last;

    /// <summary>Whether a run may start: not while the wait after a failed one lasts.</summary>
    public bool MayRun(DateTimeOffset now) => last is not { } at || now - at >= Wait || now < at;

    /// <summary>A run failed. True when it is to be tried again, so it isn't to be marked as done.</summary>
    public bool Failed(DateTimeOffset now)
    {
        if (++failed >= Most)
        {
            Worked();
            return false;
        }
        last = now;
        return true;
    }

    public void Worked()
    {
        failed = 0;
        last = null;
    }
}
