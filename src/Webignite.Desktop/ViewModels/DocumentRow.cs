using Webignite.Core.Documents;

namespace Webignite.Desktop.ViewModels;

/// <summary>One line in the quotes or invoices list.</summary>
public sealed record DocumentRow(StoredDocument Stored, DateOnly Today)
{
    public string Number => OwnInvoicing.NumberOf(Stored) ?? "No number yet";
    public string Customer => string.IsNullOrWhiteSpace(Stored.Document.Customer.Name) ? "No customer yet" : Stored.Document.Customer.Name;
    public string CustomerName => Stored.Document.Customer.Name ?? "";
    public bool IsQuote => Stored.Document.Kind == DocumentKind.Quote;
    public bool InXero => Stored.Xero.Id is { Length: > 0 };
    /// <summary>Never been in Xero, so it can be deleted here.</summary>
    public bool CanDelete => Approvals.CanDeleteHere(Stored);

    public string DeleteTip => Approvals.DeleteTip(Stored, UsesXero);

    /// <summary>Made final here with nothing paid or credited: the menu's Void, which asks first.</summary>
    public bool CanVoid => OwnInvoicing.CanVoid(Stored);

    public string VoidQuestion => CanVoid ? OwnInvoicing.VoidQuestion(Stored) : "";
    public bool HasNumber => OwnInvoicing.NumberOf(Stored) is { Length: > 0 };
    public string Date => Stored.Document.Date?.ToString("d MMM yyyy") ?? "";
    public string Total => Money.Show(Stored.Document.Total ?? 0, Stored.Document.Currency);

    /// <summary>Which company it is from, while the list shows them all; null otherwise, so nothing is built for it.</summary>
    public CompanyBadge? Badge { get; init; }

    /// <summary>The quiet second line: reference, and when it was paid or is due.</summary>
    public string Detail => DocumentHeadline.Detail(Stored, Today);
    public bool HasDetail => Detail.Length > 0;

    /// <summary>Waiting for you to approve it: an orange dot.</summary>
    public bool IsWaiting => Stored.Status == DocumentStatus.AwaitingApproval;

    public string Status => Receivables.StatusText(Stored, Today);

    /// <summary>Paid or accepted, or in Xero before Xero has been read for payments: shown in green.</summary>
    public bool IsDone => Receivables.IsDone(Stored, Today);

    /// <summary>Past its due date with money still owed: shown in red.</summary>
    public bool IsOverdue => Receivables.IsOverdue(Stored, Today);

    /// <summary>What's still owed, for part-paid invoices.</summary>
    public string? Owing => (Stored.Xero.AmountPaid > 0 || OwnInvoicing.Paid(Stored) + OwnInvoicing.Credited(Stored) > 0) && Receivables.Outstanding(Stored) > 0
        ? Money.Show(Receivables.Outstanding(Stored), Stored.Document.Currency) + " still owed" : null;

    public bool IsInXero => Stored.Status is DocumentStatus.InXero or DocumentStatus.Issued;

    /// <summary>The customer is one of the clients, so the menu can open them and mail them; set by the list.</summary>
    public bool HasClient { get; init; }

    /// <summary>Made in Webignite and made final (not voided): it is emailed with Webignite's own PDF.</summary>
    public bool IsOwnIssued => Stored.Status == DocumentStatus.Issued && Stored.Own is { Voided: null };

    /// <summary>Quotes and invoices are being made in Webignite (Settings) and this one is still a draft here.</summary>
    public bool OwnMode { get; init; }

    /// <summary>Whether Xero is used: off, one from Xero is history, not emailed or opened there. Set by the list.</summary>
    public bool UsesXero { get; init; } = true;

    /// <summary>The menu's Open in Xero.</summary>
    public bool ShowOpenInXero => InXero && UsesXero;

    /// <summary>The menu's Email it: in Xero, or made final here, the mail opens with its PDF.</summary>
    public bool CanEmail => InXero && UsesXero || IsOwnIssued;

    /// <summary>A draft here while quotes and invoices are made in Webignite: Make final and email, as the editor's button.</summary>
    public bool CanIssueAndEmail => OwnMode && !InXero && Stored.Status is DocumentStatus.Draft or DocumentStatus.AwaitingApproval;

    /// <summary>An overdue invoice, in Xero or made here: the menu offers a reminder to draft.</summary>
    public bool CanChase => !IsQuote && (InXero || IsOwnIssued) && IsOverdue;

    /// <summary>An invoice with money still owed that a payment can be recorded against (only from Record payment).</summary>
    public bool CanRecordPayment => !IsQuote && (UsesXero && InvoicePayments.CanRecord(Stored) || OwnInvoicing.CanRecord(Stored));
}
