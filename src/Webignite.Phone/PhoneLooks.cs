using Avalonia;
using Avalonia.Styling;

namespace Webignite.Phone;

/// <summary>Light or dark: as the phone is set, or always one of them (Settings, on the phone).</summary>
public enum PhoneLook
{
    AsThePhone,
    Light,
    Dark,
}

/// <summary>Keeps the phone's choice of light or dark and puts it on the screen.</summary>
public static class PhoneLooks
{
    private const string Name = "phone-look";

    public static PhoneLook Get(PhoneServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return Enum.TryParse<PhoneLook>(services.Store.GetSetting<string>(Name), out var look) && Enum.IsDefined(look)
            ? look : PhoneLook.AsThePhone;
    }

    public static void Set(PhoneServices services, PhoneLook look)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.Store.SetSetting(Name, look.ToString());
        Apply(look);
    }

    /// <summary>What Avalonia is asked for: the phone's own setting is <see cref="ThemeVariant.Default"/>.</summary>
    public static ThemeVariant Variant(PhoneLook look) => look switch
    {
        PhoneLook.Light => ThemeVariant.Light,
        PhoneLook.Dark => ThemeVariant.Dark,
        _ => ThemeVariant.Default,
    };

    public static void Apply(PhoneLook look)
    {
        if (Application.Current is { } app)
            app.RequestedThemeVariant = Variant(look);
    }
}

/// <summary>The clock a time picker shows: 24 hours or am and pm, as the phone's region tells the time everywhere else.</summary>
public static class PhoneClock
{
    public static string Identifier => Core.Phone.PhoneDates.Is24Hour(System.Globalization.CultureInfo.CurrentCulture) ? "24HourClock" : "12HourClock";
}
