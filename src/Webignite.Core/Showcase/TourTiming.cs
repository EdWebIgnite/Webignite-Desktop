namespace Webignite.Core.Showcase;

/// <summary>How long each step of the showcase tour stays on screen, so a caption can be read at an easy pace.</summary>
public static class TourTiming
{
    /// <summary>Reading pace for a caption seen once, on a video.</summary>
    public const int WordsPerMinute = 150;

    /// <summary>A section's title card with only a heading.</summary>
    public static readonly TimeSpan TitleCard = TimeSpan.FromSeconds(2.5);

    public static readonly TimeSpan Shortest = TimeSpan.FromSeconds(3);

    /// <summary>The countdown before a tour started from the command line, to start recording first.</summary>
    public const int Countdown = 3;

    public static int Words(string text) =>
        text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;

    /// <summary>The words at 150 a minute, plus a second to find them, and never under 3 seconds.</summary>
    public static TimeSpan Reading(string text)
    {
        var seconds = Words(text) * 60.0 / WordsPerMinute + 1;
        return TimeSpan.FromSeconds(Math.Max(Shortest.TotalSeconds, seconds));
    }

    /// <summary>How long a step holds: a title card at least 2.5 seconds, anything else its reading time.</summary>
    public static TimeSpan Hold(TourStep step) =>
        step.IsCard
            ? step.Caption.Length == 0 ? TitleCard : Max(TitleCard, Reading(step.Heading + " " + step.Caption))
            : Reading(step.Caption);

    /// <summary>The whole tour, without the time pages take to open.</summary>
    public static TimeSpan Total(IEnumerable<TourStep> steps) =>
        steps.Aggregate(TimeSpan.Zero, (sum, step) => sum + Hold(step));

    private static TimeSpan Max(TimeSpan a, TimeSpan b) => a > b ? a : b;
}
