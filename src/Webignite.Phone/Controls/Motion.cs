using Avalonia.Animation.Easings;

namespace Webignite.Phone.Controls;

/// <summary>How the phone's screens move: short, and settling gently. Off in tests and screenshots, and when the person switched animations off on the phone.</summary>
public static class Motion
{
    /// <summary>Set by the Android app from the phone's own setting.</summary>
    public static bool On { get; set; }

    /// <summary>A light buzz under the finger, when a swipe has gone far enough to act; none in tests and screenshots.</summary>
    public static Action? Buzz { get; set; }

    /// <summary>A screen opened from another.</summary>
    public static readonly TimeSpan Screen = TimeSpan.FromMilliseconds(260);

    /// <summary>Back to the screen before: leaving is quicker than arriving.</summary>
    public static readonly TimeSpan Back = TimeSpan.FromMilliseconds(220);

    /// <summary>One tab for another.</summary>
    public static readonly TimeSpan Tab = TimeSpan.FromMilliseconds(160);

    /// <summary>A swiped row going back, or on its way off.</summary>
    public static readonly TimeSpan Row = TimeSpan.FromMilliseconds(180);

    public static Easing Settle { get; } = new CubicEaseOut();
}

/// <summary>
/// How one screen takes the place of another, as Android's own apps do it (Material's "shared axis" and "fade
/// through"): the old screen fades out over the first part of the change and the new one fades in over the rest, both
/// sliding a little the same way. The two are never in sight together, so nothing of the old one shows through the new.
/// </summary>
public static class ScreenChange
{
    /// <summary>The part of the change in which the old screen fades out; Material's own figure.</summary>
    public const double Through = 0.35;

    /// <summary>How far a screen slides while it fades; Material's own figure.</summary>
    public const double Slide = 30;

    /// <summary>Leaving speeds up, arriving settles, and the slide starts briskly and comes to rest gently.</summary>
    public static Easing Out { get; } = new QuadraticEaseIn();

    /// <inheritdoc cref="Out"/>
    public static Easing In { get; } = new CubicEaseOut();

    /// <inheritdoc cref="Out"/>
    public static Easing Along { get; } = new SplineEasing(0.2, 0, 0, 1);

    /// <summary>How much of the old screen is in sight, 1 to 0, when this much of the change is done.</summary>
    public static double Leaving(double done) => done >= Through ? 0 : done <= 0 ? 1 : 1 - Out.Ease(done / Through);

    /// <summary>How much of the new screen is in sight, 0 to 1.</summary>
    public static double Arriving(double done) => done <= Through ? 0 : done >= 1 ? 1 : In.Ease((done - Through) / (1 - Through));

    /// <summary>How much of its slide a screen has done, 0 to 1.</summary>
    public static double Slid(double done) => done <= 0 ? 0 : done >= 1 ? 1 : Along.Ease(done);
}

/// <summary>
/// How a screen is moving just now, for what Ignis can't paint itself (the phone's mail viewer): arriving from
/// <see cref="X"/> to its place, or leaving its place for <see cref="X"/>.
/// </summary>
public sealed record ScreenMove(bool Arriving, double X, TimeSpan Takes);
