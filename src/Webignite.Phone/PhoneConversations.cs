namespace Webignite.Phone;

/// <summary>Whether a folder's list shows a conversation as one row (Settings, on the phone); on until it's switched off.</summary>
public static class PhoneConversations
{
    private const string OffName = "phone-conversations-off";

    public static bool On(PhoneServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return !services.Store.GetSetting<bool>(OffName);
    }

    public static void Set(PhoneServices services, bool on)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.Store.SetSetting(OffName, !on);
    }
}
