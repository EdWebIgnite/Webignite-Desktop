using System.Globalization;

namespace Webignite.Core.Finance;

/// <summary>The scale on the money chart: a round top figure and short amounts for its labels.</summary>
public static class ChartScale
{
    /// <summary>A round top for the scale: 1, 2, 2.5 or 5 times a power of ten, at least R 1 000.</summary>
    public static decimal NiceTop(decimal max)
    {
        if (max <= 1000)
            return 1000;
        var power = (decimal)Math.Pow(10, Math.Floor(Math.Log10((double)max)));
        foreach (var step in new[] { 1m, 2m, 2.5m, 5m, 10m })
            if (step * power >= max)
                return step * power;
        return 10 * power;
    }

    /// <summary>Which of <paramref name="count"/> even columns the point is over, or -1 outside them. The far edge is the last one.</summary>
    public static int ColumnAt(double x, double width, int count) =>
        count <= 0 || !(width > 0) || !(x >= 0) || x > width ? -1 : Math.Min(count - 1, (int)(x / width * count));

    /// <summary>A short amount in the app's currency for a chart's axis: £12k, £1.5k, £800.</summary>
    public static string Short(decimal amount) => Webignite.Core.Documents.Currencies.Short(amount, Webignite.Core.Documents.Money.Currency);
}
