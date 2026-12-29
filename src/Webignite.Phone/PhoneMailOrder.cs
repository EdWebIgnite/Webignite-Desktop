using Webignite.Core.Mail;

namespace Webignite.Phone;

/// <summary>The order the mail lists are in, picked above a list and kept for all of them; newest first until it's changed.</summary>
public static class PhoneMailOrder
{
    private const string Name = "phone-mail-order";

    public static MailOrder Get(PhoneServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return Enum.TryParse<MailOrder>(services.Store.GetSetting<string>(Name), out var order) ? order : MailOrder.Newest;
    }

    public static void Set(PhoneServices services, MailOrder order)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.Store.SetSetting(Name, order.ToString());
    }
}
