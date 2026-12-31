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

    /// <summary>
    /// The currency with this code, Rand when there is none. One that isn't in the list, as on an invoice brought in from
    /// Xero, is written with its code (AUD 1 200.00), never as if it were Rand.
    /// </summary>
    public static CurrencyInfo Of(string? code) =>
        Known(code) ?? (IsCode(code) ? new CurrencyInfo(code!.ToUpperInvariant(), code.ToUpperInvariant(), code.ToUpperInvariant(), true) : All[0]);

    /// <summary>The currency with this code when it is one of <see cref="All"/>, else null.</summary>
    public static CurrencyInfo? Known(string? code) => All.FirstOrDefault(c => string.Equals(c.Code, code, StringComparison.OrdinalIgnoreCase));

    private static bool IsCode(string? code) => code is { Length: 3 } && code.All(char.IsAsciiLetter);

    /// <summary>The code for a currency as people write it: "USD", "$", "Rand", "US dollars"; null when it can't be told.</summary>
    public static string? Read(string? text) => text?.Trim().ToLowerInvariant() switch
    {
        null or "" => null,
        "r" or "rand" or "rands" or "south african rand" => "ZAR",
        "£" or "pound" or "pounds" or "pound sterling" or "british pound" or "pounds sterling" => "GBP",
        "€" or "euro" or "euros" => "EUR",
        "$" or "us$" or "dollar" or "dollars" or "us dollar" or "us dollars" or "united states dollar" => "USD",
        var word => IsCode(word) ? word.ToUpperInvariant() : null,
    };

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
