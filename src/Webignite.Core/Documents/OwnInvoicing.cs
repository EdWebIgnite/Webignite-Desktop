using System.Globalization;
using System.Text.RegularExpressions;

namespace Webignite.Core.Documents;

/// <summary>A quote or invoice made final in Webignite itself, not in Xero: its number, when, and what's been paid.</summary>
public sealed record OwnIssue
{
    public required string Number { get; init; }
    public DateTimeOffset Issued { get; init; }
    public IReadOnlyList<OwnPayment> Payments { get; init; } = [];

    /// <summary>
    /// Payments recorded by mistake and taken off again. Kept so the other PC, which may still have one, takes it off
    /// too when the two are put together, rather than bringing it back.
    /// </summary>
    public IReadOnlyList<OwnPayment> TakenOff { get; init; } = [];

    /// <summary>Credit notes against it, made here: each takes its amount off what's owed.</summary>
    public IReadOnlyList<OwnCredit> Credits { get; init; } = [];

    /// <summary>When it was voided here.</summary>
    public DateTimeOffset? Voided { get; init; }

    /// <summary>
    /// The day its discount lapsed, not being paid in full by the due date and the days of grace
    /// (<see cref="ConditionalDiscount"/>): from then on the full price is owed, less payments.
    /// </summary>
    public DateOnly? DiscountLapsed { get; init; }
}

/// <summary>A credit note made in Webignite against an invoice made here: its own number, the day, how much and why.</summary>
public sealed record OwnCredit(string Number, DateOnly Date, decimal Amount, string? Reason = null, DateTimeOffset Recorded = default);

/// <summary>Money received against an invoice made in Webignite: on a day, how much, and a note (EFT, PayFast).</summary>
/// <summary>A payment recorded here. <paramref name="FromCredit"/>: paid from credit the client had with us (<see cref="ClientCredit"/>), not new money.</summary>
public sealed record OwnPayment(DateOnly Date, decimal Amount, string? Note = null, DateTimeOffset Recorded = default, bool FromCredit = false)
{
    /// <summary>Whether two are the same payment, as when two PCs' copies are put together: the day, the amount and when it was recorded.</summary>
    public bool Is(OwnPayment other) => (Date, Amount, Recorded) == (other.Date, other.Amount, other.Recorded);
}

/// <summary>
/// Quotes and invoices made in Webignite instead of Xero, once Eddie switches that on: numbered carrying on from the
/// numbers he already has (INV-0107 is followed by INV-0108), made final when he approves or emails one, and paid off
/// by payments recorded here. Xero isn't written to for these.
/// </summary>
public static partial class OwnInvoicing
{
    // ASCII digits only, and at most 18 so the value always fits in a long.
    [GeneratedRegex(@"^(?<prefix>.*?)(?<digits>[0-9]{1,18})$")]
    internal static partial Regex Numbered();

    private readonly record struct Numbering(string Prefix, string Digits, long Value);

    /// <summary>Each number that ends in digits, split into its prefix and its digits.</summary>
    private static List<Numbering> Split(IEnumerable<string?> numbers) =>
        [.. numbers.OfType<string>().Select(n => Numbered().Match(n.Trim())).Where(m => m.Success)
            .Select(m => new Numbering(m.Groups["prefix"].Value, m.Groups["digits"].Value, long.Parse(m.Groups["digits"].Value, CultureInfo.InvariantCulture)))];

    /// <summary>The number a quote or invoice shows: Xero's, else the one Webignite gave it.</summary>
    public static string? NumberOf(StoredDocument s) => s.Xero.Number ?? s.Own?.Number;

    /// <summary>
    /// The next number for a kind: the highest number used so far, in Xero or here, plus one, keeping its prefix and
    /// its leading zeros. INV-0001 or QU-0001 when there are none yet. With <paramref name="from"/> (set in Settings),
    /// that number is used instead, with its own prefix, unless it is already used or behind; then one past the
    /// highest used with that prefix.
    /// </summary>
    public static string NextNumber(DocumentKind kind, IEnumerable<StoredDocument> all, string? from = null)
    {
        if (from is not null && Numbered().Match(from.Trim()) is { Success: true } set)
        {
            var setPrefix = set.Groups["prefix"].Value;
            var setDigits = set.Groups["digits"].Value;
            var same = Split(all.Where(s => s.Document.Kind == kind).Select(NumberOf))
                .Where(n => string.Equals(n.Prefix, setPrefix, StringComparison.OrdinalIgnoreCase))
                .ToList();
            var value = Math.Max(long.Parse(setDigits, CultureInfo.InvariantCulture), same.Count == 0 ? 1 : same.Max(u => u.Value) + 1);
            var setWidth = Math.Max(setDigits.Length, same.Count == 0 ? 0 : same.Max(u => u.Digits.Length));
            return setPrefix + value.ToString(CultureInfo.InvariantCulture).PadLeft(setWidth, '0');
        }
        var fallback = kind == DocumentKind.Quote ? "QU-" : "INV-";
        var used = Split(all.Where(s => s.Document.Kind == kind).Select(NumberOf));
        if (used.Count == 0)
            return fallback + "0001";
        // The prefix used most, so one odd number (a test, a typo) doesn't change them all.
        var prefix = used.GroupBy(u => u.Prefix).OrderByDescending(g => g.Count()).ThenByDescending(g => g.Max(u => u.Value)).First().Key;
        var mine = used.Where(u => u.Prefix == prefix).ToList();
        var top = mine.MaxBy(u => u.Value);
        var width = Math.Max(top.Digits.Length, mine.Max(u => u.Digits.Length));
        return prefix + (top.Value + 1).ToString(CultureInfo.InvariantCulture).PadLeft(width, '0');
    }

    /// <summary>Whether a draft (written here or by Claude or ChatGPT) can be made final here.</summary>
    public static bool CanIssue(StoredDocument s) =>
        s.Status is DocumentStatus.Draft or DocumentStatus.AwaitingApproval && s.Xero.Id is null && s.Own is null;

    /// <summary>
    /// Makes a draft final here: it gets the next number (or the one typed on it, if no other document has that), and
    /// can no longer be changed. Returns null when it can't be issued.
    /// </summary>
    public static StoredDocument? Issue(StoredDocument s, IReadOnlyCollection<StoredDocument> all, DateTimeOffset now, string? from = null, int? quoteExpiryDays = null,
        string? given = null)
    {
        if (!CanIssue(s))
            return null;
        var typed = s.Document.Number?.Trim();
        var taken = all.Where(o => o.Id != s.Id && o.Document.Kind == s.Document.Kind && !DeletedNumbers.IsStandIn(o)).Select(NumberOf).OfType<string>()
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        // Given by the sync server (SharedNumbers), the number is that one, whatever was typed.
        var number = !string.IsNullOrWhiteSpace(given) ? given.Trim()
            : !string.IsNullOrEmpty(typed) && !taken.Contains(typed) ? typed : NextNumber(s.Document.Kind, all.Where(o => o.Id != s.Id), from);
        var issued = s with
        {
            Status = DocumentStatus.Issued,
            // A quote stays valid from the day it goes final, as Xero does from the day it's sent, unless a date was picked by hand.
            Document = s.Document with
            {
                Number = number,
                DueOrExpiryDate = s.Document.Kind == DocumentKind.Quote && quoteExpiryDays is { } days
                    ? DocumentDefaults.QuoteExpiryOnSending(s.Document.DueOrExpiryDate, s.Document.Date, DateOnly.FromDateTime(now.LocalDateTime), days)
                    : s.Document.DueOrExpiryDate,
            },
            Own = new OwnIssue { Number = number, Issued = now },
            OffApprovals = null,
        };
        // A final invoice the deposits already cover owes nothing from the start: it's paid.
        return Deposits.Taken(issued) > 0 ? Settle(issued) : issued;
    }

    public static decimal Paid(StoredDocument s) => s.Own?.Payments.Sum(p => p.Amount) ?? 0;

    public static decimal Credited(StoredDocument s) => s.Own?.Credits.Sum(c => c.Amount) ?? 0;

    /// <summary>What's still owed on an invoice made here: the total less what's been paid and credited.</summary>
    public static decimal Due(StoredDocument s) => Math.Max(0, Money.Cents((s.Document.Total ?? 0) + ConditionalDiscount.Added(s) - Deposits.Taken(s) - Paid(s) - Credited(s)));

    /// <summary>An invoice made here, not settled, with something still owed: a payment can be recorded.</summary>
    public static bool CanRecord(StoredDocument s) =>
        s.Status == DocumentStatus.Issued && s.Document.Kind == DocumentKind.Invoice && s.Settled is null && Due(s) > 0;

    /// <summary>Why a payment can't be recorded as typed, or null when it can.</summary>
    public static string? Check(StoredDocument s, decimal? amount, DateOnly? date, DateOnly today) =>
        amount is null ? "Type the amount paid, like 500 or 1 250.50."
        : amount <= 0 ? $"Type an amount above {Money.Show(0, s.Document.Currency)}."
        : date is null ? "Pick the day it was paid."
        : OwedOn(s, date.Value, amount.Value) is var owed && amount > owed ? $"That's more than the {Money.Show(owed, s.Document.Currency)} still owed"
            + (owed < Due(s) ? " if paid by then, as the discount holds." : ".")
        : date > today ? "The day it was paid can't be in the future."
        : null;

    /// <summary>
    /// What a payment of <paramref name="amount"/> made on <paramref name="date"/> can pay at most. A lapsed discount
    /// comes back only for a payment dated by the deadline that pays the invoice in full by then, so such a payment
    /// can't be more than what's owed with the discount. A smaller one leaves the invoice short on the deadline, the
    /// discount stays lapsed, and it pays towards the full price like any other.
    /// </summary>
    public static decimal OwedOn(StoredDocument s, DateOnly date, decimal amount) =>
        ConditionalDiscount.Added(s) > 0 && ConditionalDiscount.Deadline(s.Document) is { } last && date <= last
        && amount >= ConditionalDiscount.ShortInTime(s)
            ? Math.Max(0, Money.Cents(Due(s) - ConditionalDiscount.Added(s))) : Due(s);

    /// <summary>
    /// Records a payment. Once nothing is owed the invoice is settled as paid, on the day of the last payment.
    /// Returns null when it can't be recorded.
    /// </summary>
    public static StoredDocument? Record(StoredDocument s, decimal amount, DateOnly date, string? note, DateTimeOffset now, bool fromCredit = false)
    {
        if (!CanRecord(s) || Check(s, amount, date, DateOnly.FromDateTime(now.LocalDateTime)) is not null)
            return null;
        var payments = s.Own!.Payments.Append(new OwnPayment(date, Money.Cents(amount), string.IsNullOrWhiteSpace(note) ? null : note.Trim(), now, fromCredit)).ToList();
        // A payment after the due date and the days of grace: the discount lapses as it is recorded.
        var recorded = ConditionalDiscount.Check(s with { Own = s.Own with { Payments = payments } }, DateOnly.FromDateTime(now.LocalDateTime));
        return Due(recorded) > 0 ? recorded : recorded with
        {
            Settled = new SettledState { On = now, As = Settlement.Paid },
            Xero = recorded.Xero with { PaidOn = payments.Max(p => p.Date) },
        };
    }

    /// <summary>
    /// Takes a payment off again, recorded by mistake: what it paid is owed once more, and an invoice it had settled is
    /// open again. Null when the invoice doesn't have that payment, or is voided.
    /// </summary>
    public static StoredDocument? TakeOff(StoredDocument s, OwnPayment payment)
    {
        if (s.Own is not { Voided: null } own || !own.Payments.Any(p => p.Is(payment)))
            return null;
        var left = own.Payments.Where(p => !p.Is(payment)).ToList();
        // The day it was paid goes by the payments still on it, and is worked out again when they settle it.
        return Settle(s with { Own = own with { Payments = left, TakenOff = [.. own.TakenOff, payment] }, Xero = s.Xero with { PaidOn = null } });
    }

    /// <summary>
    /// Puts back a payment taken off, for Undo. It is recorded anew, now, so the mark that took the first one off (which
    /// the other PC may have by now) doesn't take this one off as well.
    /// </summary>
    public static StoredDocument? PutBack(StoredDocument s, OwnPayment payment, DateTimeOffset now) =>
        s.Own is not { Voided: null } own ? null
        : Settle(s with { Own = own with { Payments = [.. own.Payments.Append(payment with { Recorded = now }).OrderBy(p => p.Date)] }, Xero = s.Xero with { PaidOn = null } });

    /// <summary>
    /// The payment on the invoice that a line under Money received stands for: the same day and amount, and of several
    /// alike the one recorded nearest to when the line was made. Null when none is.
    /// </summary>
    public static OwnPayment? PaymentFor(StoredDocument s, Finance.MoneyEntry entry) =>
        s.Own?.Payments.Where(p => !p.FromCredit && p.Date == entry.Date && p.Amount == entry.Amount)
            .MinBy(p => (p.Recorded - entry.Created).Duration());

    /// <summary>The word on the row for one made here: Sent, Part paid, Part credited, or how it was settled.</summary>
    public static string Status(StoredDocument s) =>
        s.Settled?.As is { } settled ? Settlements.Label(settled)
        : s.Document.Kind == DocumentKind.Invoice && Paid(s) > 0 ? "Part paid"
        : s.Document.Kind == DocumentKind.Invoice && Credited(s) > 0 ? "Part credited"
        // Made final but the mail was closed unsent (or it went another way): not "Sent", so it isn't taken for gone.
        : s.Delivery.Emailed is null ? "Final, not emailed"
        : "Sent";

    // Void and credit notes

    /// <summary>
    /// An invoice made here with nothing paid or credited yet can be voided: it stops being owed. One its deposits cover
    /// in full counts as paid from the start, yet nothing was paid on it, so it can be voided too, which frees them.
    /// </summary>
    public static bool CanVoid(StoredDocument s) =>
        s.Status == DocumentStatus.Issued && s.Document.Kind == DocumentKind.Invoice && Paid(s) == 0 && Credited(s) == 0
        && (s.Settled is null || s.Settled.As == Settlement.Paid && Deposits.Taken(s) > 0);

    /// <summary>The button in the question that voids it: nothing is voided without this yes.</summary>
    public const string VoidYes = "Yes, void it";

    public static string VoidQuestion(StoredDocument s) =>
        $"Void {NumberOf(s)}? It stays in the list marked void, is no longer owed, and can't be undone. The client isn't told; let them know yourself if they had it.";

    public static StoredDocument? Void(StoredDocument s, DateTimeOffset now) => !CanVoid(s) ? null : s with
    {
        // A voided invoice is owed nothing, so a discount that had lapsed on it no longer adds anything either.
        Own = s.Own! with { Voided = now, DiscountLapsed = null },
        Settled = new SettledState { On = now, As = Settlement.Voided },
    };

    /// <summary>An invoice made here with something still owed can have a credit note made against it.</summary>
    public static bool CanCredit(StoredDocument s) =>
        s.Status == DocumentStatus.Issued && s.Document.Kind == DocumentKind.Invoice && s.Settled is null && Due(s) > 0;

    /// <summary>The next credit note number: CN-0001, then on from the highest made here or drafted in Xero.</summary>
    public static string NextCreditNumber(IEnumerable<StoredDocument> all)
    {
        var numbers = Split(all.SelectMany(d => (d.Own?.Credits.Select(c => c.Number) ?? []).Concat(d.CreditNotes.Select(c => c.Number))));
        if (numbers.Count == 0)
            return "CN-0001";
        var top = numbers.MaxBy(n => n.Value);
        return top.Prefix + (top.Value + 1).ToString(CultureInfo.InvariantCulture).PadLeft(top.Digits.Length, '0');
    }

    /// <summary>Why a credit can't be made as typed, or null when it can. No amount means all that's still owed.</summary>
    public static string? CheckCredit(StoredDocument s, decimal? amount) =>
        amount is <= 0 ? $"Type an amount above {Money.Show(s, 0)}, or leave it empty to credit all that's owed."
        : amount > Due(s) ? $"That's more than the {Money.Show(s, Due(s))} still owed."
        : null;

    /// <summary>
    /// Makes a credit note against the invoice, for an amount or all that's owed. Credited in full with nothing paid,
    /// it's settled as credited; with payments too, as paid. Returns null when it can't be made.
    /// </summary>
    public static StoredDocument? Credit(StoredDocument s, decimal? amount, string? reason, DateOnly date, IEnumerable<StoredDocument> all, DateTimeOffset now,
        string? given = null)
    {
        if (!CanCredit(s) || CheckCredit(s, amount) is not null)
            return null;
        var credit = new OwnCredit(string.IsNullOrWhiteSpace(given) ? NextCreditNumber(all) : given.Trim(), date, Money.Cents(amount ?? Due(s)), string.IsNullOrWhiteSpace(reason) ? null : reason.Trim(), now);
        var credited = s with { Own = s.Own! with { Credits = [.. s.Own.Credits, credit] } };
        return Due(credited) > 0 ? credited : PaidDay(credited with { Settled = new SettledState { On = now, As = SettledAs(credited) } });
    }

    // Quotes

    /// <summary>A quote made here with no answer yet: the client accepted or declined it.</summary>
    public static bool CanDecide(StoredDocument s) =>
        s.Status == DocumentStatus.Issued && s.Document.Kind == DocumentKind.Quote && s.Settled is null;

    /// <summary>
    /// A quote made here, once an invoice made from it is made final: marked invoiced, so it leaves the quotes waiting
    /// on the client and is counted as won. Null when there's nothing to change (made in Xero, which marks its own;
    /// declined or invoiced already). The day the client accepted it is kept.
    /// </summary>
    public static StoredDocument? MarkInvoiced(StoredDocument quote, DateTimeOffset now) =>
        quote.Document.Kind == DocumentKind.Quote && quote.Status == DocumentStatus.Issued && quote.Settled?.As is null or Settlement.Accepted
            ? quote with { Settled = quote.Settled is { } accepted ? accepted with { As = Settlement.Invoiced } : new SettledState { On = now, As = Settlement.Invoiced } }
            : null;

    /// <summary>
    /// The quote once the invoice made from it is voided or deleted: accepted again, so another invoice or a deposit can
    /// be made from it. Null when there's nothing to change, as when another live invoice was made from it too.
    /// </summary>
    public static StoredDocument? FreeQuote(StoredDocument quote, IEnumerable<StoredDocument> all) =>
        quote.Document.Kind == DocumentKind.Quote && quote is { Status: DocumentStatus.Issued, Settled: { As: Settlement.Invoiced } settled }
        && !all.Any(i => i.FromQuote == quote.Id && i.Own is { Voided: null } && i.Status == DocumentStatus.Issued)
            ? quote with { Settled = settled with { As = Settlement.Accepted } }
            : null;

    /// <summary>
    /// An invoice made here, settled to match its payments, credit notes and void, as after the two PCs' changes are
    /// put together: voided on either, it is voided; nothing left owed, paid (or credited, with nothing paid); still
    /// owed, not settled. Anything else is left as it is.
    /// </summary>
    public static StoredDocument Settle(StoredDocument s)
    {
        if (s.Own is not { } own || s.Document.Kind != DocumentKind.Invoice || s.Status != DocumentStatus.Issued)
            return s;
        if (own.Voided is { } voided)
            return s.Settled?.As == Settlement.Voided ? s : s with { Settled = new SettledState { On = voided, As = Settlement.Voided } };
        if (Due(s) > 0)
            return s.Settled?.As is Settlement.Paid or Settlement.Credited ? s with { Settled = null, Xero = s.Xero with { PaidOn = null } } : s;
        var how = SettledAs(s);
        if (s.Settled?.As == how)
            return PaidDay(s);
        var on = own.Payments.Select(p => p.Recorded).Concat(own.Credits.Select(c => c.Recorded)).DefaultIfEmpty(own.Issued).Max();
        return PaidDay(s with { Settled = new SettledState { On = on, As = how } });
    }

    // Nothing left owed: covered by payments or by deposits taken off is paid; only credit notes alone make it credited.
    private static Settlement SettledAs(StoredDocument s) => Paid(s) > 0 || Deposits.Taken(s) > 0 ? Settlement.Paid : Settlement.Credited;

    // Paid with payments recorded: the day of the last one, as Record gives it, so it counts in "Paid in" the month and
    // in days to pay, however the rest was settled (a credit note for the balance, say).
    private static StoredDocument PaidDay(StoredDocument s) =>
        s.Settled?.As == Settlement.Paid && s.Xero.PaidOn is null && s.Own?.Payments is { Count: > 0 } payments
            ? s with { Xero = s.Xero with { PaidOn = payments.Max(p => p.Date) } }
            : s;

    /// <summary>
    /// Numbers given to more than one quote or invoice made here, as when both PCs made one final before either heard
    /// of the other's. Each needs one of them voided and made again, so no two clients have the same number. Two
    /// companies each have their own run, so the same number from both is no clash; one with no company counts in every run.
    /// </summary>
    public static IReadOnlyList<string> Clashes(IEnumerable<StoredDocument> all) =>
        [.. all.Where(d => d.Own is { Voided: null } && d.Status == DocumentStatus.Issued)
            .GroupBy(d => (d.Document.Kind, Number: d.Own!.Number.Trim().ToUpperInvariant()))
            .Where(g => g.Count() > 1 && (g.Any(d => d.Document.CompanyId is null) || g.GroupBy(d => d.Document.CompanyId).Any(c => c.Count() > 1))).Select(g => g.First().Own!.Number).Order(StringComparer.OrdinalIgnoreCase)];
}
