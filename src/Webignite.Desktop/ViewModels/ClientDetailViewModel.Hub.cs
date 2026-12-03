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
        var money = ClientMoney.For(theirs, Today);
        OwesText = Money.Show(money.Owed);
        HasOverdue = money.Overdue > 0;
        OverdueText = HasOverdue ? $"{Money.Show(money.Overdue)} of it overdue" : money.Owed > 0 ? "None of it overdue" : "Nothing owed";
        PaidThisYearText = Money.Show(money.PaidThisYear);
        InvoicedThisYearText = Money.Show(money.InvoicedThisYear);
        PaysInText = money.DaysToPay is null ? "Nothing paid yet to go by" : ClientMoney.PaysIn(money.DaysToPay);
        TaxYearText = $"Since {Dates.TaxYear(Today).From.ToString("d MMM yyyy")}";
        LoadCredit();
        ShowMoney = theirs.Any(d => d.Document.Kind == DocumentKind.Invoice) || HasCredit;
    }

    // Credit held for them: what they paid over an invoice, until it goes on their next invoice or is paid back.

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCredit), nameof(CreditText))]
    public partial decimal CreditHeld { get; set; }

    public bool HasCredit => CreditHeld > 0;

    public string CreditText =>
        $"{Money.Show(CreditHeld)} credit held for them, from paying more than they owed. Use it on their next invoice (Record payment, Use credit), or pay it back.";

    [ObservableProperty] public partial bool RefundingCredit { get; set; }
    [ObservableProperty] public partial string RefundAmountText { get; set; } = "";
    [ObservableProperty] public partial DateTime? RefundDay { get; set; }
    [ObservableProperty] public partial string RefundProblem { get; set; } = "";

    private void LoadCredit() => CreditHeld = isNew ? 0 : services.Documents.CreditHeld(client.Name, null);

    [RelayCommand]
    private void StartRefund()
    {
        RefundAmountText = CreditHeld.ToString("0.00", System.Globalization.CultureInfo.CurrentCulture);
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
        DateOnly? day = RefundDay is { } d ? DateOnly.FromDateTime(d) : null;
        var (entry, problem) = services.Documents.RefundCredit(client.Name, Money.Parse(RefundAmountText), day, null, DateTimeOffset.Now);
        if (entry is null)
        {
            RefundProblem = problem ?? "";
            return;
        }
        RefundingCredit = false;
        LoadCredit();
        services.ShowNote?.Invoke("Paid back", $"{Money.Show(entry.Amount)} paid back to {client.Name} is recorded under Money.", null);
    }
}
