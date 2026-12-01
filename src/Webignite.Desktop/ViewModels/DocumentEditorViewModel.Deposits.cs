using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Documents;

namespace Webignite.Desktop.ViewModels;

// Deposits on a quote, while quotes and invoices are made here (Deposits in Core): Bill a deposit makes a deposit
// invoice for a share of the quote, and the final invoice made from the quote takes the deposits off what's owed.
public partial class DocumentEditorViewModel
{
    /// <summary>A quote saved here, while quotes and invoices are made in Webignite, that a deposit can be billed on.</summary>
    public bool CanBillDeposit => OwnMode && IsQuote && stored is { } quote && Deposits.CanBill(quote);

    /// <summary>The share to bill, as typed; the one in Settings to begin with.</summary>
    [ObservableProperty]
    public partial string DepositPercentText { get; set; } = "";

    [ObservableProperty]
    public partial string DepositProblem { get; set; } = "";

    /// <summary>What the deposit comes to at the share typed, e.g. "R 4 500.00", or empty when the share isn't a number.</summary>
    public string DepositAmountText => stored is { } quote && Percent(DepositPercentText) is { } percent && Deposits.Check(percent) is null
        ? Money.Show(Money.Cents(quote.Document.NetSubtotal() * percent / 100m) * (1 + (quote.Document.VatRate ?? 0) / 100m), quote.Document.Currency)
        : "";

    partial void OnDepositPercentTextChanged(string value)
    {
        DepositProblem = "";
        OnPropertyChanged(nameof(DepositAmountText));
    }

    /// <summary>The deposits on this invoice's quote, taken off what's owed when it is made final: "Less deposit, INV-0120: R 4 500.00".</summary>
    public string DepositsNote => stored is { FromQuote: { } quoteId, Status: not DocumentStatus.Issued } && OwnMode && services.Documents.Get(quoteId) is { } quote
        && Deposits.On(quote, services.Documents.List()) is { Count: > 0 } deposits
        ? string.Join("\n", deposits.Select(d => $"Less deposit, {OwnInvoicing.NumberOf(d)}: {Money.Show(d.Document.Total ?? 0, d.Document.Currency)}")) + "\nThese come off what's owed when it is made final."
        : "";

    public bool HasDepositsNote => DepositsNote.Length > 0;

    /// <summary>Makes the deposit invoice as a draft and opens it, to check and make final like any other.</summary>
    [RelayCommand]
    private void BillDeposit()
    {
        if (stored is not { } quote || !CanBillDeposit)
            return;
        var percent = Percent(DepositPercentText);
        if (Deposits.Check(percent) is { } problem)
        {
            DepositProblem = problem;
            return;
        }
        if (IsEditable)
            Save();
        // The share typed is offered next time.
        if (percent != documentSettings.DepositPercent)
            services.Settings.Documents = services.Settings.Documents with { DepositPercent = percent!.Value };
        var deposit = services.Documents.Put(Deposits.Make(services.Documents.Get(quote.Id) ?? quote, percent!.Value, services.Settings.Documents, DateOnly.FromDateTime(DateTime.Today)));
        services.Go.Document(deposit);
    }

    private static decimal? Percent(string? typed) =>
        decimal.TryParse(typed?.Trim().TrimEnd('%'), NumberStyles.Number, CultureInfo.CurrentCulture, out var value)
        || decimal.TryParse(typed?.Trim().TrimEnd('%'), NumberStyles.Number, CultureInfo.InvariantCulture, out value) ? value : null;

    // A final invoice from a quote takes the quote's deposits off, as they stand when it is made final.
    private StoredDocument WithDeposits(StoredDocument invoice) =>
        invoice.FromQuote is { } quoteId && services.Documents.Get(quoteId) is { } quote ? Deposits.Take(invoice, quote, services.Documents.List()) : invoice;
}
