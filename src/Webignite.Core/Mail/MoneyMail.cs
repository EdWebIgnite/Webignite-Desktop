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
/// One lesson from a mail moved by hand: mail from <see cref="Sender"/> whose subject has this <see cref="Shape"/>
/// (<see cref="MoneyMail.Shape"/>) is this kind ("invoice", "statement", "receipt"), or "none" to be left alone.
/// </summary>
public sealed record MoneyLesson(string Sender, string Shape, string Kind);

/// <summary>
/// Sorting money mail as it arrives (Settings, Mail, When money mail arrives). Setting <c>money-sort</c>, shared with
/// the other PC.
/// </summary>
public sealed record MoneySortSettings
{
    public bool On { get; init; } = true;

    public IReadOnlyList<MoneySortKind> Kinds { get; init; } = MoneyMail.DefaultKinds;

    /// <summary>
    /// Learned for a whole sender before lessons were kept per kind of mail: their address and a kind ("invoice",
    /// "statement", "receipt"), or "none". A kind is used only on mail of theirs that looks like money mail itself.
    /// </summary>
    public IReadOnlyDictionary<string, string> Senders { get; init; } = new Dictionary<string, string>();

    /// <summary>
    /// What was learned from mail moved by hand, one lesson per sender and kind of mail (its subject with numbers
    /// and dates taken out), so a supplier's invoices and their support mail are each learned on their own.
    /// </summary>
    public IReadOnlyList<MoneyLesson> Lessons { get; init; } = [];

    /// <summary>The setting for a kind, the default when it isn't saved yet.</summary>
    public MoneySortKind For(MoneyKind kind) =>
        Kinds.FirstOrDefault(k => k.Kind == kind) ?? MoneyMail.DefaultKinds.First(k => k.Kind == kind);
}

/// <summary>
/// Spots supplier invoices, statements, and receipts or proof of payment in new inbox mail, so each kind goes to its
/// own folder with the Invoices and payments colour. Mail about Webignite's own quotes and invoices (a number of ours
/// in it, Xero's notices, replies) is left alone, as Ignis already links that to the client. What the person moves by
/// hand is learned for that sender's mail like it (the same subject, numbers and dates aside), and wins over words.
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

    /// <summary>The money folders once one is renamed: the kinds going to the old name go to the new one. The same settings when none did.</summary>
    public static MoneySortSettings FolderRenamed(MoneySortSettings settings, string oldName, string newName) =>
        settings.Kinds.Any(k => k.Folder.Trim().Equals(oldName.Trim(), StringComparison.OrdinalIgnoreCase))
            ? settings with
            {
                Kinds = [.. settings.Kinds.Select(k => k.Folder.Trim().Equals(oldName.Trim(), StringComparison.OrdinalIgnoreCase) ? k with { Folder = newName.Trim() } : k)],
            }
            : settings;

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
    /// Webignite's own quotes, invoices and credit notes; <paramref name="ownAddresses"/> its own mailboxes;
    /// <paramref name="isClient"/> whether an address is a client's. A client writing about an invoice or a statement
    /// means one of ours, and wants an answer, so that stays in the inbox; their proof of payment is still sorted.
    /// </summary>
    public static MoneyKind? Spot(MailSummary mail, MoneySortSettings settings, IReadOnlyCollection<string> ownNumbers, IReadOnlyCollection<string> ownAddresses,
        Func<string, bool>? isClient = null)
    {
        var from = Sender(mail);
        if (from is null)
            return null;
        // A lesson for this very kind of mail from this sender: what the person showed by moving one like it.
        if (LessonFor(settings, from, Shape(mail.Subject)) is { } lesson)
            return KindOfWord(lesson.Kind);
        // Sent from one of our own mailboxes, or Xero telling us about one of ours.
        if (ownAddresses.Any(a => a.Equals(from, StringComparison.OrdinalIgnoreCase)) || IsXero(from))
            return null;
        if (Reply().IsMatch(mail.Subject))
            return null;
        var text = mail.Subject + "\n" + mail.Preview;
        if (NamesOurs(text, ownNumbers))
            return null;
        // Words in the subject are enough; in the preview only with something attached, as a signature or a footer
        // can mention an invoice.
        var start = mail.Preview.Length > 240 ? mail.Preview[..240] : mail.Preview;
        var byWords = KindOf(mail.Subject) ?? (mail.HasAttachments ? KindOf(start) : null);
        // Learned for the whole sender (before lessons were kept per kind of mail): never sorted stays never, but a
        // kind is used only when this mail looks like money mail itself, so their newsletters and support mail stay put.
        if (settings.Senders.TryGetValue(from, out var learned))
            return KindOfWord(learned) is { } kind && (byWords is not null || mail.HasAttachments) ? kind : null;
        return byWords is MoneyKind.Invoice or MoneyKind.Statement && isClient?.Invoke(from) == true ? null : byWords;
    }

    [GeneratedRegex(@"[\w-]+")]
    private static partial Regex Pieces();

    // One of our numbers, on its own, in the text. Each word is looked up among the numbers, so thousands of invoices take
    // no longer than ten; only a number with something else in it, such as a slash, is looked for on its own.
    private static bool NamesOurs(string text, IReadOnlyCollection<string> ownNumbers)
    {
        var ours = ownNumbers as HashSet<string> ?? ownNumbers.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return Pieces().Matches(text).Any(m => m.Length >= 3 && ours.Contains(m.Value))
            || ours.Any(n => n.Length >= 3 && n.Any(c => !char.IsLetterOrDigit(c) && c is not ('-' or '_'))
                && Regex.IsMatch(text, $@"(?<![\w-]){Regex.Escape(n)}(?![\w-])", RegexOptions.IgnoreCase));
    }

    private static string? Sender(MailSummary mail) =>
        mail.From?.Address?.Trim().ToLowerInvariant() is { Length: > 0 } address ? address : null;

    private static MoneyKind? KindOfWord(string word) => Enum.TryParse<MoneyKind>(word, ignoreCase: true, out var kind) ? kind : null;

    private static MoneyLesson? LessonFor(MoneySortSettings settings, string sender, string shape) =>
        settings.Lessons.LastOrDefault(l => l.Sender == sender && l.Shape == shape);

    [GeneratedRegex(@"^\s*((re|fw|fwd|aw|antw|wg)\s*:\s*)+", RegexOptions.IgnoreCase)]
    private static partial Regex Prefixes();

    private static readonly HashSet<string> Dates = new(StringComparer.Ordinal)
    {
        "january", "february", "march", "april", "may", "june", "july", "august", "september", "october", "november", "december",
        "jan", "feb", "mar", "apr", "jun", "jul", "aug", "sep", "sept", "oct", "nov", "dec",
        "monday", "tuesday", "wednesday", "thursday", "friday", "saturday", "sunday",
    };

    /// <summary>
    /// A subject with what changes from one mail to the next taken out, so mail of one kind from a sender looks the
    /// same: "Tax Invoice 88213 - November 2026" and "Tax invoice 90114 - December 2026" are both "tax invoice # - #".
    /// Re: and Fwd: go, numbers and dates become #.
    /// </summary>
    public static string Shape(string subject)
    {
        var words = Prefixes().Replace(subject ?? "", "").ToLowerInvariant()
            .Split((char[])[' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(w => w.Any(char.IsDigit) || Dates.Contains(w.Trim(',', '.', ':', ';', '(', ')')) ? "#" : w);
        var shaped = new List<string>();
        foreach (var word in words)
            if (!(word == "#" && shaped.Count > 0 && shaped[^1] == "#"))
                shaped.Add(word);
        return string.Join(' ', shaped);
    }

    /// <summary>How a lesson's kind of mail is shown: "Tax invoice …", or "(no subject)".</summary>
    public static string ShapeShown(string shape) =>
        shape.Length == 0 ? "(no subject)" : string.Join(' ', shape.Split(' ').Select(w => w == "#" ? "…" : w)) is var shown && shown.Length > 0
            ? char.ToUpperInvariant(shown[0]) + shown[1..] : shown;

    private static bool IsXero(string address) =>
        address.EndsWith("@xero.com", StringComparison.Ordinal) || address.EndsWith(".xero.com", StringComparison.Ordinal);

    /// <summary>The kind whose folder this is (by its name), or null for any other folder.</summary>
    public static MoneyKind? KindOfFolder(MoneySortSettings settings, string folderName) =>
        Enum.GetValues<MoneyKind>().Select(k => settings.For(k)).FirstOrDefault(k => k.Folder.Length > 0 && k.Folder.Trim().Equals(folderName.Trim(), StringComparison.OrdinalIgnoreCase))?.Kind;

    /// <summary>Lessons kept, newest last; the oldest go beyond this.</summary>
    public const int LessonsKept = 500;

    /// <summary>
    /// Learns from mail moved by hand, for that sender's mail like this one only (<see cref="Shape"/>), so a sender
    /// who sends both invoices and other mail isn't sorted as one: into one of the kinds' folders, mail like it is
    /// that kind from now on; out of one to anywhere else, mail like it is left alone. Null when there's nothing new.
    /// </summary>
    public static MoneySortSettings? Learn(MoneySortSettings settings, MailSummary mail, string fromFolderName, string toFolderName)
    {
        if (Sender(mail) is not { } from)
            return null;
        var into = KindOfFolder(settings, toFolderName);
        var outOf = KindOfFolder(settings, fromFolderName);
        var word = into is { } kind ? Word(kind) : outOf is not null ? None : null;
        var shape = Shape(mail.Subject);
        if (word is null || LessonFor(settings, from, shape)?.Kind == word)
            return null;
        var lessons = settings.Lessons.Where(l => !(l.Sender == from && l.Shape == shape)).Append(new MoneyLesson(from, shape, word)).ToList();
        return settings with { Lessons = lessons.Count > LessonsKept ? lessons[^LessonsKept..] : lessons };
    }

    /// <summary>
    /// What a move taught is taken back with the move (Undo): its lessons go, and those they took the place of come
    /// back. What was learned since stays.
    /// </summary>
    public static MoneySortSettings Unlearn(MoneySortSettings now, MoneySortSettings before, MoneySortSettings after)
    {
        var taught = after.Lessons.Except(before.Lessons).ToHashSet();
        var kept = now.Lessons.Where(l => !taught.Contains(l)).ToList();
        var back = before.Lessons.Except(after.Lessons).Where(l => taught.Any(t => t.Sender == l.Sender && t.Shape == l.Shape && now.Lessons.Contains(t)));
        return now with { Lessons = [.. kept, .. back] };
    }

    /// <summary>Takes a lesson away, so mail like it is sorted by its words again.</summary>
    public static MoneySortSettings Forget(MoneySortSettings settings, MoneyLesson lesson) =>
        settings with { Lessons = settings.Lessons.Where(l => l != lesson).ToList() };

    /// <summary>The numbers of Webignite's own quotes, invoices and credit notes, made here or in Xero.</summary>
    public static IReadOnlyCollection<string> OwnNumbers(IEnumerable<Documents.StoredDocument> documents) =>
        documents.SelectMany(d => new[] { d.Own?.Number, d.Xero.Number, d.Document.Number }
                .Concat(d.Own?.Credits.Select(c => c.Number) ?? [])
                .Concat(d.CreditNotes.Select(c => c.Number)))
            .OfType<string>().Select(n => n.Trim()).Where(n => n.Length >= 3).ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>What a lesson is shown as in Settings: "Supplier invoices" or "Left in the inbox".</summary>
    public static string LearnedAs(string word) => KindOfWord(word) is { } kind ? Name(kind) : "Left in the inbox";
}
