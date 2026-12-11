using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Clients;
using Webignite.Core.Documents;

namespace Webignite.Phone.ViewModels;

/// <summary>
/// One quote or invoice as it came from the PC: where it stands, its lines and totals, and what's still owed.
/// Only to read: approving, sending and payments stay on the PC.
/// </summary>
public sealed partial class DocumentViewModel(PhoneShell shell, string documentId) : PhonePage(shell)
{
    public StoredDocument? Stored { get; private set; }

    private Document? Doc => Stored?.Document;

    private bool IsQuote => Doc?.Kind == DocumentKind.Quote;

    public override string Title => Stored is null ? "Quote or invoice"
        : OwnInvoicing.NumberOf(Stored) is { Length: > 0 } number ? (IsQuote ? "Quote " : "Invoice ") + number
        : IsQuote ? "Draft quote" : "Draft invoice";

    public override string? Subtitle => Doc?.Customer.Name;

    public string Status { get; private set; } = "";
    public bool IsDone { get; private set; }
    public bool IsOverdue { get; private set; }

    /// <summary>"Dated 3 Nov 2026" and "Due 17 Nov 2026" (or "Expires" on a quote).</summary>
    public string Dates { get; private set; } = "";

    public string Reference => Doc?.Reference?.Trim() ?? "";
    public bool HasReference => Reference.Length > 0;

    public IReadOnlyList<LineRow> Lines { get; private set; } = [];

    /// <summary>Subtotal, discount and VAT, each only when there is one.</summary>
    public IReadOnlyList<TotalRow> Totals { get; private set; } = [];

    public string Total { get; private set; } = "";

    /// <summary>"R 1 200.00 still owed" on an invoice that isn't paid in full; empty otherwise.</summary>
    public string Owing { get; private set; } = "";

    public bool HasOwing => Owing.Length > 0;

    /// <summary>The customer is one of the clients, so their page is a tap away.</summary>
    public bool HasClient => client is not null;

    private Client? client;

    public override Task ShownAsync()
    {
        Stored = Services.Store.Get(documentId);
        if (Stored is not { } stored)
        {
            Say("This is no longer on the PC.", problem: true);
            OnPropertyChanged(string.Empty);
            return Task.CompletedTask;
        }
        var doc = stored.Document;
        var today = DateOnly.FromDateTime(Services.Now.DateTime);
        Status = Receivables.StatusText(stored, today);
        IsDone = Receivables.IsDone(stored, today);
        IsOverdue = Receivables.IsOverdue(stored, today);
        var dates = new List<string>();
        if (doc.Date is { } date)
            dates.Add("Dated " + Day(date));
        if (doc.DueOrExpiryDate is { } due)
            dates.Add((IsQuote ? "Expires " : "Due ") + Day(due));
        Dates = string.Join(", ", dates);
        Lines = [.. doc.Lines.Select(l => new LineRow(l, doc.Currency))];
        var totals = new List<TotalRow>();
        if (doc.Subtotal is { } subtotal && subtotal != doc.Total)
            totals.Add(new("Subtotal", Money.Show(subtotal, doc.Currency)));
        if (doc.DocumentDiscountAmount is { } discount && discount != 0)
            totals.Add(new("Discount", "-" + Money.Show(discount, doc.Currency)));
        if (doc.TaxTotal is { } tax && tax != 0)
            totals.Add(new("VAT", Money.Show(tax, doc.Currency)));
        Totals = totals;
        Total = Money.Show(doc.Total ?? 0, doc.Currency);
        var outstanding = Receivables.Outstanding(stored);
        Owing = !IsQuote && outstanding > 0 && outstanding != (doc.Total ?? 0) ? Money.Show(outstanding, doc.Currency) + " still owed" : "";
        client = ClientDirectory.Find(Services.Store.ListClients(), doc.Customer.Name);
        OnPropertyChanged(string.Empty);
        return Task.CompletedTask;
    }

    private static string Day(DateOnly day) => day.ToString("d MMM yyyy", CultureInfo.CurrentCulture);

    [RelayCommand]
    private void OpenClient()
    {
        if (client is not null)
            Shell.Go(new ClientViewModel(Shell, client.Id));
    }
}

/// <summary>One line: what it is, how many at what price, and its amount. A line with no price is a note.</summary>
public sealed record LineRow(Line Line, string? Currency)
{
    public string Description => Line.Description;

    public string Sum => Line is { Quantity: { } quantity, UnitPrice: { } price }
        ? quantity.ToString("0.##", CultureInfo.CurrentCulture) + " × " + Money.Show(price, Currency) : "";

    public bool IsPriced => Sum.Length > 0;

    public string Amount => IsPriced ? Money.Show(Line.Amount(), Currency) : "";
}

public sealed record TotalRow(string Label, string Amount);
