using Webignite.Core.Documents;

namespace Webignite.Phone.ViewModels;

/// <summary>One quote or invoice in a list: its number and customer, the total, and where it stands, as on the PC.</summary>
public sealed record DocumentRow(StoredDocument Stored, DateOnly Today)
{
    public string Number => OwnInvoicing.NumberOf(Stored) ?? "No number yet";
    public string Customer => string.IsNullOrWhiteSpace(Stored.Document.Customer.Name) ? "No customer yet" : Stored.Document.Customer.Name;
    public string Total => Money.Show(Stored.Document.Total ?? 0, Stored.Document.Currency);

    /// <summary>On a client's own page: the row leads with the number, as the client is plain already.</summary>
    public bool OnClientPage { get; init; }

    public string Heading => OnClientPage ? Number : Customer;

    /// <summary>The number under the customer in a list; nothing on a client's page, where the number leads.</summary>
    public string Subheading => OnClientPage ? "" : Number;

    public bool HasSubheading => Subheading.Length > 0;

    /// <summary>The quiet second line: reference, and when it was paid or is due.</summary>
    public string Detail => DocumentHeadline.Detail(Stored, Today);

    public bool HasDetail => Detail.Length > 0;
    public string Status => Receivables.StatusText(Stored, Today);

    /// <summary>Paid or accepted: green.</summary>
    public bool IsDone => Receivables.IsDone(Stored, Today);

    /// <summary>Past its due date with money still owed: red.</summary>
    public bool IsOverdue => Receivables.IsOverdue(Stored, Today);
}
