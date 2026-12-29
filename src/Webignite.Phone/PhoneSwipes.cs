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
