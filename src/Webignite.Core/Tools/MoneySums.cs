using Webignite.Core.Documents;

namespace Webignite.Core.Tools;

/// <summary>An amount split by VAT: without it, the VAT, and with it. The three always add up to the cent.</summary>
public sealed record VatSplit(decimal Excluding, decimal Vat, decimal Including);

/// <summary>What something costs and sells for: the profit, and that profit as a share of the cost (markup) and of the price (margin), in percent.</summary>
public sealed record PriceSum(decimal Cost, decimal Price, decimal Profit, decimal Markup, decimal Margin);

/// <summary>A loan paid back in equal monthly amounts.</summary>
public sealed record LoanSum(decimal Monthly, decimal Total, decimal Interest);

/// <summary>
/// The money calculators' sums: VAT on or off, markup and margin, a loan's repayments and what to charge per hour.
/// Each gives null when its figures can't be worked with (no hours, a margin of 100%), never a wrong answer.
/// </summary>
public static class MoneySums
{
    /// <summary>VAT added to an amount that doesn't have it yet.</summary>
    public static VatSplit? AddVat(decimal excluding, decimal rate)
    {
        if (rate is < 0 or > 100)
            return null;
        var net = Money.Cents(excluding);
        var vat = Money.Cents(net * rate / 100);
        return new VatSplit(net, vat, net + vat);
    }

    /// <summary>VAT taken out of an amount that already has it.</summary>
    public static VatSplit? TakeOffVat(decimal including, decimal rate)
    {
        if (rate is < 0 or > 100)
            return null;
        var gross = Money.Cents(including);
        var net = Money.Cents(gross / (1 + rate / 100));
        return new VatSplit(net, gross - net, gross);
    }

    /// <summary>The price for a cost with a markup on it: 100 with 25% is 125.</summary>
    public static PriceSum? FromMarkup(decimal cost, decimal markup) =>
        cost <= 0 || markup is < 0 or > 100_000 ? null : Priced(cost, cost * (1 + markup / 100));

    /// <summary>The price that leaves a margin: 100 with a 20% margin is 125.</summary>
    public static PriceSum? FromMargin(decimal cost, decimal margin) =>
        cost <= 0 || margin is < 0 or >= 100 ? null : Priced(cost, cost / (1 - margin / 100));

    /// <summary>The markup and margin in a price that is already set. Below cost they are a loss, and negative.</summary>
    public static PriceSum? FromPrice(decimal cost, decimal price) => cost <= 0 || price <= 0 ? null : Priced(cost, price);

    private static PriceSum Priced(decimal cost, decimal price)
    {
        var c = Money.Cents(cost);
        var p = Money.Cents(price);
        // A cost of under half a cent has nothing to measure the profit against.
        return new PriceSum(c, p, p - c, c == 0 ? 0 : (p - c) / c * 100, p == 0 ? 0 : (p - c) / p * 100);
    }

    /// <summary>The longest loan worked out, in months: fifty years.</summary>
    public const int MostMonths = 600;

    /// <summary>
    /// The monthly repayment on a loan, with interest added each month on what is still owed, as banks here quote it.
    /// Without interest it is the amount shared over the months.
    /// </summary>
    public static LoanSum? Loan(decimal amount, decimal yearlyRate, int months)
    {
        if (amount is <= 0 or > 1_000_000_000_000m || yearlyRate is < 0 or > 1000 || months is < 1 or > MostMonths)
            return null;
        decimal monthly;
        if (yearlyRate == 0)
            monthly = amount / months;
        else
        {
            var rate = (double)yearlyRate / 1200;
            monthly = (decimal)((double)amount * rate / (1 - Math.Pow(1 + rate, -months)));
        }
        monthly = Money.Cents(monthly);
        var total = Money.Cents(monthly * months);
        // Rounding the repayment to the cent can leave the total a few cents under the loan; there is no negative interest.
        return new LoanSum(monthly, total, Math.Max(0, total - amount));
    }

    /// <summary>
    /// What to charge per hour to take home an amount a month: the tax set aside on it and the month's costs are added,
    /// and the year's total is shared over the hours that can be billed once the weeks off are taken out.
    /// </summary>
    public static decimal? Hourly(decimal takeHome, decimal costs, decimal taxPercent, decimal hoursAWeek, decimal weeksOff)
    {
        if (takeHome < 0 || costs < 0 || takeHome + costs <= 0 || taxPercent is < 0 or >= 100 || hoursAWeek is <= 0 or > 168 || weeksOff is < 0 or >= 52)
            return null;
        return Money.Cents(MonthToInvoice(takeHome, costs, taxPercent) * 12 / ((52 - weeksOff) * hoursAWeek));
    }

    /// <summary>What has to be invoiced a month, on average, to take that home after costs and the tax set aside.</summary>
    public static decimal MonthToInvoice(decimal takeHome, decimal costs, decimal taxPercent) => Money.Cents(takeHome / (1 - taxPercent / 100) + costs);
}
