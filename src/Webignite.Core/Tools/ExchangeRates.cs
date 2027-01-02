using System.Globalization;
using System.Text.Json;

namespace Webignite.Core.Tools;

/// <summary>
/// The day's exchange rates: how much of each currency one <see cref="Base"/> buys, and the day they are for. They are
/// the reference rates central banks publish on working days, so a bank's own rate for a payment differs a little.
/// </summary>
public sealed record ExchangeRates
{
    public string Base { get; init; } = "EUR";
    public DateOnly Date { get; init; }
    public IReadOnlyDictionary<string, decimal> Rates { get; init; } = new Dictionary<string, decimal>();

    /// <summary>When they were last asked for, so they are asked for once a day and not on each use.</summary>
    public DateTimeOffset Asked { get; init; }

    public bool IsEmpty => Rates.Count == 0;

    /// <summary>How long a day's rates are used before asking again.</summary>
    public static readonly TimeSpan GoodFor = TimeSpan.FromHours(12);

    public bool IsStale(DateTimeOffset now) => IsEmpty || now - Asked >= GoodFor || now < Asked;

    private decimal? Rate(string code) =>
        string.Equals(code, Base, StringComparison.OrdinalIgnoreCase) ? 1m : Rates.TryGetValue(code, out var rate) && rate > 0 ? rate : null;

    /// <summary>An amount in another currency; null when one of them has no rate.</summary>
    public decimal? Convert(decimal amount, string from, string to)
    {
        if (Rate(from) is not { } given || Rate(to) is not { } wanted)
            return null;
        try
        {
            return amount / given * wanted;
        }
        catch (OverflowException)
        {
            return null;
        }
    }

    /// <summary>The currencies there are rates for, the usual ones first, the rest by name.</summary>
    public IReadOnlyList<Currency> Currencies()
    {
        string[] first = ["ZAR", "USD", "EUR", "GBP"];
        return [.. Rates.Keys.Append(Base).Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(c => Array.IndexOf(first, c) is >= 0 and var at ? at : first.Length).ThenBy(NameOf, StringComparer.OrdinalIgnoreCase)
            .Select(c => new Currency(c, NameOf(c)))];
    }

    /// <summary>The answer the rates service gives; null when it isn't one, so what is kept isn't replaced by nonsense.</summary>
    public static ExchangeRates? Read(string json, DateTimeOffset now)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("base", out var from) || from.GetString() is not { Length: 3 } code
                || !root.TryGetProperty("date", out var day) || !DateOnly.TryParseExact(day.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                || !root.TryGetProperty("rates", out var list) || list.ValueKind != JsonValueKind.Object)
                return null;
            var rates = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
            foreach (var rate in list.EnumerateObject())
                if (rate.Name.Length == 3 && rate.Value.ValueKind == JsonValueKind.Number && rate.Value.TryGetDecimal(out var value) && value > 0)
                    rates[rate.Name] = value;
            return rates.Count == 0 ? null : new ExchangeRates { Base = code, Date = date, Rates = rates, Asked = now };
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    public static string NameOf(string code) => code.ToUpperInvariant() switch
    {
        "AUD" => "Australian dollar",
        "BGN" => "Bulgarian lev",
        "BRL" => "Brazilian real",
        "CAD" => "Canadian dollar",
        "CHF" => "Swiss franc",
        "CNY" => "Chinese yuan",
        "CZK" => "Czech koruna",
        "DKK" => "Danish krone",
        "EUR" => "Euro",
        "GBP" => "British pound",
        "HKD" => "Hong Kong dollar",
        "HUF" => "Hungarian forint",
        "IDR" => "Indonesian rupiah",
        "ILS" => "Israeli shekel",
        "INR" => "Indian rupee",
        "ISK" => "Icelandic krona",
        "JPY" => "Japanese yen",
        "KRW" => "South Korean won",
        "MXN" => "Mexican peso",
        "MYR" => "Malaysian ringgit",
        "NOK" => "Norwegian krone",
        "NZD" => "New Zealand dollar",
        "PHP" => "Philippine peso",
        "PLN" => "Polish zloty",
        "RON" => "Romanian leu",
        "SEK" => "Swedish krona",
        "SGD" => "Singapore dollar",
        "THB" => "Thai baht",
        "TRY" => "Turkish lira",
        "USD" => "US dollar",
        "ZAR" => "South African rand",
        var other => other,
    };
}

/// <summary>A currency to pick in the converter.</summary>
public sealed record Currency(string Code, string Name)
{
    public string Label => Name == Code ? Code : $"{Name} ({Code})";
}
