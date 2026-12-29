namespace Webignite.Core.Finance;

public enum EntryKind
{
    /// <summary>Money that came in, e.g. a client paying an invoice.</summary>
    Received,

    /// <summary>Money that went out.</summary>
    Expense,
}

/// <summary>One amount received or spent, typed in by hand or added by a monthly expense.</summary>
public sealed record MoneyEntry
{
    public required string Id { get; init; }
    public required EntryKind Kind { get; init; }
    public required DateOnly Date { get; init; }

    /// <summary>
    /// More than nothing; Kind says which way it went. The one exception is a refund on a card: an expense of less than
    /// nothing, so it comes off what was spent (<see cref="Cards.FromStatement"/>).
    /// </summary>
    public required decimal Amount { get; init; }

    /// <summary>Who paid (a client) or who was paid (a supplier).</summary>
    public string? Party { get; init; }

    /// <summary>
    /// The bank's or card's own text for this line, exactly as the statement had it, kept when a bank rule or the
    /// person gave <see cref="Party"/> another name at import. Null when it is the same as <see cref="Party"/> (and for
    /// entries typed in, or kept before this was added): <see cref="AsOnStatement"/> then reads the party.
    /// </summary>
    public string? Original { get; init; }

    /// <summary>The bank's or card's own text: <see cref="Original"/> when kept, else <see cref="Party"/>.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? AsOnStatement => OriginalOr(Original, Party);

    /// <summary>The original text to keep beside a name: null when there is none, or it says the same as the name.</summary>
    public static string? OriginalFor(string? original, string? party) =>
        string.IsNullOrWhiteSpace(original) || string.Equals(original.Trim(), party?.Trim(), StringComparison.Ordinal) ? null : original.Trim();

    /// <summary>The kept original text, else the name: what a line read on the statement.</summary>
    public static string? OriginalOr(string? original, string? party) => string.IsNullOrWhiteSpace(original) ? party : original;

    public string? Category { get; init; }
    public string? Note { get; init; }

    /// <summary>Set when a monthly expense added this entry, e.g. "recurring:{id}:2026-10".</summary>
    public string? RecurringKey { get; init; }

    /// <summary>
    /// The invoice made in Webignite this payment was recorded against, when it came from Record a payment there. The
    /// books take the payment from the invoice, so this entry isn't counted twice.
    /// </summary>
    public string? DocumentId { get; init; }

    /// <summary>
    /// The supplier's bill kept in Webignite this paid, when it came from paying one. The books take the payment from
    /// the bill, so this entry isn't counted twice.
    /// </summary>
    public string? BillId { get; init; }

    /// <summary>
    /// Money held for a client (<see cref="Party"/>) rather than earned: money in is paid more than they owed, kept to
    /// set against their next invoice; money out is that credit paid back to them (<see cref="Documents.ClientCredit"/>).
    /// The books put it in "Credit held for clients", not income or an expense.
    /// </summary>
    public bool ClientCredit { get; init; }

    /// <summary>The slip, invoice or photo that shows what was paid, kept in the receipts folder (<see cref="Receipts"/>).</summary>
    public EntryReceipt? Receipt { get; init; }

    /// <summary>The company (<see cref="People.Company"/>) it belongs to; null when no companies are set up.</summary>
    public string? CompanyId { get; init; }

    /// <summary>
    /// The currency it is in, for an entry made from an invoice in a currency of its own; null for its company's, else
    /// the app's (<see cref="MoneyCurrency.Of"/>).
    /// </summary>
    public string? Currency { get; init; }

    /// <summary>The card it went on (<see cref="Card"/>), for a spend brought in from a card statement.</summary>
    public string? CardId { get; init; }

    public DateTimeOffset Created { get; init; }

    /// <summary>When it was last changed on either PC, so the two PCs keep the later change when they sync.</summary>
    public DateTimeOffset Changed { get; init; }

    public static string NewId() => Guid.CreateVersion7().ToString("N");
}

/// <summary>A receipt kept with an expense: its file's name as it was attached, and its size.</summary>
public sealed record EntryReceipt(string FileName, long Size);

/// <summary>An expense that comes back every month, set up once.</summary>
public sealed record RecurringExpense
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public string? Category { get; init; }
    public required decimal Amount { get; init; }

    /// <summary>Day of the month it goes off. 31 means the last day in shorter months.</summary>
    public int DayOfMonth { get; init; } = 1;

    /// <summary>First month it counts for. Only the year and month matter.</summary>
    public required DateOnly Starts { get; init; }

    /// <summary>Last month it counts for, or null while it carries on.</summary>
    public DateOnly? Ends { get; init; }

    public bool Paused { get; init; }

    /// <summary>The company (<see cref="People.Company"/>) that pays it; null when no companies are set up, or none was picked.</summary>
    public string? CompanyId { get; init; }

    public DateTimeOffset Created { get; init; }

    public static string NewId() => Guid.CreateVersion7().ToString("N");
}

public static class ExpenseCategories
{
    public static IReadOnlyList<string> All { get; } =
    [
        "Hosting and servers",
        "Domains",
        "Software and subscriptions",
        "Internet and phone",
        "Contractors",
        "Marketing",
        "Equipment",
        "Office",
        "Travel",
        "Bank fees",
        "Tax",
        "Personal",
        "Other",
    ];
}
