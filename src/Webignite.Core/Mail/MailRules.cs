namespace Webignite.Core.Mail;

/// <summary>What part of a mail a rule looks at.</summary>
public enum RuleMatch
{
    /// <summary>The sender's address contains the words, e.g. "accounts@".</summary>
    Sender,

    /// <summary>The sender's domain is this one or under it, e.g. "fnb.co.za" also matches "mail.fnb.co.za".</summary>
    Domain,

    /// <summary>The subject contains the words.</summary>
    Subject,

    /// <summary>One of the To or Cc addresses contains the words, e.g. "accounts@webignite.co.za".</summary>
    To,
}

/// <summary>
/// "Mail from fnb.co.za goes to Banking and gets the Accounts colour." One condition and what to do. Kept on this PC.
/// </summary>
public sealed record MailRule
{
    public required string Id { get; init; }

    /// <summary>The mailbox the rule is for, or null for every mailbox.</summary>
    public string? AccountId { get; init; }

    public RuleMatch Match { get; init; } = RuleMatch.Domain;
    public string Text { get; init; } = "";

    /// <summary>The folder to move matching mail to, by its path on the server, or null to leave it where it is.</summary>
    public string? MoveTo { get; init; }

    /// <summary>The category keyword to add, or null.</summary>
    public string? Category { get; init; }

    public bool MarkImportant { get; init; }
    public bool MarkRead { get; init; }
    public bool On { get; init; } = true;

    public static string NewId() => Guid.CreateVersion7().ToString("N");
}

/// <summary>The rules, and per mailbox the newest inbox mail they have already looked at.</summary>
public sealed record MailRuleSettings
{
    /// <summary>The setting the rules are kept in on this PC.</summary>
    public const string SettingName = "mail-rules";


    public IReadOnlyList<MailRule> Rules { get; init; } = [];

    /// <summary>Per mailbox id, the highest inbox UID the rules have seen. New mail is anything above it.</summary>
    public IReadOnlyDictionary<string, uint> RanUpTo { get; init; } = new Dictionary<string, uint>();

    /// <summary>
    /// The Message-IDs of the mail the rules last ran on, newest last (<see cref="MailRules.RanOnKept"/> of them). Mail
    /// coming back to the inbox (moved back by hand, Undo, woken from snooze) gets a new number, so without this the
    /// rules would run on it again and move it straight back out.
    /// </summary>
    public IReadOnlyList<string> RanOn { get; init; } = [];

    /// <summary>Per mailbox id, when its inbox was last read, so mail moved back in much later isn't taken for new.</summary>
    public IReadOnlyDictionary<string, DateTimeOffset> LookedAt { get; init; } = new Dictionary<string, DateTimeOffset>();
}

/// <summary>What the rules did to one mail, and the mail where it is now (null when the server didn't say), for Undo.</summary>
public sealed record RuleDone(RuleOutcome Did, MailSummary? Now, bool Whole = true);

/// <summary>What the rules want done to one mail. Marks first, the move last, since moving gives the mail a new number.</summary>
public sealed record RuleOutcome(MailSummary Mail, string? MoveTo, IReadOnlyList<string> Categories, bool MarkImportant, bool MarkRead)
{
    public bool DoesAnything => MoveTo is not null || Categories.Count > 0 || MarkImportant || MarkRead;
}

public static class MailRules
{
    /// <summary>What is wrong with a rule before it can be saved, in plain English. Empty means fine.</summary>
    public static IReadOnlyList<string> Check(MailRule rule)
    {
        var problems = new List<string>();
        if (string.IsNullOrWhiteSpace(rule.Text))
            problems.Add(rule.Match switch
            {
                RuleMatch.Domain => "Type the domain, e.g. fnb.co.za.",
                RuleMatch.Subject => "Type the words to look for in the subject.",
                _ => "Type the address or part of it.",
            });
        if (rule.MoveTo is null && rule.Category is null && !rule.MarkImportant && !rule.MarkRead)
            problems.Add("Pick at least one thing to do: move it, give it a category, mark it Important or mark it read.");
        if (rule.MoveTo is not null && rule.AccountId is null)
            problems.Add("Moving needs one mailbox, since each mailbox has its own folders.");
        return problems;
    }

    /// <summary>
    /// How far the rules have looked in each mailbox, as kept after a check: each mark the check moved on, and as they are
    /// now where they changed meanwhile (a mailbox removed, or given another address).
    /// </summary>
    public static IReadOnlyDictionary<string, T> MarksNow<T>(IReadOnlyDictionary<string, T> now, IReadOnlyDictionary<string, T> before, IReadOnlyDictionary<string, T> after)
    {
        var marks = now.ToDictionary();
        foreach (var (mailbox, mark) in after)
            if (EqualityComparer<T>.Default.Equals(now.GetValueOrDefault(mailbox), before.GetValueOrDefault(mailbox)) && now.ContainsKey(mailbox) == before.ContainsKey(mailbox))
                marks[mailbox] = mark;
        return marks;
    }

    /// <summary>
    /// The rules once a folder is renamed: those moving mail into it, or into a folder inside it, follow it to the new
    /// path, so they don't go on moving mail into a folder that is no longer there.
    /// </summary>
    public static IReadOnlyList<MailRule> FolderRenamed(IEnumerable<MailRule> rules, string accountId, string oldPath, string newPath, string? separator = null) =>
        rules.Select(r => r.AccountId == accountId && r.MoveTo is { } to && FolderNames.IsAtOrInside(to, oldPath, separator)
                ? r with { MoveTo = newPath + to[oldPath.Length..] }
                : r)
            .ToList();

    /// <summary>The rules that move mail into this folder, or into a folder inside it.</summary>
    public static IReadOnlyList<MailRule> MovingInto(IEnumerable<MailRule> rules, string accountId, string path, string? separator = null) =>
        rules.Where(r => r.AccountId == accountId && r.MoveTo is { } to && FolderNames.IsAtOrInside(to, path, separator)).ToList();

    /// <summary>The rules once a category is removed: none gives it any more, and one that did nothing else goes.</summary>
    public static IReadOnlyList<MailRule> CategoryRemoved(IEnumerable<MailRule> rules, string keyword) =>
        [.. rules.Select(r => string.Equals(r.Category, keyword, StringComparison.OrdinalIgnoreCase) ? r with { Category = null } : r)
            .Where(r => r.MoveTo is not null || r.Category is not null || r.MarkImportant || r.MarkRead)];

    /// <summary>Whether two rules do the same thing to the same mail, so the second would add nothing.</summary>
    public static bool Same(MailRule a, MailRule b) =>
        a.AccountId == b.AccountId && a.Match == b.Match && a.Text.Trim().Equals(b.Text.Trim(), StringComparison.OrdinalIgnoreCase)
        && a.MoveTo == b.MoveTo && string.Equals(a.Category, b.Category, StringComparison.OrdinalIgnoreCase)
        && a.MarkImportant == b.MarkImportant && a.MarkRead == b.MarkRead;

    public static bool Matches(MailRule rule, MailSummary mail)
    {
        if (!rule.On || string.IsNullOrWhiteSpace(rule.Text) || (rule.AccountId is not null && rule.AccountId != mail.AccountId))
            return false;
        var text = rule.Text.Trim();
        var from = mail.From?.Address ?? "";
        return rule.Match switch
        {
            RuleMatch.Sender => HasAddress(from, text),
            // A whole address typed where the domain goes is that person's mail, as the rule's own words say.
            RuleMatch.Domain when text.IndexOf('@', StringComparison.Ordinal) > 0 => HasAddress(from, text),
            RuleMatch.Domain => DomainOf(from) is { Length: > 0 } domain
                && (domain.Equals(text.TrimStart('@'), StringComparison.OrdinalIgnoreCase)
                    || domain.EndsWith("." + text.TrimStart('@'), StringComparison.OrdinalIgnoreCase)),
            RuleMatch.Subject => mail.Subject.Contains(text, StringComparison.OrdinalIgnoreCase),
            RuleMatch.To => mail.To.Concat(mail.Cc).Any(p => HasAddress(p.Address, text)),
            _ => false,
        };
    }

    // A whole address typed (ann@x.co.za) is that person's, not anyone whose address ends the same way (joann@x.co.za).
    // Part of one ("accounts@", "karoo") is looked for anywhere in it.
    private static bool HasAddress(string address, string typed) =>
        typed.IndexOf('@', StringComparison.Ordinal) is var at && at > 0 && at < typed.Length - 1
            ? address.Trim().StartsWith(typed, StringComparison.OrdinalIgnoreCase)
            : address.Contains(typed, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// What every rule that matches wants done to each mail, taken together: categories add up, Important and read
    /// add up, and the first matching rule that moves decides where the mail goes. Mail no rule touches is left out.
    /// </summary>
    public static IReadOnlyList<RuleOutcome> Apply(IEnumerable<MailRule> rules, IEnumerable<MailSummary> mail)
    {
        var list = rules.Where(r => r.On).ToList();
        var outcomes = new List<RuleOutcome>();
        foreach (var m in mail)
        {
            var hits = list.Where(r => Matches(r, m)).ToList();
            if (hits.Count == 0)
                continue;
            var outcome = new RuleOutcome(m,
                hits.Select(r => r.MoveTo).FirstOrDefault(p => p is not null && p != m.Folder),
                hits.Select(r => r.Category).OfType<string>().Distinct().Where(k => !MailCategories.Has(m, k)).ToList(),
                hits.Any(r => r.MarkImportant) && !m.Flagged,
                hits.Any(r => r.MarkRead) && !m.Seen);
            if (outcome.DoesAnything)
                outcomes.Add(outcome);
        }
        return outcomes;
    }

    /// <summary>
    /// Inbox mail that arrived since the rules last looked. The first time a mailbox is seen nothing is picked,
    /// so turning rules on doesn't rework the whole inbox; "Run on this folder" does that on purpose.
    /// </summary>
    /// <param name="lookedAt">
    /// When the inbox was last read before this. Mail from well before that isn't arriving now: it was moved back in, by
    /// hand or by Undo, and gets a new number for it, so the rules leave it where the person put it.
    /// </param>
    public static (IReadOnlyList<MailSummary> Fresh, uint RanUpTo) Arrived(IReadOnlyList<MailSummary> inbox, uint? ranUpTo, DateTimeOffset? lookedAt = null)
    {
        var highest = inbox.Count == 0 ? 0 : inbox.Max(m => m.Uid);
        if (ranUpTo is not { } mark)
            return ([], highest);
        // An empty inbox keeps its mark: it may be this PC's copy being fetched again.
        if (inbox.Count == 0)
            return ([], mark);
        // Nothing above the mark, and the newest below it: the newest went elsewhere, or the server numbered the inbox
        // afresh (from 1 again). The mark comes down to the newest here, so mail arriving after either is seen.
        if (highest < mark)
            return ([], highest);
        return (inbox.Where(m => m.Uid > mark && !(lookedAt is { } then && m.Date < then - LateBy)).ToList(), highest);
    }

    /// <summary>How long a mail can take to get here and still count as arriving now.</summary>
    public static readonly TimeSpan LateBy = TimeSpan.FromDays(3);

    /// <summary>
    /// The outcomes with a move into a folder that is no longer there (removed or renamed on another PC, say) taken out:
    /// that mail stays where it is and still gets its marks. Also the folders that were missing, to tell the person.
    /// </summary>
    public static (IReadOnlyList<RuleOutcome> Outcomes, IReadOnlyList<string> Missing) WithoutMissing(IReadOnlyList<RuleOutcome> outcomes, IReadOnlyCollection<string> folders)
    {
        bool Gone(RuleOutcome o) => o.MoveTo is { } to && !folders.Contains(to);
        return ([.. outcomes.Select(o => Gone(o) ? o with { MoveTo = null } : o).Where(o => o.DoesAnything)],
            [.. outcomes.Where(Gone).Select(o => o.MoveTo!).Distinct(StringComparer.Ordinal)]);
    }

    /// <summary>
    /// What running the rules would do, before it is done: "12 mails would change: 9 go to Banking, 3 get Accounts and 5
    /// are marked read." <paramref name="folderName"/> and <paramref name="categoryName"/> give the names shown.
    /// </summary>
    public static string Preview(IReadOnlyList<RuleOutcome> outcomes, Func<string, string, string> folderName, Func<string, string> categoryName)
    {
        string N(int n, string one, string many) => $"{n} {(n == 1 ? one : many)}";
        var parts = outcomes.Where(o => o.MoveTo is not null).GroupBy(o => folderName(o.Mail.AccountId, o.MoveTo!)).OrderByDescending(g => g.Count())
                .Select(g => N(g.Count(), "goes", "go") + " to " + g.Key)
            .Concat(outcomes.SelectMany(o => o.Categories).GroupBy(categoryName).OrderByDescending(g => g.Count()).Select(g => N(g.Count(), "gets", "get") + " " + g.Key))
            .ToList();
        if (outcomes.Count(o => o.MarkImportant) is > 0 and var important)
            parts.Add(N(important, "is", "are") + " marked Important");
        if (outcomes.Count(o => o.MarkRead) is > 0 and var read)
            parts.Add(N(read, "is", "are") + " marked read");
        var said = parts.Count > 1 ? string.Join(", ", parts.Take(parts.Count - 1)) + " and " + parts[^1] : string.Concat(parts);
        return $"{N(outcomes.Count, "mail", "mails")} would change: {said}.";
    }

    /// <summary>How many Message-IDs the rules remember having run on (<see cref="MailRuleSettings.RanOn"/>).</summary>
    public const int RanOnKept = 500;

    /// <summary>Fresh mail the rules haven't run on before, and the remembered list with it added.</summary>
    public static (IReadOnlyList<MailSummary> Fresh, IReadOnlyList<string> RanOn) NotRunOn(IReadOnlyList<MailSummary> fresh, IReadOnlyList<string> ranOn)
    {
        var before = ranOn.ToHashSet(StringComparer.Ordinal);
        var left = fresh.Where(m => string.IsNullOrEmpty(m.MessageId) || !before.Contains(m.MessageId)).ToList();
        var kept = ranOn.Concat(left.Select(m => m.MessageId).OfType<string>().Where(id => id.Length > 0)).Distinct(StringComparer.Ordinal).ToList();
        return (left, kept.Count > RanOnKept ? kept[^RanOnKept..] : kept);
    }

    /// <summary>
    /// The rule in a sentence: "Mail from fnb.co.za goes to Banking, gets Accounts and is marked read."
    /// <paramref name="folderName"/> and <paramref name="categoryName"/> turn a path and keyword into what Eddie sees.
    /// </summary>
    public static string Describe(MailRule rule, Func<string, string> folderName, Func<string, string> categoryName)
    {
        var text = rule.Text.Trim();
        var who = rule.Match switch
        {
            RuleMatch.Domain => $"Mail from {text.TrimStart('@')}",
            RuleMatch.Sender => $"Mail from an address with \"{text}\"",
            RuleMatch.Subject => $"Mail with \"{text}\" in the subject",
            _ => $"Mail sent to \"{text}\"",
        };
        var actions = new List<string>();
        if (rule.MoveTo is { } path)
            actions.Add("goes to " + folderName(path));
        if (rule.Category is { } keyword)
            actions.Add("gets " + categoryName(keyword));
        if (rule.MarkImportant)
            actions.Add("is marked Important");
        if (rule.MarkRead)
            actions.Add("is marked read");
        var said = actions.Count switch
        {
            0 => "is left alone",
            1 => actions[0],
            _ => string.Join(", ", actions.Take(actions.Count - 1)) + " and " + actions[^1],
        };
        return $"{who} {said}.";
    }

    private static string DomainOf(string address) => address.LastIndexOf('@') is var at and >= 0 ? address[(at + 1)..].Trim() : "";
}

/// <summary>
/// Put back for a rule Claude or ChatGPT made, changed or removed: the rule as it was (none, when they made it) is kept
/// with the change, and putting it back makes the rules as they were for that one rule, leaving the others as they are.
/// </summary>
public static class MailRuleUndo
{
    /// <summary>The field the change is kept under in the list of what assistants changed.</summary>
    public const string Field = "mail-rule";

    private sealed record Kept(string Id, MailRule? Was);

    public static string Keep(string id, MailRule? was) => System.Text.Json.JsonSerializer.Serialize(new Kept(id, was));

    /// <summary>The rules with that one rule as it was, or null when what was kept can't be read.</summary>
    public static IReadOnlyList<MailRule>? PutBack(IReadOnlyList<MailRule> rules, string? kept)
    {
        Kept? read;
        try
        {
            read = string.IsNullOrWhiteSpace(kept) ? null : System.Text.Json.JsonSerializer.Deserialize<Kept>(kept);
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
        if (read is null || string.IsNullOrEmpty(read.Id))
            return null;
        if (read.Was is null)
            return [.. rules.Where(r => r.Id != read.Id)];
        return rules.Any(r => r.Id == read.Id)
            ? [.. rules.Select(r => r.Id == read.Id ? read.Was : r)]
            : [.. rules, read.Was];
    }
}
