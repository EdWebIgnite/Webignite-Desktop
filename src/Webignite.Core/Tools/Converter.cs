using System.Globalization;

namespace Webignite.Core.Tools;

/// <summary>What the converter can turn from one unit into another.</summary>
public enum Measure { Money, Distance, Weight, Area, Volume, Temperature, Speed, FileSize }

/// <summary>A unit: its name, its short sign, and how many of the measure's base unit it is. Temperature also starts at another nought.</summary>
public sealed record Unit(string Name, string Sign, decimal Factor, decimal Offset = 0)
{
    public string Label => $"{Name} ({Sign})";
}

/// <summary>Sizes, distances, weights and the rest, from one unit to another. Currencies are in <see cref="ExchangeRates"/>.</summary>
public static class Converter
{
    public static string Label(Measure measure) => measure switch
    {
        Measure.Money => "Currencies",
        Measure.Distance => "Sizes and distances",
        Measure.Weight => "Weight",
        Measure.Area => "Area",
        Measure.Volume => "Volume",
        Measure.Temperature => "Temperature",
        Measure.Speed => "Speed",
        _ => "File size",
    };

    /// <summary>The units of a measure, metric first. The first two are what it starts on.</summary>
    public static IReadOnlyList<Unit> Units(Measure measure) => measure switch
    {
        Measure.Distance =>
        [
            new("Centimetres", "cm", 0.01m), new("Inches", "in", 0.0254m), new("Millimetres", "mm", 0.001m), new("Metres", "m", 1m),
            new("Kilometres", "km", 1000m), new("Feet", "ft", 0.3048m), new("Yards", "yd", 0.9144m), new("Miles", "mi", 1609.344m),
            new("Nautical miles", "nmi", 1852m),
        ],
        Measure.Weight =>
        [
            new("Kilograms", "kg", 1m), new("Pounds", "lb", 0.45359237m), new("Grams", "g", 0.001m), new("Milligrams", "mg", 0.000001m),
            new("Tonnes", "t", 1000m), new("Ounces", "oz", 0.028349523125m), new("Stone", "st", 6.35029318m),
        ],
        Measure.Area =>
        [
            new("Square metres", "m²", 1m), new("Square feet", "ft²", 0.09290304m), new("Square centimetres", "cm²", 0.0001m),
            new("Hectares", "ha", 10_000m), new("Acres", "ac", 4046.8564224m), new("Square kilometres", "km²", 1_000_000m),
            new("Square miles", "mi²", 2_589_988.110336m),
        ],
        Measure.Volume =>
        [
            new("Litres", "l", 1m), new("US gallons", "US gal", 3.785411784m), new("Millilitres", "ml", 0.001m), new("Cubic metres", "m³", 1000m),
            new("Cups", "250 ml", 0.25m), new("Tablespoons", "15 ml", 0.015m), new("Teaspoons", "5 ml", 0.005m),
            new("UK gallons", "UK gal", 4.54609m), new("UK pints", "UK pt", 0.56826125m), new("US fluid ounces", "US fl oz", 0.0295735295625m),
        ],
        // Kelvin is the base: what a degree is worth, and where its nought sits.
        Measure.Temperature =>
        [
            new("Celsius", "°C", 1m, 273.15m), new("Fahrenheit", "°F", 5m / 9m, 459.67m * 5m / 9m), new("Kelvin", "K", 1m),
        ],
        Measure.Speed =>
        [
            new("Kilometres an hour", "km/h", 1m), new("Miles an hour", "mph", 1.609344m), new("Metres a second", "m/s", 3.6m), new("Knots", "kn", 1.852m),
        ],
        Measure.FileSize =>
        [
            new("Megabytes", "MB", 1_000_000m), new("Gigabytes", "GB", 1_000_000_000m), new("Bytes", "B", 1m), new("Kilobytes", "KB", 1000m),
            new("Terabytes", "TB", 1_000_000_000_000m), new("Megabits", "Mbit", 125_000m),
        ],
        _ => [],
    };

    /// <summary>An amount in another unit of the same measure; null when the number is too big to work with.</summary>
    public static decimal? Convert(decimal value, Unit from, Unit to)
    {
        if (from == to)
            return value;
        try
        {
            return (value * from.Factor + from.Offset - to.Offset) / to.Factor;
        }
        catch (OverflowException)
        {
            return null;
        }
    }

    /// <summary>
    /// An answer to read: thousands apart, and as many decimals as it takes to say something, so 1 mm in miles isn't
    /// nought and 3 km in metres isn't 3 000.0000.
    /// </summary>
    public static string Show(decimal value)
    {
        var size = Math.Abs(value);
        var places = size >= 100 ? 2 : size >= 1 ? 4 : 6;
        while (places < 15 && size > 0 && Math.Round(size, places) < (decimal)Math.Pow(10, -places) * 100)
            places++;
        var shown = Math.Round(value, places, MidpointRounding.AwayFromZero);
        return shown.ToString("#,0." + new string('#', places), CultureInfo.InvariantCulture).Replace(',', '\u00a0');
    }
}
