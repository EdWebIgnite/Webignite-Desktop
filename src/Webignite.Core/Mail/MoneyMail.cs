using System.Text.RegularExpressions;

namespace Webignite.Core.Mail;

/// <summary>The kinds of money mail sorted as they arrive.</summary>
public enum MoneyKind
{
    /// <summary>A bill from a supplier: an invoice, a tax invoice, an amount due.</summary>
    Invoice,

    /// <summary>A statement of account, from a supplier or the bank.</summary>
    Statement,

    /// <summary>A receipt, proof of payment, remittance advice or payment confirmation, from anyone.</summary>
    Receipt,
}

/// <summary>What happens to one kind when it arrives: the folder it goes to (by name, made inside Inbox when missing) and its colour.</summary>
public sealed record MoneySortKind
{
    public MoneyKind Kind { get; init; }
    public bool On { get; init; } = true;

    /// <summary>The folder's name, e.g. "Supplier invoices"; empty leaves the mail where it is.</summary>
    public string Folder { get; init; } = "";

    /// <summary>The category keyword to give it, or empty for none. The Invoices and payments colour by default.</summary>
    public string Category { get; init; } = Triage.Money;
}

/// <summary>
/// Sorting money mail as it arrives (Settings, Mail, When money mail arrives). Setting <c>money-sort</c>, shared with
/// the other PC.
/// </summary>
public sealed record MoneySortSettings
{
    public bool On { get; init; } = true;

    public IReadOnlyList<MoneySortKind> Kinds { get; init; } = MoneyMail.DefaultKinds;

    /// <summary>
    /// What was learned from mail moved by hand: a sender's address and the kind their mail is ("invoice",
    /// "statement", "receipt"), or "none" for a sender whose mail is never sorted.
    /// </summary>
    public IReadOnlyDictionary<string, string> Senders { get; init; } = new Dictionary<string, string>();

    /// <summary>The setting for a kind, the default when it isn't saved yet.</summary>
    public MoneySortKind For(MoneyKind kind) =>
        Kinds.FirstOrDefault(k => k.Kind == kind) ?? MoneyMail.DefaultKinds.First(k => k.Kind == kind);
}

/// <summary>
/// Spots supplier invoices, statements, and receipts or proof of payment in new inbox mail, so each kind goes to its
/// own folder with the Invoices and payments colour. Mail about Webignite's own quotes and invoices (a number of ours
/// in it, Xero's notices, replies) is left alone, as Ignis already links that to the client. What the person moves by
/// hand is learned for that sender, and learning wins over words.
/// </summary>
public static partial class MoneyMail
{
    public const string None = "none";

    public static readonly IReadOnlyList<MoneySortKind> DefaultKinds =
    [
        new() { Kind = MoneyKind.Invoice, Folder = "Supplier invoices" },
        new() { Kind = MoneyKind.Statement, Folder = "Statements" },
        new() { Kind = MoneyKind.Receipt, Folder = "Receipts and payments" },
    ];

    /// <summary>"Supplier invoices", "Statements", "Receipts and proof of payment".</summary>
    public static string Name(MoneyKind kind) => kind switch
    {
        MoneyKind.Invoice => "Supplier invoices",
        MoneyKind.Statement => "Statements",
        _ => "Receipts and proof of payment",
    };

    /// <summary>The word kept for a kind when learning a sender: "invoice", "statement", "receipt".</summary>
    public static string Word(MoneyKind kind) => kind.ToString().ToLowerInvariant();

    [GeneratedRegex(@"\b(proof of payment|(?-i:POP)|remittance( advice)?|payment (confirmation|confirmed|received|notification|advice|successful)|receipt|thank you for your payment|payment has been (made|received))\b", RegexOptions.IgnoreCase)]
    private static partial Regex ReceiptWords();

    [GeneratedRegex(@"\b(statements?( of account)?|account summary)\b", RegexOptions.IgnoreCase)]
    private static partial Regex StatementWords();

    [GeneratedRegex(@"\b(invoices?|tax invoice|your (monthly )?bill|bill (for|from)|amount due|payment due|due for payment)\b", RegexOptions.IgnoreCase)]
    private static partial Regex InvoiceWords();

    [GeneratedRegex(@"^\s*(re|aw|antw)\s*:", RegexOptions.IgnoreCase)]
    private static partial Regex Reply();

    /// <summary>The kind of words in some text, receipts first (a receipt for an invoice is a receipt), then statements.</summary>
    public static MoneyKind? KindOf(string text) =>
        ReceiptWords().IsMatch(text) ? MoneyKind.Receipt
        : StatementWords().IsMatch(text) ? MoneyKind.Statement
        : InvoiceWords().IsMatch(text) ? MoneyKind.Invoice
        : null;

    /// <summary>
    /// The kind of money mail this is, or null to leave it alone. <paramref name="ownNumbers"/> are the numbers of
    /// Webignite's own quotes, invoices and credit notes; <paramref name="ownAddresses"/> its own mailboxes.
    /// </summary>
    public static MoneyKind? Spot(MailSummary mail, MoneySortSettings settings, IReadOnlyCollection<string> ownNumbers, IReadOnlyCollection<string> ownAddresses)
    {
        var from = mail.From?.Address?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(from))
            return null;
        if (settings.Senders.TryGetValue(from, out var learned))
            return Enum.TryParse<MoneyKind>(learned, ignoreCase: true, out var kind) ? kind : null;
        // Sent from one of our own mailboxes, or Xero telling us about one of ours.
        if (ownAddresses.Any(a => a.Equals(from, StringComparison.OrdinalIgnoreCase)) || IsXero(from))
            return null;
        if (Reply().IsMatch(mail.Subject))
            return null;
        var text = mail.Subject + "\n" + mail.Preview;
        if (ownNumbers.Any(n => n.Length >= 3 && Regex.IsMatch(text, $@"(?<![\w-]){Regex.Escape(n)}(?![\w-])", RegexOptions.IgnoreCase)))
            return null;
        // Words in the subject are enough; in the preview only with something attached, as a signature or a footer
        // can mention an invoice.
        if (KindOf(mail.Subject) is { } bySubject)
            return bySubject;
        var start = mail.Preview.Length > 240 ? mail.Preview[..240] : mail.Preview;
        return mail.HasAttachments ? KindOf(start) : null;
    }

    private static bool IsXero(string address) =>
        address.EndsWith("@xero.com", StringComparison.Ordinal) || address.EndsWith(".xero.com", StringComparison.Ordinal);

    /// <summary>The kind whose folder this is (by its name), or null for any other folder.</summary>
    public static MoneyKind? KindOfFolder(MoneySortSettings settings, string folderName) =>
        Enum.GetValues<MoneyKind>().Select(k => settings.For(k)).FirstOrDefault(k => k.Folder.Length > 0 && k.Folder.Trim().Equals(folderName.Trim(), StringComparison.OrdinalIgnoreCase))?.Kind;

    /// <summary>
    /// Learns from mail moved by hand: into one of the kinds' folders, the sender's mail is that kind from now on;
    /// out of one to anywhere else, the sender's mail is never sorted. Null when there's nothing new to learn.
    /// </summary>
    public static MoneySortSettings? Learn(MoneySortSettings settings, MailSummary mail, string fromFolderName, string toFolderName)
    {
        var from = mail.From?.Address?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(from))
            return null;
        var into = KindOfFolder(settings, toFolderName);
        var outOf = KindOfFolder(settings, fromFolderName);
        var word = into is { } kind ? Word(kind) : outOf is not null ? None : null;
        if (word is null || (settings.Senders.TryGetValue(from, out var had) && had == word))
            return null;
        var senders = settings.Senders.ToDictionary(StringComparer.Ordinal);
        senders[from] = word;
        return settings with { Senders = senders };
    }

    /// <summary>The numbers of Webignite's own quotes, invoices and credit notes, made here or in Xero.</summary>
    public static IReadOnlyCollection<string> OwnNumbers(IEnumerable<Documents.StoredDocument> documents) =>
        documents.SelectMany(d => new[] { d.Own?.Number, d.Xero.Number, d.Document.Number }
                .Concat(d.Own?.Credits.Select(c => c.Number) ?? [])
                .Concat(d.CreditNotes.Select(c => c.Number)))
            .OfType<string>().Select(n => n.Trim()).Where(n => n.Length >= 3).ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>What a learned sender is shown as in Settings: "Supplier invoices" or "Never sorted".</summary>
    public static string LearnedAs(string word) =>
        Enum.TryParse<MoneyKind>(word, ignoreCase: true, out var kind) ? Name(kind) : "Never sorted";
}
