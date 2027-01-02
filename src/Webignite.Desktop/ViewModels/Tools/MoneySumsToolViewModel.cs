using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Documents;
using Webignite.Core.Tools;

namespace Webignite.Desktop.ViewModels;

public enum MoneySumPart { Vat, Markup, Loan, Hourly }

/// <summary>What the markup calculator starts from, beside the cost.</summary>
public enum PriceFrom { Markup, Margin, Price }

/// <summary>A line of an answer: what it is, and the amount, with the one asked for in bold.</summary>
public sealed record SumLine(string Name, string Value, bool Main = false);

/// <summary>
/// The money calculators: VAT on or off, markup and margin, a loan's repayments and what to charge per hour. Answers
/// follow the typing; the sums are <see cref="MoneySums"/>. Every box takes a sum too, such as 3 x 650.
/// </summary>
public sealed partial class MoneySumsToolViewModel : ViewModelBase
{
    public MoneySumsToolViewModel(AppServices services)
    {
        VatRate = Calculator.Plain(services.Settings.Documents.Vat?.Rate ?? VatRules.SouthAfrica);
        WorkOut();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsVat), nameof(IsMarkup), nameof(IsLoan), nameof(IsHourly))]
    public partial MoneySumPart Part { get; set; }

    public bool IsVat => Part == MoneySumPart.Vat;
    public bool IsMarkup => Part == MoneySumPart.Markup;
    public bool IsLoan => Part == MoneySumPart.Loan;
    public bool IsHourly => Part == MoneySumPart.Hourly;

    [RelayCommand]
    private void ShowPart(MoneySumPart part)
    {
        Part = part;
        WorkOut();
    }

    // VAT
    [ObservableProperty] public partial string VatAmount { get; set; } = "";
    [ObservableProperty] public partial string VatRate { get; set; }

    /// <summary>The amount already has VAT in it, which is taken out; otherwise it is added.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VatComesOn))]
    public partial bool VatComesOff { get; set; }

    public bool VatComesOn => !VatComesOff;

    [RelayCommand]
    private void AddVat() => VatComesOff = false;

    [RelayCommand]
    private void TakeOffVat() => VatComesOff = true;

    // Markup and margin
    [ObservableProperty] public partial string Cost { get; set; } = "";
    [ObservableProperty] public partial string PriceValue { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FromMarkup), nameof(FromMargin), nameof(FromPrice), nameof(PriceValueLabel))]
    public partial PriceFrom From { get; set; }

    public bool FromMarkup => From == PriceFrom.Markup;
    public bool FromMargin => From == PriceFrom.Margin;
    public bool FromPrice => From == PriceFrom.Price;

    public string PriceValueLabel => From switch { PriceFrom.Markup => "Markup, %", PriceFrom.Margin => "Margin, %", _ => "Selling price" };

    [RelayCommand]
    private void StartFrom(PriceFrom from) => From = from;

    // Loan
    [ObservableProperty] public partial string LoanAmount { get; set; } = "";
    [ObservableProperty] public partial string LoanRate { get; set; } = "";
    [ObservableProperty] public partial string LoanYears { get; set; } = "";

    // Per hour
    [ObservableProperty] public partial string TakeHome { get; set; } = "";
    [ObservableProperty] public partial string Costs { get; set; } = "";
    [ObservableProperty] public partial string TaxPercent { get; set; } = "25";
    [ObservableProperty] public partial string HoursAWeek { get; set; } = "25";
    [ObservableProperty] public partial string WeeksOff { get; set; } = "5";

    /// <summary>The answer, line by line; empty until there is enough to work with.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLines))]
    public partial IReadOnlyList<SumLine> Lines { get; private set; } = [];

    public bool HasLines => Lines.Count > 0;

    /// <summary>What is still needed, or why it can't be worked out.</summary>
    [ObservableProperty] public partial string Hint { get; private set; } = "";

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is nameof(VatAmount) or nameof(VatRate) or nameof(VatComesOff) or nameof(Cost) or nameof(PriceValue) or nameof(From)
            or nameof(LoanAmount) or nameof(LoanRate) or nameof(LoanYears) or nameof(TakeHome) or nameof(Costs) or nameof(TaxPercent)
            or nameof(HoursAWeek) or nameof(WeeksOff))
            WorkOut();
    }

    private static decimal? Read(string typed) => Calculator.Amount(typed.Trim().TrimEnd('%'));

    private static string Percent(decimal value) =>
        Math.Round(value, 2, MidpointRounding.AwayFromZero).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + "%";

    private void WorkOut()
    {
        try
        {
            (Lines, Hint) = Part switch
            {
                MoneySumPart.Vat => Vat(),
                MoneySumPart.Markup => Price(),
                MoneySumPart.Loan => Loan(),
                _ => Hourly(),
            };
        }
        catch (OverflowException)
        {
            (Lines, Hint) = ([], "That number is too big.");
        }
    }

    private (IReadOnlyList<SumLine>, string) Vat()
    {
        if (Read(VatAmount) is not { } amount)
            return ([], "Type an amount.");
        if (Read(VatRate) is not { } rate || (VatComesOff ? MoneySums.TakeOffVat(amount, rate) : MoneySums.AddVat(amount, rate)) is not { } split)
            return ([], "The VAT rate is a percentage from 0 to 100.");
        return ([new("Without VAT", Money.Show(split.Excluding), VatComesOff), new($"VAT at {Percent(rate)}", Money.Show(split.Vat)),
            new("With VAT", Money.Show(split.Including), !VatComesOff)], "");
    }

    private (IReadOnlyList<SumLine>, string) Price()
    {
        if (Read(Cost) is not { } cost || Read(PriceValue) is not { } value)
            return ([], "Type what it costs you, and the " + From switch { PriceFrom.Markup => "markup.", PriceFrom.Margin => "margin.", _ => "price." });
        var sum = From switch { PriceFrom.Markup => MoneySums.FromMarkup(cost, value), PriceFrom.Margin => MoneySums.FromMargin(cost, value), _ => MoneySums.FromPrice(cost, value) };
        if (sum is null)
            return ([], From == PriceFrom.Margin ? "A margin is under 100%, and the cost more than nothing." : "The cost and the price have to be more than nothing.");
        return ([new("Selling price", Money.Show(sum.Price), !FromPrice), new(sum.Profit < 0 ? "Loss" : "Profit", Money.Show(Math.Abs(sum.Profit)), FromPrice),
            new("Markup, on the cost", Percent(sum.Markup)), new("Margin, of the price", Percent(sum.Margin))], "");
    }

    private (IReadOnlyList<SumLine>, string) Loan()
    {
        if (Read(LoanAmount) is not { } amount || Read(LoanRate) is not { } rate || Read(LoanYears) is not { } years)
            return ([], "Type the amount, the interest a year and how many years.");
        if (years is <= 0 or > MoneySums.MostMonths / 12 || MoneySums.Loan(amount, rate, (int)Math.Round(years * 12, MidpointRounding.AwayFromZero)) is not { } loan)
            return ([], "Check the figures: the years can be up to 50, half years too (1.5).");
        return ([new("Each month", Money.Show(loan.Monthly), true), new("Paid back in all", Money.Show(loan.Total)), new("Of that, interest", Money.Show(loan.Interest))],
            "A bank adds its own fees and insurance, so its figure is a little more.");
    }

    private (IReadOnlyList<SumLine>, string) Hourly()
    {
        if (Read(TakeHome) is not { } home)
            return ([], "Type what you want to take home a month.");
        var costs = Costs.Trim().Length == 0 ? 0 : Read(Costs);
        if (costs is not { } spent || Read(TaxPercent) is not { } tax || Read(HoursAWeek) is not { } hours || Read(WeeksOff) is not { } off
            || MoneySums.Hourly(home, spent, tax, hours, off) is not { } rate)
            return ([], "Check the figures: tax is under 100%, and there have to be hours and weeks left to work.");
        return ([new("Charge per hour", Money.Show(rate), true), new("A day of 8 hours", Money.Show(rate * 8)),
            new("To invoice a month", Money.Show(MoneySums.MonthToInvoice(home, spent, tax)))], "Before VAT. Hours are only those you can bill, not admin.");
    }

    /// <summary>The main figure to the clipboard, plain, to paste into a sheet or a price box.</summary>
    [RelayCommand]
    private async Task Copy(Avalonia.Controls.TopLevel? top)
    {
        if (Lines.FirstOrDefault(l => l.Main) is { } main && Money.Parse(main.Value) is { } value && top?.Clipboard is { } clipboard)
            await Avalonia.Input.Platform.ClipboardExtensions.SetTextAsync(clipboard, Calculator.Plain(value));
    }
}
