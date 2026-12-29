using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Documents;
using Webignite.Core.Xero;
using Webignite.Xero;

namespace Webignite.Desktop.ViewModels;

/// <summary>Recording a payment against the invoice in Xero, only when clicked here.</summary>
public partial class DocumentEditorViewModel
{
    public ObservableCollection<XeroBankAccount> BankAccounts { get; } = [];

    [ObservableProperty]
    public partial bool RecordingPayment { get; set; }

    [ObservableProperty]
    public partial string PaymentAmountText { get; set; } = "";

    [ObservableProperty]
    public partial DateTime? PaymentDay { get; set; }

    [ObservableProperty]
    public partial XeroBankAccount? PaymentAccount { get; set; }

    /// <summary>For one made here: anything paid over what is owed is held as credit for the client instead of refused.</summary>
    [ObservableProperty]
    public partial bool KeepExtraAsCredit { get; set; }

    /// <summary>Credit the client has with us that could go on this invoice made here, worked out when the payment form opens.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCreditToUse), nameof(UseCreditText), nameof(PaymentHint))]
    public partial decimal CreditToUse { get; set; }

    public bool HasCreditToUse => CreditToUse > 0;
    public string UseCreditText => $"Use {Shown(CreditToUse)} credit";

    /// <summary>What Record a payment does, by where the invoice is paid off.</summary>
    public string PaymentTip => IsIssued ? "Records money the client paid against this invoice." : "Records money the client paid against this invoice in Xero.";

    public bool CanRecordPayment => stored is not null && (UsesXero && InvoicePayments.CanRecord(stored) || OwnInvoicing.CanRecord(stored)) && !XeroBusy && !RecordingPayment;

    public string PaymentHint => stored is null ? ""
        : IsIssued ? $"{Shown(OwnInvoicing.Due(stored))} is still owed. It's recorded here against this invoice."
            + (HasCreditToUse ? $" {stored.Document.Customer.Name} has credit with you from paying more before; Use credit sets it against this." : "")
        : $"{Shown(InvoicePayments.Due(stored))} is still owed. It's recorded in Xero against this invoice.";

    public string PaymentTitle => IsIssued ? "Record a payment" : "Record a payment in Xero";

    /// <summary>The payments recorded here against this invoice, each with a way to take it off again.</summary>
    public IReadOnlyList<PaymentRow> PaymentRows => stored is { Own: { } own } && stored.Document.Kind == DocumentKind.Invoice
        ? [.. own.Payments.Select(p => new PaymentRow($"Paid {p.Date:d MMM yyyy}: {Shown(p.Amount)}" + (p.Note is { } note ? $", {note}" : ""), own.Voided is null, () => TakeOffPayment(p)))]
        : [];
    public bool HasPayments => PaymentRows.Count > 0;

    /// <summary>A payment under the invoice: what it says, and Take off for one recorded by mistake.</summary>
    public sealed partial class PaymentRow(string text, bool canTakeOff, Action takeOff)
    {
        public string Text => text;
        public bool CanTakeOff => canTakeOff;

        [RelayCommand]
        private void TakeOff() => takeOff();
    }

    private void TakeOffPayment(OwnPayment payment)
    {
        if (stored is null)
            return;
        var id = stored.Id;
        var removed = services.Documents.TakeOffPayment(id, payment);
        stored = services.Documents.Get(id) ?? stored;
        AfterOwnChange();
        if (removed is null)
        {
            ShowXero("That payment is off already.", problem: true);
            return;
        }
        ShowXero($"{Shown(payment.Amount)} taken off. {Shown(OwnInvoicing.Due(stored))} is still owed.", problem: false);
        services.OfferUndo($"Took {Shown(payment.Amount)} off {OwnInvoicing.NumberOf(stored) ?? "the invoice"}", () =>
        {
            services.Documents.PutBackMoney(removed, DateTimeOffset.Now);
            if (stored?.Id != id)
                return;
            stored = services.Documents.Get(id) ?? stored;
            ShowXero($"{Shown(payment.Amount)} put back.", problem: false);
            AfterOwnChange();
        });
    }

    partial void OnRecordingPaymentChanged(bool value) => OnPropertyChanged(nameof(CanRecordPayment));

    [RelayCommand]
    private async Task StartPayment()
    {
        if (stored is null)
            return;
        PaymentAmountText = (IsIssued ? OwnInvoicing.Due(stored) : InvoicePayments.Due(stored)).ToString("0.00", CultureInfo.CurrentCulture);
        PaymentDay = DateTime.Today;
        PaymentNote = "";
        KeepExtraAsCredit = false;
        CreditToUse = IsIssued ? ClientCredit.ToUse(stored, services.Documents.CreditHeld(stored.Document.Customer.Name, stored.Document.CompanyId, Money.CurrencyOf(stored.Document.Currency)), DateOnly.FromDateTime(DateTime.Today)) : 0;
        RecordingPayment = true;
        if (IsIssued || BankAccounts.Count > 0 || services.XeroApiFor(CompanyIdNow) is not { } api)
            return;
        try
        {
            foreach (var account in await api.BankAccountsAsync())
                BankAccounts.Add(account);
            PaymentAccount = BankAccounts.FirstOrDefault(a => a.Id == services.Settings.Xero.PaymentAccountId)
                ?? (BankAccounts.Count == 1 ? BankAccounts[0] : null);
        }
        catch (Exception e) when (e is XeroException or HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            ShowXero("Couldn't read the bank accounts from Xero: " + e.Message, problem: true);
        }
    }

    [RelayCommand]
    private void CancelPayment() => RecordingPayment = false;

    /// <summary>Sets the client's credit against this invoice made here: a payment from credit, with no money in.</summary>
    [RelayCommand]
    private void UseCredit()
    {
        if (stored is null || !IsIssued)
            return;
        // Against what is paid now, not when this opened, so the amount said is what the credit paid.
        stored = services.Documents.Get(stored.Id) ?? stored;
        var before = OwnInvoicing.Paid(stored);
        var used = services.Documents.UseCredit(stored.Id, DateOnly.FromDateTime(DateTime.Today), DateTimeOffset.Now);
        if (used is null || OwnInvoicing.Paid(used) == before)
        {
            ShowXero("The credit couldn't be used: it may have been used or paid back meanwhile.", problem: true);
            return;
        }
        stored = used;
        RecordingPayment = false;
        var amount = OwnInvoicing.Paid(used) - before;
        ShowXero(used.Settled?.As == Settlement.Paid
            ? $"{Shown(amount)} of credit used. {used.Own!.Number} is paid."
            : $"{Shown(amount)} of credit used. {Shown(OwnInvoicing.Due(used))} is still owed.", problem: false);
        AfterOwnChange();
    }

    [RelayCommand]
    private Task RecordPayment()
    {
        if (stored is null)
            return Task.CompletedTask;
        var amount = Money.Parse(PaymentAmountText);
        DateOnly? day = PaymentDay is { } d ? DateOnly.FromDateTime(d) : null;
        if (IsIssued)
        {
            RecordOwnPayment(amount, day);
            return Task.CompletedTask;
        }
        if (InvoicePayments.Check(stored, amount, day, PaymentAccount?.Id, DateOnly.FromDateTime(DateTime.Today)) is { } problem)
        {
            ShowXero(problem, problem: true);
            return Task.CompletedTask;
        }
        var account = PaymentAccount!;
        services.Settings.Xero = services.Settings.Xero with { PaymentAccountId = account.Id };
        RecordingPayment = false;
        return Correct(async corrections =>
        {
            stored = await corrections.RecordPaymentAsync(stored!, amount!.Value, day!.Value, account.Id);
            return stored.Settled?.As == Settlement.Paid
                ? $"{Shown(amount.Value)} recorded into {account.Name}. {stored.Xero.Number} is paid."
                : $"{Shown(amount.Value)} recorded into {account.Name}. {Shown(InvoicePayments.Due(stored))} is still owed.";
        });
    }

    /// <summary>An amount in this document's own currency, as its PDF shows it.</summary>
    private string Shown(decimal amount) => Money.Show(amount, stored?.Document.Currency);
}
