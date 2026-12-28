using System.Text.RegularExpressions;
using Webignite.Core.Documents;

namespace Webignite.Core.Finance;

public enum BankMatchKind
{
    /// <summary>A client paying an invoice: its number is in the line, or it's the only one owing that amount.</summary>
    Invoice,

    /// <summary>A supplier's bill kept in Webignite being paid.</summary>
    Bill,

    /// <summary>Already on the money page (typed in, or a monthly expense): nothing to add.</summary>
    AlreadyEntered,

    /// <summary>Money in that isn't an invoice payment: added as money received.</summary>
    NewIncome,

    /// <summary>Money out: added as an expense, its kind guessed from what you said about the same words before.</summary>
    NewExpense,
}

/// <summary>What a statement line most likely is. <see cref="Sure"/> is false when only the amount matched.</summary>
public sealed record BankMatch(BankMatchKind Kind, string? Id, string Label, bool Sure, string? Category = null, string? Party = null);

/// <summary>
/// Something learnt from a correction: lines whose words (digits left out, as references change) are these get
/// this kind of expense and this name. Kept in the setting <c>bank-rules</c>.
/// </summary>
public sealed record BankRule(string Words, string Category, string? Party);

/// <summary>
/// Works out what each statement line is: an invoice being paid, a bill, something already on the money page, or new
/// money in or out. Only a suggestion: nothing is recorded until the person says yes.
/// </summary>
public static partial class BankMatching
{
    /// <summary>How far apart a statement line and an entry typed in by hand can be and still be the same money.</summary>
    public const int DaysApart = 4;

    /// <param name="owes">What an invoice still owes; its own figure when left out.</param>
    public static BankMatch Suggest(BankLine line, IReadOnlyList<StoredDocument> documents, IReadOnlyList<SupplierBill> bills,
        IReadOnlyList<MoneyEntry> entries, IReadOnlyList<BankRule> rules, Func<StoredDocument, decimal>? owes = null)
    {
        owes ??= Receivables.Outstanding;
        var amount = Math.Abs(line.Amount);
        if (line.IsIn)
        {
            var open = documents.Where(d => owes(d) > 0).ToList();
            // The longest number first, so INV-123 in the line is never taken for INV-12.
            var named = open.Where(d => OwnInvoicing.NumberOf(d) is { } n && Names(line.Description, n))
                .OrderByDescending(d => Squeeze(OwnInvoicing.NumberOf(d)!).Length).FirstOrDefault();
            // A number that is only digits ("214") can be part of anything the bank writes, so it is sure only when the amount fits too.
            if (named is not null && (OwnInvoicing.NumberOf(named)!.Any(char.IsLetter) || owes(named) == amount))
                return new BankMatch(BankMatchKind.Invoice, named.Id, Label(named), Sure: true);
            if (Entered(line, entries, EntryKind.Received) is { } same)
                return new BankMatch(BankMatchKind.AlreadyEntered, same.Id, $"Already in: {same.Party ?? "money in"}", Sure: true);
            var owingThat = open.Where(d => owes(d) == amount).ToList();
            if (owingThat.Count == 1)
                return new BankMatch(BankMatchKind.Invoice, owingThat[0].Id, Label(owingThat[0]), Sure: false);
            if (named is not null)
                return new BankMatch(BankMatchKind.Invoice, named.Id, Label(named), Sure: false);
            return new BankMatch(BankMatchKind.NewIncome, null, "Money in", Sure: false, Party: Learnt(line, rules)?.Party);
        }

        var owed = bills.Where(b => SupplierBills.IsOwed(b) && b.Total == amount).ToList();
        var byName = owed.FirstOrDefault(b => Words(b.Supplier).Any(w => w.Length >= 4 && line.Description.Contains(w, StringComparison.OrdinalIgnoreCase)));
        if (byName is not null || owed.Count == 1)
        {
            var bill = byName ?? owed[0];
            return new BankMatch(BankMatchKind.Bill, bill.Id, $"Bill from {bill.Supplier}" + (bill.Number is { } n ? $", {n}" : ""), Sure: byName is not null);
        }
        if (Entered(line, entries, EntryKind.Expense) is { } spent)
            return new BankMatch(BankMatchKind.AlreadyEntered, spent.Id, $"Already in: {spent.Party ?? spent.Category ?? "expense"}", Sure: true);
        var rule = Learnt(line, rules);
        return new BankMatch(BankMatchKind.NewExpense, null, rule?.Party ?? "Expense", Sure: rule is not null,
            rule?.Category ?? Guess(line.Description), rule?.Party);
    }

    /// <summary>
    /// What each of a statement's lines is, as <see cref="Suggest"/>, oldest line first, with each entry already on the
    /// money page standing for one line only: two equal payments a few days apart and one typed in by hand are one
    /// already in and one new, not both already in. A bill is paid by one line, and an invoice by lines up to what it
    /// owes; the lines that name one go before those that only fit its amount.
    /// </summary>
    public static IReadOnlyList<(BankLine Line, BankMatch Match)> SuggestAll(IEnumerable<BankLine> lines, IReadOnlyList<StoredDocument> documents,
        IReadOnlyList<SupplierBill> bills, IReadOnlyList<MoneyEntry> entries, IReadOnlyList<BankRule> rules)
    {
        var left = entries.ToList();
        var owed = bills.ToList();
        var paid = new Dictionary<string, decimal>(StringComparer.Ordinal);
        decimal Owes(StoredDocument d) => Receivables.Outstanding(d) - paid.GetValueOrDefault(d.Id);
        var ordered = lines.OrderBy(l => l.Date).ToList();
        var found = new BankMatch?[ordered.Count];
        foreach (var naming in new[] { true, false })
            for (var i = 0; i < ordered.Count; i++)
            {
                if (found[i] is not null)
                    continue;
                var match = Suggest(ordered[i], documents, owed, left, rules, Owes);
                if (naming && match is not { Sure: true, Kind: BankMatchKind.Invoice or BankMatchKind.Bill })
                    continue;
                found[i] = match;
                if (match is { Kind: BankMatchKind.AlreadyEntered })
                    left.RemoveAll(e => e.Id == match.Id);
                else if (match is { Kind: BankMatchKind.Bill })
                    owed.RemoveAll(b => b.Id == match.Id);
                else if (match is { Kind: BankMatchKind.Invoice, Id: { } id })
                    paid[id] = paid.GetValueOrDefault(id) + Math.Abs(ordered[i].Amount);
            }
        return [.. ordered.Select((line, i) => (line, found[i]!))];
    }

    /// <summary>
    /// The rules with one more: next time a line with the same words comes, it gets this kind and name. A rule for
    /// the same words is replaced.
    /// </summary>
    public static IReadOnlyList<BankRule> Learn(IReadOnlyList<BankRule> rules, BankLine line, string category, string? party)
    {
        var words = Key(line.Description);
        if (words.Length == 0)
            return rules;
        return [.. rules.Where(r => r.Words != words), new BankRule(words, category, string.IsNullOrWhiteSpace(party) ? null : party.Trim())];
    }

    private static BankRule? Learnt(BankLine line, IReadOnlyList<BankRule> rules) =>
        Key(line.Description) is { Length: > 0 } words ? rules.LastOrDefault(r => r.Words == words) : null;

    // The same money already on the money page: same amount, the right way, within a few days.
    private static MoneyEntry? Entered(BankLine line, IReadOnlyList<MoneyEntry> entries, EntryKind kind) =>
        entries.Where(e => e.Kind == kind && e.Amount == Math.Abs(line.Amount) && Math.Abs(e.Date.DayNumber - line.Date.DayNumber) <= DaysApart)
            .OrderBy(e => Math.Abs(e.Date.DayNumber - line.Date.DayNumber)).FirstOrDefault();

    // An invoice in Xero is paid there: Ignis only notes the money, so the line says so.
    private static string Label(StoredDocument d) => $"{OwnInvoicing.NumberOf(d) ?? "Invoice"}, {d.Document.Customer.Name}"
        + (d.Status == DocumentStatus.Issued ? "" : ". Xero isn't told, so record it there too");

    // Bank fees say so; anything else is left for the person (or a rule) to say.
    private static string? Guess(string description) =>
        FeeWords().IsMatch(description) ? "Bank fees" : null;

    /// <summary>A line's words for a rule: lower case, without digits and punctuation, so changing references match.</summary>
    public static string Key(string description) =>
        string.Join(' ', Words(new string([.. description.Select(c => char.IsLetter(c) ? char.ToLowerInvariant(c) : ' ')])).Where(w => w.Length > 1));

    private static string[] Words(string text) => text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    // Whether the words have an invoice's number in them, with or without its dash ("INV0012", "INV 0012"), and not as
    // part of a longer number: "INV123" doesn't name INV-12, nor does "INV 12 3 NOV" name INV-123.
    private static bool Names(string words, string number)
    {
        var parts = NumberParts().Matches(number).Select(m => Regex.Escape(m.Value)).ToList();
        if (parts.Count == 0)
            return false;
        var pattern = (char.IsDigit(parts[0][0]) ? @"(?<!\d)" : "") + string.Join(@"[^\p{L}\p{Nd}]*", parts) + (char.IsDigit(parts[^1][^1]) ? @"(?!\d)" : "");
        return Regex.IsMatch(words, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    [GeneratedRegex(@"\p{L}+|\p{Nd}+")]
    private static partial Regex NumberParts();

    private static string Squeeze(string text) => new([.. text.Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant)]);

    [GeneratedRegex(@"\b(fee|fees|charge|charges|admin|service fee|monthly acc)\b", RegexOptions.IgnoreCase)]
    private static partial Regex FeeWords();
}

/// <summary>
/// What the bank statement import remembers: the lines already brought in (by their keys, so the next statement only
/// shows new ones) and what was learnt from corrections. Setting <c>bank</c>, on this PC.
/// </summary>
public sealed record BankSettings
{
    public IReadOnlyList<string> Seen { get; init; } = [];
    public IReadOnlyList<BankRule> Rules { get; init; } = [];

    /// <summary>Seen keys are kept for the last few thousand lines; older statements won't come in again anyway.</summary>
    public const int MostSeen = 5000;

    public BankSettings WithSeen(IEnumerable<string> keys) =>
        this with { Seen = [.. Seen.Concat(keys).Distinct(StringComparer.Ordinal).TakeLast(MostSeen)] };
}
