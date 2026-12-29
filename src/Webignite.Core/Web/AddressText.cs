using System.Text.RegularExpressions;

namespace Webignite.Core.Web;

/// <summary>What an address typed by a person starts with. Another address further along in it (?to=https://...) says nothing about the address itself.</summary>
public static partial class AddressText
{
    /// <summary>It says how it is opened: "https://karoocoffee.co.za", "ftp://...".</summary>
    public static bool IsWhole(string text) => Scheme().IsMatch(text);

    /// <summary>It is whole, or a link that isn't a page: a mail address, a phone number, a place.</summary>
    public static bool IsLink(string text) => IsWhole(text) || NotAPage().IsMatch(text);

    [GeneratedRegex(@"^[a-z][a-z0-9+.-]*://", RegexOptions.IgnoreCase)]
    private static partial Regex Scheme();

    [GeneratedRegex(@"^(mailto|tel|sms|smsto|geo|whatsapp|facetime|skype|maps|market|webcal|bitcoin|upi):", RegexOptions.IgnoreCase)]
    private static partial Regex NotAPage();
}
