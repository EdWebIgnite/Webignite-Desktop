using System.Globalization;

namespace Webignite.Core.Documents;

/// <summary>A currency the app can show amounts in: its code, its name and how an amount is written.</summary>
public sealed record CurrencyInfo(string Code, string Name, string Symbol, bool SpaceGrouping);

/// <summary>
/// The currencies amounts can be shown in. Rand the South African way, R 1 234.56, with non-breaking spaces so an
/// amount never breaks over two lines; pounds, euros and dollars are written £1,234.56. Rand unless Settings says otherwise.
/// </summary>
public static class Currencies
{
    public const string Default = "ZAR";

    public static IReadOnlyList<CurrencyInfo> All { get; } =
    [
        new("ZAR", "Rand (R)", "R", true),
        new("GBP", "Pounds (£)", "£", false),
        new("EUR", "Euros (€)", "€", false),
        new("USD", "US dollars ($)", "$", false),
    ];

    /// <summary>The currency with this code, or Rand for one the app doesn't know.</summary>
    public static CurrencyInfo Of(string? code) =>
        All.FirstOrDefault(c => string.Equals(c.Code, code, StringComparison.OrdinalIgnoreCase)) ?? All[0];

    public static string Format(decimal value, string? code)
    {
        var currency = Of(code);
        var rounded = Money.Cents(value);
        var sign = rounded < 0 ? "-" : "";
        var abs = Math.Abs(rounded);
        var whole = decimal.Truncate(abs).ToString("#,0", CultureInfo.InvariantCulture);
        var fraction = ((abs - decimal.Truncate(abs)) * 100).ToString("00", CultureInfo.InvariantCulture);
        return currency.SpaceGrouping
            ? $"{sign}{currency.Symbol}\u00a0{whole.Replace(',', '\u00a0')}.{fraction}"
            : $"{sign}{currency.Symbol}{whole}.{fraction}";
    }

    /// <summary>A short amount for a chart's axis: £0, £800, £1.5k, £12k, £1.2m.</summary>
    public static string Short(decimal amount, string? code)
    {
        var currency = Of(code);
        var gap = currency.SpaceGrouping ? " " : "";
        var sign = amount < 0 ? "-" : "";
        var size = Math.Abs(amount);
        var number = size switch
        {
            >= 1_000_000 => (size / 1_000_000).ToString("0.#", CultureInfo.InvariantCulture) + "m",
            >= 1000 => (size / 1000).ToString("0.#", CultureInfo.InvariantCulture) + "k",
            _ => size.ToString("0", CultureInfo.InvariantCulture),
        };
        return sign + currency.Symbol + gap + number;
    }
}
