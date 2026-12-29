using Webignite.Core.Documents;

namespace Webignite.Core.Xero;

/// <summary>
/// The one switch for Xero (Settings, Xero, Use Xero). Off, Ignis is a billing app on its own: nothing is read from or
/// written to Xero, Xero's buttons and notes are hidden, and quotes and invoices are numbered, sent and paid here
/// (<see cref="OwnInvoicing"/>). Nothing is deleted, so switching it on again carries on where Xero left off.
/// </summary>
public static class XeroSwitch
{
    /// <summary>
    /// Whether Xero is used. Never chosen yet, it is on where Xero was set up (an install from before the switch) and
    /// off on a new one, so a new install starts as a billing app on its own.
    /// </summary>
    public static bool IsOn(bool? chosen, bool setUp) => chosen ?? setUp;

    /// <summary>
    /// A quote or invoice still open in Xero, which Ignis takes over when Xero is switched off: anything paid, voided,
    /// accepted, declined or invoiced is history and is left as it is.
    /// </summary>
    public static bool CanTakeOver(StoredDocument s) =>
        s.Status == DocumentStatus.InXero && s.Own is null && s.Settled is null || HalfWritten(s);

    /// <summary>
    /// A draft that was being written to Xero when it was cut off, so nobody knows whether Xero got it. With Xero off
    /// there is nothing left to check it with, and it would stay locked: Ignis runs it as a draft of its own.
    /// </summary>
    public static bool HalfWritten(StoredDocument s) =>
        s is { Own: null, Settled: null, Status: DocumentStatus.Draft or DocumentStatus.AwaitingApproval, Xero.State: XeroWriteState.Writing or XeroWriteState.Uncertain };

    /// <summary>
    /// The same quote or invoice run by Ignis from now on, its Xero copy kept in <see cref="StoredDocument.FromXero"/>
    /// and Xero told nothing. One approved in Xero is made final here with Xero's number, and what was already paid
    /// on it (Xero's total less what it still says is owed) is recorded as one payment, so what's owed matches Xero.
    /// A draft in Xero becomes a draft here, keeping Xero's number for when it is made final. Null when it isn't open
    /// in Xero.
    /// </summary>
    public static StoredDocument? TakeOver(StoredDocument s, DateTimeOffset now)
    {
        if (!CanTakeOver(s))
            return null;
        if (HalfWritten(s))
            return s with { Xero = new XeroLink { ContactId = s.Xero.ContactId } };
        var number = s.Xero.Number ?? s.Document.Number;
        var link = s.Xero.Id is null ? null : s.Xero;
        var final = !string.IsNullOrWhiteSpace(number) && (s.Delivery.Approved is not null || s.Xero.Status is { } status && !XeroStatuses.IsDraft(status));
        var released = s with
        {
            Xero = new XeroLink(),
            FromXero = link ?? s.FromXero,
            // A change being made to a draft in Xero stays: from now on it is changed here only.
            BeforeChange = null,
            // Made in Xero or not, it is Ignis's own from now on, changed and sent from here.
            Document = s.Document with { Origin = s.Document.Origin == DocumentOrigin.Xero ? DocumentOrigin.New : s.Document.Origin, Number = string.IsNullOrWhiteSpace(number) ? s.Document.Number : number.Trim() },
        };
        if (!final)
            return released with { Status = DocumentStatus.Draft };
        var issued = released with
        {
            Status = DocumentStatus.Issued,
            Own = new OwnIssue { Number = number!.Trim(), Issued = s.Delivery.Approved ?? Dated(s.Document.Date) ?? now },
        };
        if (s.Document.Kind != DocumentKind.Invoice)
            return issued;
        var stillOwed = s.Xero.AmountDue ?? s.Document.BalanceDue;
        var before = stillOwed is { } owed ? Money.Cents(OwnInvoicing.Due(issued) - owed) : 0;
        if (before <= 0)
            return issued;
        var on = DateOnly.FromDateTime((s.Xero.Checked ?? now).LocalDateTime);
        return OwnInvoicing.Settle(issued with
        {
            Own = issued.Own! with { Payments = [new OwnPayment(on, before, PaidInXero, s.Xero.Checked ?? now)] },
        });
    }

    /// <summary>The note on the payment that stands for what was paid in Xero before Ignis took the invoice over.</summary>
    public const string PaidInXero = "Paid or credited in Xero before Ignis took it over";

    /// <summary>How many quotes and invoices switching Xero off hands to Ignis.</summary>
    public static int ToTakeOver(IEnumerable<StoredDocument> all) => all.Count(CanTakeOver);

    /// <summary>The question asked before Xero is switched off; nothing changes without its yes.</summary>
    public static string OffQuestion(int open) =>
        "Stop using Xero? Ignis stops reading from and writing to Xero, and hides everything to do with it. "
        + (open == 0 ? "" : open == 1
            ? "The one quote or invoice still open in Xero is taken over here: payments, reminders, voids and credit notes happen in Ignis from now on, and Xero isn't told. "
            : $"The {open} quotes and invoices still open in Xero are taken over here: payments, reminders, voids and credit notes happen in Ignis from now on, and Xero isn't told. ")
        + "Nothing in Xero or here is deleted.";

    /// <summary>The button in <see cref="OffQuestion"/> that switches it off.</summary>
    public const string OffYes = "Yes, stop using Xero";

    private static DateTimeOffset? Dated(DateOnly? day) =>
        day is { } d ? new DateTimeOffset(d.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero) : null;
}
