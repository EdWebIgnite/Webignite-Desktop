using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Webignite.Core.Documents;

namespace Webignite.Core.Finance;

/// <summary>
/// One line on a bank statement: money in is more than zero, money out less. <see cref="Key"/> is the same each time
/// the same line is brought in (the bank's own id when the file has one), so a statement brought in twice, or two
/// that overlap, don't double anything.
/// </summary>
public sealed record BankLine(DateOnly Date, decimal Amount, string Description, string Key)
{
    public bool IsIn => Amount > 0;
}

/// <summary>What was read from a statement file, and what couldn't be.</summary>
public sealed record BankStatement(IReadOnlyList<BankLine> Lines, string? Problem)
{
    /// <summary>Rows that look like money moving but whose date or amount couldn't be read, so they aren't in <see cref="Lines"/>.</summary>
    public int Unread { get; init; }

    /// <summary>"2 rows couldn't be read (their date or amount), so they aren't here." Empty when all were.</summary>
    public string UnreadLine => Unread == 0 ? ""
        : $"{Wording.Count(Unread, "row")} couldn't be read (the date or the amount), so {(Unread == 1 ? "it isn't" : "they aren't")} here. Add {(Unread == 1 ? "it" : "them")} by hand.";
}

/// <summary>
/// Reads a bank statement downloaded from internet banking: OFX (Money and Quicken format, which FNB and the other
/// banks offer) or CSV, card exports such as Capital on Tap's included. A CSV is read by its heading row, wherever it is (FNB puts account details above it and a
/// number at the start of each row), finding the date, amount and description columns by name. Dates and amounts
/// are read the way banks write them, not by this PC's region.
/// </summary>
public static partial class BankStatements
{
    public static BankStatement Read(string fileName, string text) =>
        fileName.EndsWith(".ofx", StringComparison.OrdinalIgnoreCase) || fileName.EndsWith(".qfx", StringComparison.OrdinalIgnoreCase)
            || text.Contains("<STMTTRN>", StringComparison.OrdinalIgnoreCase)
            ? ReadOfx(text)
            : ReadCsv(text);

    public static BankStatement ReadOfx(string text)
    {
        var lines = new List<BankLine>();
        var unread = 0;
        foreach (Match block in OfxTransaction().Matches(text))
        {
            var body = block.Groups["body"].Value;
            var posted = OfxField(body, "DTPOSTED");
            var amount = OfxField(body, "TRNAMT");
            if (posted is not { Length: >= 8 } || !DateOnly.TryParseExact(posted[..8], "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                || Amount(amount) is not { } value)
            {
                unread++;
                continue;
            }
            var description = string.Join(" ", new[] { OfxField(body, "NAME"), OfxField(body, "MEMO") }.Where(s => !string.IsNullOrWhiteSpace(s)).Distinct());
            var id = OfxField(body, "FITID");
            lines.Add(new BankLine(date, value, Tidy(description), id is { Length: > 0 } ? "ofx:" + id : KeyOf(date, value, description, null)));
        }
        return lines.Count == 0 ? new BankStatement([], "No transactions in this file. Download it again as OFX or CSV.") : new BankStatement(Numbered(lines), null) { Unread = unread };
    }

    public static BankStatement ReadCsv(string text)
    {
        // Commas, or semicolons as Excel saves it on a PC set to South Africa, or tabs: whichever finds the heading row.
        var written = Rows(text);
        List<List<string>> rows = [];
        var headAt = -1;
        foreach (var separator in ",;\t")
        {
            rows = [.. written.Select(line => Cells(line, separator))];
            headAt = rows.FindIndex(r => r.Any(c => Name(c) == "date") && r.Any(c => Name(c) is "amount" or "debit" or "credit"));
            if (headAt >= 0)
                break;
        }
        if (headAt < 0)
            return new BankStatement([], "This doesn't look like a bank statement: no Date and Amount columns.");
        var head = rows[headAt].Select(Name).ToList();
        var dateAt = head.IndexOf("date");
        var amountAt = head.IndexOf("amount");
        var debitAt = head.IndexOf("debit");
        var creditAt = head.IndexOf("credit");
        var balanceAt = head.IndexOf("balance");
        var descriptionAt = head.Select((h, i) => (h, i)).Where(x => x.h.StartsWith("description", StringComparison.Ordinal) || x.h is "reference" or "details" or "narrative"
                || x.h.StartsWith("merchant", StringComparison.Ordinal) || x.h is "payee")
            .Select(x => x.i).ToList();
        // Card exports (Capital on Tap among them) write spends as positive amounts with a type beside them.
        var typeAt = head.FindIndex(h => h is "type" or "transaction type" or "debit/credit");
        var lines = new List<BankLine>();
        var unread = 0;
        // Rows before the heading's own record number (FNB starts each row with one) are other details.
        var recordType = rows[headAt].Count > 0 && rows[headAt][0].Length > 0 && rows[headAt][0].All(char.IsDigit) ? rows[headAt][0] : null;
        foreach (var row in rows.Skip(headAt + 1))
        {
            if (recordType is not null && (row.Count == 0 || row[0] != recordType))
                continue;
            if (Cell(row, dateAt) is not { } dateText)
                continue;
            var amounts = (amountAt >= 0 ? [Cell(row, amountAt)] : new[] { Cell(row, creditAt), Cell(row, debitAt) }).Where(c => c is not null && c.Any(char.IsDigit)).ToList();
            if (ParseDate(dateText) is not { } date || amounts.Any(a => Amount(a) is null))
            {
                // A day and an amount are there but one can't be read: said, never dropped quietly. Totals and notes under
                // the list have no day, so they don't count.
                if (dateText.Any(char.IsDigit) && amounts.Count > 0)
                    unread++;
                continue;
            }
            decimal? amount = amountAt >= 0 ? Amount(Cell(row, amountAt))
                : (Amount(Cell(row, creditAt)) ?? 0) - Math.Abs(Amount(Cell(row, debitAt)) ?? 0);
            if (amount is not { } value || value == 0)
                continue;
            if (amountAt >= 0 && typeAt >= 0 && value > 0 && Cell(row, typeAt) is { } type
                && (type.Contains("debit", StringComparison.OrdinalIgnoreCase) || type.Contains("purchase", StringComparison.OrdinalIgnoreCase)
                    || type.Contains("spend", StringComparison.OrdinalIgnoreCase) || type.Contains("fee", StringComparison.OrdinalIgnoreCase)))
                value = -value;
            var description = Tidy(string.Join(" ", descriptionAt.Select(i => Cell(row, i)).Where(s => !string.IsNullOrWhiteSpace(s))));
            lines.Add(new BankLine(date, value, description, KeyOf(date, value, description, Cell(row, balanceAt))));
        }
        if (lines.Count == 0)
            return new BankStatement([], unread > 0 ? "None of the rows could be read: the dates or amounts are written in a way Ignis doesn't know. Try the OFX download."
                : "No transactions under the heading row.") { Unread = unread };
        return new BankStatement(Numbered(lines), null) { Unread = unread };
    }

    // Two lines alike in everything (two coffees of the same price on one day, on a card export with no balance column)
    // are two spends: the second and later get the number of their turn on the end of the key, so neither is taken for
    // the other. The first keeps the plain key, as lines brought in before were keyed, and the same file brought in
    // again numbers them the same way.
    private static List<BankLine> Numbered(List<BankLine> lines)
    {
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        var numbered = new List<BankLine>(lines.Count);
        foreach (var line in lines)
        {
            var turn = seen[line.Key] = seen.GetValueOrDefault(line.Key) + 1;
            numbered.Add(turn == 1 || !line.Key.StartsWith("line:", StringComparison.Ordinal) ? line : line with { Key = $"{line.Key}:{turn}" });
        }
        return numbered;
    }

    /// <summary>Only the lines not brought in before, by their keys.</summary>
    public static IReadOnlyList<BankLine> New(IEnumerable<BankLine> lines, IReadOnlySet<string> known) =>
        [.. lines.Where(l => !known.Contains(l.Key)).DistinctBy(l => l.Key)];

    private static readonly string[] DateFormats =
        ["dd MMM yyyy", "d MMM yyyy", "yyyy/MM/dd", "yyyy-MM-dd", "dd/MM/yyyy", "d/M/yyyy", "yyyyMMdd", "dd MMMM yyyy", "dd-MM-yyyy",
            "d MMMM yyyy", "d-M-yyyy", "dd.MM.yyyy", "d.M.yyyy", "yyyy.MM.dd", "d-MMM-yyyy", "d/MMM/yyyy", "d MMM yy", "d-MMM-yy", "d/M/yy", "d-M-yy", "d.M.yy", "ddMMMyyyy"];

    private static DateOnly? ParseDate(string text)
    {
        // A time after the day ("2026-12-01T00:00:00", "01/12/2026 14:05") is left off.
        var day = TimeAfter().Replace(text.Trim(), "");
        return DateOnly.TryParseExact(day, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;
    }

    // An amount as banks write money out: "-120.50", "120.50-", "(120.50)" or "120.50 DR".
    private static decimal? Amount(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        var t = text.Trim();
        var isOut = false;
        if (t.EndsWith("dr", StringComparison.OrdinalIgnoreCase))
            (t, isOut) = (t[..^2].Trim(), true);
        else if (t.EndsWith("cr", StringComparison.OrdinalIgnoreCase))
            t = t[..^2].Trim();
        if (t.StartsWith('(') && t.EndsWith(')'))
            (t, isOut) = (t[1..^1].Trim(), true);
        else if (t.EndsWith('-'))
            (t, isOut) = (t[..^1].Trim(), true);
        return Money.Parse(t) is { } value ? isOut ? -Math.Abs(value) : value : null;
    }

    private static string Name(string cell)
    {
        var name = cell.Trim().ToLowerInvariant();
        return name switch
        {
            "transaction date" or "posting date" or "date" => "date",
            "amount" or "amount (zar)" or "value" => "amount",
            "debit" or "debit amount" or "money out" => "debit",
            "credit" or "credit amount" or "money in" => "credit",
            "balance" or "running balance" => "balance",
            _ => name,
        };
    }

    private static string? Cell(List<string> row, int at) => at >= 0 && at < row.Count && row[at].Trim().Length > 0 ? row[at].Trim() : null;

    // The file's rows: a line each, or more where a cell in quotes runs over several. A quote that isn't closed within a few
    // lines is only a quote, so it can't swallow the rows after it.
    private static List<string> Rows(string text)
    {
        const int most = 10;
        var lines = text.Replace("\r", "").Split('\n');
        var rows = new List<string>(lines.Length);
        for (var i = 0; i < lines.Length; i++)
        {
            var row = lines[i];
            if (OpenCell(row))
            {
                for (var (more, long_) = (i + 1, row); more < lines.Length && more <= i + most; more++)
                {
                    long_ += " " + lines[more];
                    if (OpenCell(long_))
                        continue;
                    (row, i) = (long_, more);
                    break;
                }
            }
            rows.Add(row);
        }
        return rows;
    }

    // Whether the line ends inside a cell that began with a quote.
    private static bool OpenCell(string line)
    {
        var open = false;
        var starts = true;
        foreach (var ch in line)
        {
            if (ch == '"' && (open || starts))
                open = !open;
            starts = !open && (ch is ',' or ';' or '\t' || starts && ch == ' ' || ch == '"');
        }
        return open;
    }

    // A CSV row's cells, with quoted cells holding the separator. A quote inside other words (a 42" TV) is only a quote.
    private static List<string> Cells(string line, char separator)
    {
        var cells = new List<string>();
        var cell = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < line.Length; i++)
        {
            var ch = line[i];
            if (ch == '"' && (quoted || string.IsNullOrWhiteSpace(cell.ToString())))
            {
                if (quoted && i + 1 < line.Length && line[i + 1] == '"')
                {
                    cell.Append('"');
                    i++;
                }
                else
                    quoted = !quoted;
            }
            else if (ch == separator && !quoted)
            {
                cells.Add(cell.ToString());
                cell.Clear();
            }
            else
                cell.Append(ch);
        }
        cells.Add(cell.ToString());
        return cells;
    }

    private static string? OfxField(string body, string name) =>
        Regex.Match(body, $@"<{name}>([^<\r\n]*)", RegexOptions.IgnoreCase) is { Success: true } m ? m.Groups[1].Value.Trim() : null;

    private static string Tidy(string text) => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    // Same line, same key: its day, amount, words and (when the bank gives one) the balance after it, which tells
    // two equal payments on one day apart.
    private static string KeyOf(DateOnly date, decimal amount, string description, string? balance)
    {
        var text = string.Join("|", date.ToString("yyyyMMdd", CultureInfo.InvariantCulture), amount.ToString("0.00", CultureInfo.InvariantCulture),
            Tidy(description).ToLowerInvariant(), balance ?? "");
        return "line:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..24].ToLowerInvariant();
    }

    [GeneratedRegex(@"(T|\s+)\d{1,2}:\d{2}.*$")]
    private static partial Regex TimeAfter();

    [GeneratedRegex(@"<STMTTRN>(?<body>.*?)(</STMTTRN>|(?=<STMTTRN>)|(?=</BANKTRANLIST>))", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex OfxTransaction();
}
