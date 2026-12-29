using Avalonia.Animation.Easings;

namespace Webignite.Phone.Controls;

/// <summary>How the phone's screens move: short, and settling gently. Off in tests and screenshots, and when the person switched animations off on the phone.</summary>
public static class Motion
{
    /// <summary>Set by the Android app from the phone's own setting.</summary>
    public static bool On { get; set; }

    /// <summary>A light buzz under the finger, when a swipe has gone far enough to act; none in tests and screenshots.</summary>
    public static Action? Buzz { get; set; }

    /// <summary>A screen coming in over the one it was opened from, or going back off it.</summary>
    public static readonly TimeSpan Screen = TimeSpan.FromMilliseconds(220);

    /// <summary>One tab for another.</summary>
    public static readonly TimeSpan Tab = TimeSpan.FromMilliseconds(120);

    /// <summary>A swiped row going back, or on its way off.</summary>
    public static readonly TimeSpan Row = TimeSpan.FromMilliseconds(180);

    public static Easing Settle { get; } = new CubicEaseOut();
}
