using System.Text.RegularExpressions;
using Webignite.Core.Documents;

namespace Webignite.Core.Finance;

/// <summary>
/// A mail that may carry a receipt: who sent it, its subject and words (the body, and a PDF's text when it could be
/// read), its day, and the receipt-like file it carries. <see cref="Key"/> names the mail, so a "Not this" sticks.
/// </summary>
public sealed record ReceiptCandidate(string Key, string? FromName, string FromAddress, string Subject, string Text, DateOnly Day, string FileName);

/// <summary>A mail matched to a card spend still wanting its receipt, how sure, and why in plain words.</summary>
public sealed record ReceiptMatch(ReceiptCandidate Mail, MoneyEntry Spend, bool Confident, int Score, string Why);

/// <summary>
/// Receipts from mail: a mail with a PDF or picture that looks like a receipt or invoice is matched to a card spend
/// still wanting its receipt. Four signs count: the date (within <see cref="Cards.ReceiptDaysNear"/> days of the
/// spend, which is needed), the amount (written in the mail to the penny), the shop (the sender's name or domain,
/// or the words, name the spend's shop) and receipt words (receipt, invoice, order, booking confirmation). All of
/// date, amount and shop is confident: the file is kept as the receipt straight away, with Undo. The date with two
/// of the others (amount and receipt words, or shop and receipt words) is listed to check, with Use this and Not
/// this. Each mail and each spend is matched once, the surest first.
/// </summary>
public static partial class ReceiptMatching
{
    /// <summary>How far back mail is looked at for receipts.</summary>
    public const int LookBackDays = 7;

    private static readonly string[] ReceiptWords =
        ["receipt", "invoice", "your order", "order confirmation", "order number", "booking confirmation", "booking confirmed", "your booking", "payment received", "thank you for your payment", "purchase"];

    private static readonly HashSet<string> CommonWords = new(StringComparer.Ordinal)
    {
        "the", "and", "ltd", "limited", "plc", "llp", "inc", "co", "uk", "com", "net", "org", "mail", "email", "example", "online", "shop", "store",
        "www", "receipts", "receipt", "orders", "order", "noreply", "info", "hello", "billing", "accounts", "tickets", "bookings", "services",
    };

    /// <summary>A PDF or a picture: what a receipt comes as.</summary>
    public static bool IsReceiptFile(string fileName, string? contentType)
    {
        var type = (contentType ?? "").ToLowerInvariant();
        var extension = Path.GetExtension(fileName).ToLowerInvariant();
        return type is "application/pdf" || type.StartsWith("image/", StringComparison.Ordinal)
            || extension is ".pdf" or ".jpg" or ".jpeg" or ".png" or ".heic" or ".webp" or ".gif" or ".tif" or ".tiff";
    }

    /// <summary>Whether the subject or words sound like a receipt or invoice.</summary>
    public static bool HasReceiptWords(string subject, string text)
    {
        var all = (subject + "\n" + text).ToLowerInvariant();
        return ReceiptWords.Any(w => all.Contains(w, StringComparison.Ordinal));
    }

    /// <summary>Every amount written with pence in the words: "£64.50", "GBP 1,250.00", "R 1 250.00", "Total 42.80".</summary>
    public static IReadOnlyList<decimal> AmountsIn(string text)
    {
        var amounts = new List<decimal>();
        foreach (Match m in AmountPattern().Matches(text))
            if (Money.Parse(m.Groups["a"].Value) is { } amount && amount > 0)
                amounts.Add(amount);
        return amounts;
    }

    /// <summary>
    /// Whether the mail's sender or words name the spend's shop, and how ("from LNER", "names Premier Inn"). When the
    /// spend is one of the person's shops (<see cref="Shops"/>), its name and every spelling are tried, and a spelling
    /// that is a domain ("pret.co.uk") matches mail sent from it or from under it; else the bank's text and its text
    /// before the first digit are tried.
    /// </summary>
    public static string? ShopMatch(ReceiptCandidate mail, string? party, ShopSettings? shops = null)
    {
        if (string.IsNullOrWhiteSpace(party))
            return null;
        var shop = Shops.Find(party, shops);
        var shown = shop?.Name ?? party.Trim();
        var domain = mail.FromAddress.Contains('@', StringComparison.Ordinal) ? mail.FromAddress[(mail.FromAddress.LastIndexOf('@') + 1)..].Trim().ToLowerInvariant() : "";
        var names = shop is null ? [party.Trim(), Shops.Clean(party)] : Shops.SpellingsOf(shop).ToList();
        if (domain.Length > 0 && names.Where(Shops.IsDomain).Select(d => d.Trim().ToLowerInvariant())
                .Any(d => domain == d || domain.EndsWith("." + d, StringComparison.Ordinal)))
            return "from " + shown;
        string? how = null;
        foreach (var name in names.Where(n => !Shops.IsDomain(n)).Select(n => n.Replace('*', ' ')).Distinct(StringComparer.OrdinalIgnoreCase))
            if (ShopMatch(mail, name, domain) is { } found && (how is null || found == "from"))
                how = found;
        return how is null ? null : how + " " + shown;
    }

    // "from" when the sender's name or domain is the shop, "names" when the words name it, else null.
    private static string? ShopMatch(ReceiptCandidate mail, string party, string domain)
    {
        var shop = Squash(party);
        if (shop.Length < 2)
            return null;
        var name = Squash(mail.FromName ?? "");
        if (name.Length >= 3 && (name.Contains(shop, StringComparison.Ordinal) || shop.Contains(name, StringComparison.Ordinal)))
            return "from";
        var labels = domain.Split('.', StringSplitOptions.RemoveEmptyEntries).Select(Squash).Where(l => l.Length >= 3 && !CommonWords.Contains(l)).ToList();
        var words = Words(party);
        if (labels.Any(l => l.Contains(shop, StringComparison.Ordinal) || shop.Contains(l, StringComparison.Ordinal)
                || words.Any(w => w.Length >= 4 && l.Contains(w, StringComparison.Ordinal))))
            return "from";
        var text = " " + string.Join(' ', Words(mail.Subject + " " + mail.Text)) + " ";
        if (words.Count > 0 && text.Contains(" " + string.Join(' ', words) + " ", StringComparison.Ordinal))
            return "names";
        return null;
    }

    /// <summary>How well a mail fits a spend, or null when it doesn't: the date must be close.</summary>
    public static ReceiptMatch? Score(ReceiptCandidate mail, MoneyEntry spend, ShopSettings? shops = null)
    {
        if (Math.Abs(mail.Day.DayNumber - spend.Date.DayNumber) > Cards.ReceiptDaysNear)
            return null;
        var amount = AmountsIn(mail.Subject + "\n" + mail.Text).Contains(Money.Cents(spend.Amount));
        var shop = ShopMatch(mail, spend.Party, shops);
        var words = HasReceiptWords(mail.Subject, mail.Text);
        var confident = amount && shop is not null;
        var listed = confident || (words && (amount || shop is not null));
        if (!listed)
            return null;
        var why = new List<string>();
        if (amount)
            why.Add("the same amount");
        if (shop is not null)
            why.Add(shop);
        if (words && !confident)
            why.Add("reads like a receipt");
        why.Add(mail.Day == spend.Date ? "the same day" : Wording.Count(Math.Abs(mail.Day.DayNumber - spend.Date.DayNumber), "day") + " apart");
        return new ReceiptMatch(mail, spend, confident, (amount ? 3 : 0) + (shop is null ? 0 : 2) + (words ? 1 : 0), Wording.Capital(string.Join(", ", why)));
    }

    /// <summary>
    /// The matches between mail and the spends still wanting a receipt, the surest first, each mail and spend used
    /// once. <paramref name="notThis"/> holds "mail key|spend id" pairs the person turned down.
    /// </summary>
    public static IReadOnlyList<ReceiptMatch> Match(IEnumerable<ReceiptCandidate> mail, IEnumerable<MoneyEntry> waiting, IReadOnlyCollection<string>? notThis = null, ShopSettings? shops = null)
    {
        var spends = waiting.ToList();
        var all = mail.SelectMany(m => spends.Select(s => Score(m, s, shops))).OfType<ReceiptMatch>()
            .Where(m => notThis is null || !notThis.Contains(Pair(m)))
            .OrderByDescending(m => m.Confident).ThenByDescending(m => m.Score)
            .ThenBy(m => Math.Abs(m.Mail.Day.DayNumber - m.Spend.Date.DayNumber)).ThenBy(m => m.Spend.Id, StringComparer.Ordinal);
        var usedMail = new HashSet<string>(StringComparer.Ordinal);
        var usedSpends = new HashSet<string>(StringComparer.Ordinal);
        var chosen = new List<ReceiptMatch>();
        foreach (var match in all)
            if (!usedMail.Contains(match.Mail.Key) && !usedSpends.Contains(match.Spend.Id))
            {
                usedMail.Add(match.Mail.Key);
                usedSpends.Add(match.Spend.Id);
                chosen.Add(match);
            }
        return chosen;
    }

    /// <summary>The key a "Not this" is kept under.</summary>
    public static string Pair(ReceiptMatch match) => match.Mail.Key + "|" + match.Spend.Id;

    /// <summary>"The Ivy Leeds, £64.50, 27 Nov".</summary>
    public static string SpendLine(MoneyEntry spend, IFormatProvider culture) =>
        $"{spend.Party ?? "A spend"}, {Money.Show(spend.Amount)}, {spend.Date.ToString("d MMM", culture)}";

    private static string Squash(string text) => new([.. text.ToLowerInvariant().Where(char.IsLetterOrDigit)]);

    private static List<string> Words(string text) =>
        [.. WordPattern().Matches(text.ToLowerInvariant()).Select(m => m.Value).Where(w => !CommonWords.Contains(w))];

    [GeneratedRegex(@"[\p{L}\p{N}]+")]
    private static partial Regex WordPattern();

    // Pence are needed, so a date or a reference isn't taken for an amount. Thousands may be grouped with a comma or a
    // space ("R 1 234.56", as South African receipts and Money.Show write them).
    [GeneratedRegex(@"(?<![\w.,])(?:£|GBP\s?|€|EUR\s?|\$|USD\s?|R\s?)?(?<a>\d{1,3}(?:,\d{3})+\.\d{2}|\d{1,3}(?:[   ]\d{3})+\.\d{2}|\d+\.\d{2})(?![\d])", RegexOptions.IgnoreCase)]
    private static partial Regex AmountPattern();
}

/// <summary>"Not this" answers kept on this PC, so a turned-down match isn't offered again.</summary>
public sealed record ReceiptMatchSettings
{
    public IReadOnlyList<string> NotThis { get; init; } = [];

    public ReceiptMatchSettings Turn(string pair) => NotThis.Contains(pair) ? this : this with { NotThis = [.. NotThis.TakeLast(299), pair] };

    public ReceiptMatchSettings Take(string pair) => this with { NotThis = [.. NotThis.Where(p => p != pair)] };
}
