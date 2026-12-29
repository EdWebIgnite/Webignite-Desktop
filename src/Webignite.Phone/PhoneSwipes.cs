namespace Webignite.Phone;

/// <summary>What swiping a mail can do.</summary>
public enum SwipeDoes
{
    Archive,
    Trash,
    Read,
    Flag,
    Nothing,
}

/// <summary>What swiping a mail right and left does, picked in Settings on the phone: archive and Trash until changed.</summary>
public static class PhoneSwipes
{
    private const string RightName = "phone-swipe-right", LeftName = "phone-swipe-left";

    public static SwipeDoes Right(PhoneServices services) => Get(services, RightName, SwipeDoes.Archive);

    public static SwipeDoes Left(PhoneServices services) => Get(services, LeftName, SwipeDoes.Trash);

    public static void SetRight(PhoneServices services, SwipeDoes does) => Set(services, RightName, does);

    public static void SetLeft(PhoneServices services, SwipeDoes does) => Set(services, LeftName, does);

    /// <summary>How far the finger moves before it counts as a swipe rather than a tap.</summary>
    public const double Starts = 10;

    /// <summary>How far up or down, and more so than across, before it is the list that scrolls.</summary>
    public const double Scrolls = 6;

    /// <summary>How much of the row's width a mail dragged slowly has to go to act.</summary>
    public const double Far = 0.35;

    /// <summary>A flick this quick (in the screen's dots a second) acts without going far, as in Gmail and Outlook.</summary>
    public const double Flick = 300;

    /// <summary>The least a flick has to move the mail, so a twitch of the finger does nothing.</summary>
    public const double FlickFrom = 32;

    /// <summary>
    /// Whether the first movement is a swipe (more sideways than up or down, and a thumb moves in an arc), the start of
    /// a scroll (true or false), or too little to say yet (null).
    /// </summary>
    public static bool? IsSwipe(double dx, double dy)
    {
        var (across, down) = (Math.Abs(dx), Math.Abs(dy));
        if (down >= Scrolls && down >= across)
            return false;
        return across >= Starts && across > down * 1.2 ? true : null;
    }

    /// <summary>
    /// Taken for a swipe as the thumb hooked sideways on landing, but going up or down from there: it is a scroll after
    /// all. Only near where it started; a mail well on its way across stays the swipe's whatever the thumb does.
    /// </summary>
    public static bool IsScrollAfterAll(double dx, double dy) => Math.Abs(dx) < FlickFrom && Math.Abs(dy) >= 2 * Scrolls && Math.Abs(dy) > Math.Abs(dx);

    /// <summary>
    /// Whether letting go does what the swipe is for: dragged far enough, or flicked that way. Dragged back the other way
    /// before letting go, it doesn't.
    /// </summary>
    /// <param name="moved">How far the mail is from its place, right is more than nought.</param>
    /// <param name="velocity">How fast the finger was going as it left, the same way round.</param>
    public static bool Acts(double moved, double width, double velocity) =>
        Math.Abs(moved) >= width * Far
        || (Math.Abs(moved) >= FlickFrom && Math.Abs(velocity) >= Flick && Math.Sign(velocity) == Math.Sign(moved));

    /// <summary>The mail stays in the list, so its row slides back rather than off.</summary>
    public static bool Stays(SwipeDoes does) => does is SwipeDoes.Read or SwipeDoes.Flag;

    private static SwipeDoes Get(PhoneServices services, string name, SwipeDoes otherwise)
    {
        ArgumentNullException.ThrowIfNull(services);
        return Enum.TryParse<SwipeDoes>(services.Store.GetSetting<string>(name), out var does) && Enum.IsDefined(does) ? does : otherwise;
    }

    private static void Set(PhoneServices services, string name, SwipeDoes does)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.Store.SetSetting(name, does.ToString());
    }
}
