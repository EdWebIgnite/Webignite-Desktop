using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core;
using Webignite.Core.Clients;
using Webignite.Core.Documents;
using Webignite.Core.Projects;

namespace Webignite.Desktop.ViewModels;

// The top of a client's page as the hub: their money at a glance.
public partial class ClientDetailViewModel
{
    [ObservableProperty] public partial bool ShowMoney { get; set; }
    [ObservableProperty] public partial string OwesText { get; set; } = "";
    [ObservableProperty] public partial string OverdueText { get; set; } = "";
    [ObservableProperty] public partial bool HasOverdue { get; set; }
    [ObservableProperty] public partial string PaidThisYearText { get; set; } = "";
    [ObservableProperty] public partial string InvoicedThisYearText { get; set; } = "";
    [ObservableProperty] public partial string PaysInText { get; set; } = "";
    [ObservableProperty] public partial string TaxYearText { get; set; } = "";

    private void LoadMoney(IReadOnlyList<StoredDocument> theirs)
    {
        // Each currency on its own, as they can't be added together.
        var money = ClientMoney.For(theirs, Today);
        var each = theirs.GroupBy(d => Money.CurrencyOf(d.Document.Currency)).Select(g => (Figures: ClientMoney.For(g, Today), Currency: (string?)g.Key)).ToList();
        string Sum(Func<ClientMoneyFigures, decimal> pick) => Money.ShowSum(each.Select(e => (pick(e.Figures), e.Currency)));
        OwesText = Sum(m => m.Owed);
        HasOverdue = money.Overdue > 0;
        OverdueText = HasOverdue ? $"{Sum(m => m.Overdue)} of it overdue" : money.Owed > 0 ? "None of it overdue" : "Nothing owed";
        PaidThisYearText = Sum(m => m.PaidThisYear);
        InvoicedThisYearText = Sum(m => m.InvoicedThisYear);
        PaysInText = money.DaysToPay is null ? "Nothing paid yet to go by" : ClientMoney.PaysIn(money.DaysToPay);
        TaxYearText = $"Since {Dates.TaxYear(Today).From.ToString("d MMM yyyy")}";
        LoadCredit();
        ShowMoney = theirs.Any(d => d.Document.Kind == DocumentKind.Invoice) || HasCredit;
    }

    // Credit held for them: what they paid over an invoice, until it goes on their next invoice or is paid back.

    /// <summary>What is held, a line for each company it is with and each currency, as it is used and paid back on its own.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCredit))]
    public partial IReadOnlyList<CreditRow> Credits { get; set; } = [];

    public bool HasCredit => Credits.Count > 0;

    // The one being paid back.
    private HeldCredit? refunding;

    [ObservableProperty] public partial bool RefundingCredit { get; set; }
    [ObservableProperty] public partial string RefundAmountText { get; set; } = "";
    [ObservableProperty] public partial DateTime? RefundDay { get; set; }
    [ObservableProperty] public partial string RefundProblem { get; set; } = "";

    private void LoadCredit()
    {
        var held = isNew ? [] : services.Documents.CreditByCompany(client.Name);
        Credits = [.. held.Select(h => new CreditRow(h, h.CompanyId is { } id && services.Settings.Companies.Companies.Count > 1
            ? Webignite.Core.People.WhoFor.Of(services.Settings.Companies, id)?.Name : null, StartRefund))];
    }

    private void StartRefund(HeldCredit held)
    {
        refunding = held;
        RefundAmountText = held.Amount.ToString("0.00", System.Globalization.CultureInfo.CurrentCulture);
        RefundDay = DateTime.Today;
        RefundProblem = "";
        RefundingCredit = true;
    }

    [RelayCommand]
    private void CancelRefund() => RefundingCredit = false;

    /// <summary>Records credit paid back to them: money out, taken off what is held, not an expense of the business.</summary>
    [RelayCommand]
    private void Refund()
    {
        if (refunding is not { } held)
            return;
        DateOnly? day = RefundDay is { } d ? DateOnly.FromDateTime(d) : null;
        var (entry, problem) = services.Documents.RefundCredit(client.Name, Money.Parse(RefundAmountText), day, held.CompanyId, DateTimeOffset.Now, held.Currency);
        if (entry is null)
        {
            RefundProblem = problem ?? "";
            return;
        }
        RefundingCredit = false;
        LoadCredit();
        services.ShowNote?.Invoke("Paid back", $"{Money.Show(entry.Amount, held.Currency)} paid back to {client.Name} is recorded under Money.", null);
    }
}

/// <summary>Credit held for a client with one company, and the button that pays it back.</summary>
public sealed partial class CreditRow(HeldCredit held, string? company, Action<HeldCredit> refund)
{
    public string Text => $"{Money.Show(held.Amount, held.Currency)} credit held for them{(company is null ? "" : " with " + company)}, from paying more than they owed. "
        + "Use it on their next invoice (Record payment, Use credit), or pay it back.";

    [RelayCommand]
    private void Refund() => refund(held);
}
