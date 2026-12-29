using System.Text;

namespace Webignite.Core.Tools;

public enum QrKind { Link, Text, Wifi, Email, Phone }

public enum WifiSecurity { Wpa, Wep, Open }

/// <summary>What goes into a QR code. Phones read Wi-Fi, mail and phone codes in these standard forms.</summary>
public static class QrText
{
    public static string? Problem(QrKind kind, string text, string? wifiPassword = null, WifiSecurity security = WifiSecurity.Wpa)
    {
        if (string.IsNullOrWhiteSpace(text))
            return kind switch
            {
                QrKind.Link => "Type the web address.",
                QrKind.Wifi => "Type the network name.",
                QrKind.Email => "Type the email address.",
                QrKind.Phone => "Type the phone number.",
                _ => "Type what the code should say.",
            };
        if (kind == QrKind.Wifi && security != WifiSecurity.Open && string.IsNullOrEmpty(wifiPassword))
            return "Type the Wi-Fi password, or choose an open network.";
        if (kind == QrKind.Email && !text.Contains('@'))
            return "That doesn't look like an email address.";
        if (kind == QrKind.Phone && text.Count(char.IsAsciiDigit) < 3)
            return "That doesn't look like a phone number.";
        // An accent takes two places in the code and an emoji four, so it is their size that counts.
        if (Encoding.UTF8.GetByteCount(Build(kind, text, wifiPassword, security)) > 1200)
            return "That's too long for a code a phone can read easily.";
        return null;
    }

    public static string Build(QrKind kind, string text, string? wifiPassword = null, WifiSecurity security = WifiSecurity.Wpa, string? country = null)
    {
        text = text.Trim();
        return kind switch
        {
            QrKind.Link => Web.AddressText.IsLink(text) ? text : "https://" + text,
            QrKind.Wifi => $"WIFI:T:{(security switch { WifiSecurity.Wep => "WEP", WifiSecurity.Open => "nopass", _ => "WPA" })};S:{Escape(text)};"
                + (security == WifiSecurity.Open ? "" : $"P:{Escape(wifiPassword ?? "")};") + ";",
            QrKind.Email => "mailto:" + text,
            QrKind.Phone => "tel:" + Phone(text, country ?? Here()),
            _ => text,
        };
    }

    // The Wi-Fi format uses ; , : " and \ as markers, so they're escaped with a backslash.
    private static string Escape(string value)
    {
        var builder = new StringBuilder(value.Length);
        foreach (var c in value)
        {
            if (c is '\\' or ';' or ',' or ':' or '"')
                builder.Append('\\');
            builder.Append(c);
        }
        return builder.ToString();
    }

    // The country codes of numbers written with a 0 in front, which goes when the code is put on.
    private static readonly Dictionary<string, string> Codes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ZA"] = "27", ["NA"] = "264", ["ZW"] = "263", ["ZM"] = "260", ["KE"] = "254", ["TZ"] = "255", ["UG"] = "256", ["NG"] = "234", ["GH"] = "233",
        ["GB"] = "44", ["IE"] = "353", ["FR"] = "33", ["DE"] = "49", ["NL"] = "31", ["BE"] = "32", ["CH"] = "41", ["AT"] = "43", ["SE"] = "46",
        ["AU"] = "61", ["NZ"] = "64", ["IN"] = "91", ["AE"] = "971", ["IL"] = "972",
    };

    /// <summary>
    /// The number in international form, so it dials from any phone: 082 555 0142 becomes +27825550142 on a PC set to
    /// South Africa (<paramref name="country"/>, "ZA"). A country not known here leaves the number as it was typed.
    /// </summary>
    public static string Phone(string text, string country)
    {
        var digits = new string([.. text.Where(c => char.IsAsciiDigit(c) || c == '+')]);
        if (digits.StartsWith('+'))
            return digits;
        if (digits.StartsWith("00", StringComparison.Ordinal))
            return "+" + digits[2..];
        if (!Codes.TryGetValue(country, out var code))
            return digits;
        if (digits.StartsWith('0') && digits.Length >= 9)
            return "+" + code + digits[1..];
        // Typed with the code but no plus: 27 21 555 0000.
        return digits.StartsWith(code, StringComparison.Ordinal) && digits.Length >= code.Length + 8 ? "+" + digits : digits;
    }

    // The country Windows is set to.
    private static string Here()
    {
        try
        {
            return System.Globalization.RegionInfo.CurrentRegion.TwoLetterISORegionName;
        }
        catch (ArgumentException)
        {
            return ""; // a PC with no region set
        }
    }
}
