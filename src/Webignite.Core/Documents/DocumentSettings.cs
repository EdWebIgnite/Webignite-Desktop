namespace Webignite.Core.Documents;

/// <summary>Defaults applied to new documents.</summary>
public sealed record DocumentSettings
{
    /// <summary>The currency new documents are in and amounts are shown in (<see cref="Currencies"/>), until each company has its own.</summary>
    public string Currency { get; init; } = Currencies.Default;
    public int InvoiceDueDays { get; init; } = 7;
    public int QuoteExpiryDays { get; init; } = 30;

    /// <summary>
    /// Whether Xero is used at all (<see cref="Xero.XeroSwitch"/>); null until chosen, meaning on where Xero was set
    /// up before the switch existed and off otherwise. Shared with the other PC and read by the connector.
    /// </summary>
    public bool? UseXero { get; init; }

    /// <summary>
    /// Quotes and invoices are made final in Webignite itself, numbered here and sent with Webignite's own PDF, instead
    /// of going to Xero (<see cref="OwnInvoicing"/>). Off until Eddie switches over; Xero runs alongside until then.
    /// </summary>
    public bool MakeInWebignite { get; init; }

    /// <summary>The next quote number as set in Settings, e.g. "QU-1025"; null to carry on from the highest used (<see cref="OwnInvoicing.NextNumber"/>).</summary>
    public string? NextQuoteNumber { get; init; }

    /// <summary>The next invoice number as set in Settings, e.g. "INV-0200"; null to carry on from the highest used.</summary>
    public string? NextInvoiceNumber { get; init; }

    /// <summary>The next number set for this kind, if any.</summary>
    public string? NextNumberFor(DocumentKind kind) => kind == DocumentKind.Quote ? NextQuoteNumber : NextInvoiceNumber;

    /// <summary>The share of a quote billed as a deposit, as a percentage, offered on Bill a deposit (<see cref="Deposits"/>).</summary>
    public decimal DepositPercent { get; init; } = 50;

    /// <summary>Webignite's VAT registration (<see cref="VatRules"/>); documents dated before it carry no VAT.</summary>
    public VatRegistration Vat { get; init; } = new();

    /// <summary>The fields of Eddie's own that quotes and invoices offer (<see cref="DocumentFields"/>), Project to begin with.</summary>
    public IReadOnlyList<FieldDefinition> Fields { get; init; } = DocumentFields.Usual;
}
