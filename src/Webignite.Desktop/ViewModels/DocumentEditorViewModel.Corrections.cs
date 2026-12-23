using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Documents;
using Webignite.Services;
using Webignite.Xero;

namespace Webignite.Desktop.ViewModels;

/// <summary>Putting an invoice right in Xero: a credit note drafted there, or voiding it, only when clicked here.</summary>
public partial class DocumentEditorViewModel
{
    [ObservableProperty]
    public partial bool Crediting { get; set; }

    [ObservableProperty]
    public partial string CreditAmountText { get; set; } = "";

    [ObservableProperty]
    public partial string CreditReason { get; set; } = "";

    public bool CanVoid => stored is not null && (UsesXero && InvoiceCorrections.CanVoid(stored) || OwnInvoicing.CanVoid(stored)) && !XeroBusy && DepositLock is null;

    /// <summary>Why this deposit invoice can't be voided or credited: a final invoice already takes it off. Null otherwise.</summary>
    public string? DepositLock => stored is { DepositFor: not null } ? Deposits.Locked(stored, services.Documents.List(DocumentKind.Invoice)) : null;
    public string VoidLabel => stored is null ? "" : IsIssued ? "Void" : InvoiceCorrections.VoidLabel(stored);
    public string VoidYes => stored is null ? "" : IsIssued ? OwnInvoicing.VoidYes : InvoiceCorrections.VoidYes(stored);
    public string VoidQuestion => stored is null ? "" : IsIssued ? OwnInvoicing.VoidQuestion(stored) : InvoiceCorrections.VoidQuestion(stored);
    public bool CanCredit => stored is not null && (UsesXero && InvoiceCorrections.CanCredit(stored) || OwnInvoicing.CanCredit(stored)) && !XeroBusy && !Crediting && DepositLock is null;

    public string CreditHint => stored is null ? ""
        : IsIssued ? $"Leave the amount empty to credit all {Shown(OwnInvoicing.Due(stored))} still owed. It gets the next credit note number and takes the amount off what's owed."
        : $"Leave the amount empty to credit all {Shown(InvoiceCorrections.Creditable(stored))} left. It goes into Xero as a draft for you to approve and allocate there.";

    public string CreditButtonText => IsIssued ? "Make the credit note" : "Draft credit note in Xero";
    public string CreditTitle => IsIssued ? "Make a credit note" : "Draft a credit note in Xero";
    public string CreditStartText => IsIssued ? "Make a credit note" : "Draft a credit note";

    public IReadOnlyList<string> CreditNotesText => stored is null ? []
        : IsIssued ? [.. stored.Own!.Credits.Select(c => $"Credit note {c.Number}, {c.Date:d MMM yyyy}: {Shown(c.Amount)}" + (c.Reason is { } why ? $", {why}" : ""))]
        : InvoiceCorrections.Describe(stored, TimeZoneInfo.Local);
    public bool HasCreditNotes => CreditNotesText.Count > 0;

    /// <summary>The credit notes as lines; one drafted in Xero is a link that opens it there.</summary>
    public IReadOnlyList<CreditNoteRow> CreditNoteRows => stored is null || IsIssued
        ? [.. CreditNotesText.Select(t => new CreditNoteRow(t, null))]
        : [.. stored.CreditNotes.Zip(CreditNotesText, (c, t) => new CreditNoteRow(t, UsesXero ? c.Id : null))];

    /// <summary>A credit note under the invoice: what it says, and its id in Xero when it was drafted there.</summary>
    public sealed partial class CreditNoteRow(string text, string? xeroId)
    {
        public string Text => text;
        public bool InXero => xeroId is not null;
        public bool NotInXero => xeroId is null;

        [RelayCommand]
        private Task Open() => xeroId is { } id
            ? AppServices.OpenInBrowser(new Uri("https://go.xero.com/AccountsReceivable/ViewCreditNote.aspx?creditNoteID=" + Uri.EscapeDataString(id)))
            : Task.CompletedTask;
    }

    partial void OnCreditingChanged(bool value) => OnPropertyChanged(nameof(CanCredit));

    /// <summary>
    /// The yes to voiding. The Void button asks first in a flyout on it (Controls/ConfirmFlyout), and only its
    /// "Yes, void it" button runs this: nothing else voids an invoice.
    /// </summary>
    [RelayCommand]
    private Task ConfirmVoid()
    {
        if (DepositLock is { } locked)
        {
            ShowXero(locked, problem: true);
            return Task.CompletedTask;
        }
        if (IsIssued)
        {
            OwnChange(s => OwnInvoicing.Void(s, DateTimeOffset.Now), s => $"{s.Own!.Number} is void and no longer owed.");
            return Task.CompletedTask;
        }
        // What the question said, delete the draft or void it, as the person saw it: Xero may have moved on since.
        var agreedToDelete = stored is not null && InvoiceCorrections.IsXeroDraft(stored);
        return Correct(async corrections =>
        {
            stored = await corrections.VoidAsync(stored!, agreedToDelete);
            return stored.Settled?.As == Settlement.Deleted ? "Deleted in Xero." : $"{stored.Xero.Number} is void in Xero and no longer owed.";
        });
    }

    [RelayCommand]
    private void StartCredit()
    {
        CreditAmountText = "";
        CreditReason = "";
        Crediting = true;
    }

    [RelayCommand]
    private void CancelCredit() => Crediting = false;

    /// <summary>A credit note made here, its number from the sync server while signed in, as quotes' and invoices' are.</summary>
    private async Task OwnCredit(decimal? amount, string? why)
    {
        if (stored is null)
            return;
        Crediting = false;
        XeroBusy = true;
        GivenNumber given;
        try
        {
            given = await services.Numbers.AskAsync(SharedNumbers.CreditNotes, null, OwnInvoicing.NextCreditNumber(services.Documents.List()), SharedNumbers.CreditFor(stored));
        }
        finally
        {
            XeroBusy = false;
        }
        if (!given.NumberHere && given.Number is null)
        {
            ShowXero(given.Problem ?? NumberGiver.NoSignal, problem: true);
            return;
        }
        var all = services.Documents.List();
        OwnChange(s => OwnInvoicing.Credit(s, amount, why, DateOnly.FromDateTime(DateTime.Today), all, DateTimeOffset.Now, given.Number),
            s => $"Credit note {s.Own!.Credits[^1].Number} for {Shown(s.Own.Credits[^1].Amount)} is made. "
                + (OwnInvoicing.Due(s) > 0 ? $"{Shown(OwnInvoicing.Due(s))} is still owed." : "Nothing is owed now."));
    }

    [RelayCommand]
    private Task DraftCredit()
    {
        decimal? amount = null;
        if (!string.IsNullOrWhiteSpace(CreditAmountText))
        {
            amount = Money.Parse(CreditAmountText);
            if (amount is null)
            {
                ShowXero("Type the amount as a number, like 500 or 1 250.50.", problem: true);
                return Task.CompletedTask;
            }
        }
        if (IsIssued)
        {
            if (stored is not null && OwnInvoicing.CheckCredit(stored, amount) is { } ownProblem)
            {
                ShowXero(ownProblem, problem: true);
                return Task.CompletedTask;
            }
            return OwnCredit(amount, CreditReason);
        }
        if (stored is not null && InvoiceCorrections.CheckAmount(stored, amount) is { } problem)
        {
            ShowXero(problem, problem: true);
            return Task.CompletedTask;
        }
        if (services.Settings.Xero.AccountCode is not { } account)
        {
            ShowXero("Pick the sales account in Settings first.", problem: true);
            return Task.CompletedTask;
        }
        var reason = CreditReason;
        var target = new XeroTarget(account, CompanyBilling.XeroTaxType(PickedCompany, stored!.Document), BrandingThemeId: services.Settings.Xero.BrandingThemeId);
        Crediting = false;
        return Correct(async corrections =>
        {
            stored = await corrections.DraftCreditNoteAsync(stored!, amount, reason, target);
            var note = stored.CreditNotes[^1];
            return $"Credit note {note.Number} for {Shown(note.Amount)} is a draft in Xero. Approve it there and allocate it to {stored.Xero.Number}.";
        });
    }

    /// <summary>A file was picked to attach: show it on the online invoice too when this is ticked.</summary>
    [ObservableProperty]
    public partial bool AttachOnline { get; set; }

    public bool CanAttach => UsesXero && stored is not null && DocumentAttachments.CanAttach(stored) && !XeroBusy;
    public IReadOnlyList<string> AttachmentsText => stored is null ? [] : DocumentAttachments.Describe(stored);
    public bool HasAttachments => AttachmentsText.Count > 0;

    /// <summary>Attaches the file picked on the page to the quote or invoice in Xero.</summary>
    public Task AttachAsync(string path) => Correct(async corrections =>
    {
        var name = Path.GetFileName(path);
        var info = new FileInfo(path);
        if (DocumentAttachments.Check(name, info.Length) is { } problem)
            throw new XeroException(problem);
        var content = await File.ReadAllBytesAsync(path);
        stored = await corrections.AttachAsync(stored!, name, content, AttachOnline);
        return Kind == DocumentKind.Invoice && AttachOnline
            ? $"{name} is attached in Xero and shown on the online invoice."
            : $"{name} is attached in Xero.";
    });

    private async Task Correct(Func<XeroCorrections, Task<string>> step)
    {
        if (stored is null || services.XeroCorrectionsFor(CompanyIdNow) is not { } corrections)
        {
            ShowXero("Connect Xero in Settings first.", problem: true);
            return;
        }
        stored = services.Documents.Get(stored.Id) ?? stored;
        XeroBusy = true;
        ShowXero("Talking to Xero…", problem: false);
        try
        {
            ShowXero(await step(corrections), problem: false);
        }
        catch (Exception e) when (e is XeroException or HttpRequestException or TaskCanceledException or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            stored = services.Documents.Get(stored.Id) ?? stored;
            ShowXero("Couldn't do it in Xero: " + e.Message, problem: true);
        }
        finally
        {
            XeroBusy = false;
            RefreshXero();
        }
    }
}
