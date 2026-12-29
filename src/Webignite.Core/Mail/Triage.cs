using System.Text.RegularExpressions;

namespace Webignite.Core.Mail;

/// <summary>
/// A group mail is sorted into, kept on the server as a mail category (its keyword), so phones see it too. Words are
/// what puts a mail in it by itself, besides what the person teaches by moving mail there.
/// </summary>
public sealed record TriageGroupDef(string Keyword, string Name, string Colour)
{
    /// <summary>Words or short phrases in the subject or the start of a mail that put it in this group.</summary>
    public IReadOnlyList<string> Words { get; init; } = [];

    /// <summary>A group the person made in Settings (its keyword starts with "own-").</summary>
    public bool Own { get; init; }
}

/// <summary>The groups the person added themselves (Settings, Mail, Sorting groups). Setting <c>triage-groups</c>.</summary>
public sealed record TriageSettings
{
    public IReadOnlyList<TriageGroupDef> Own { get; init; } = [];
}

/// <summary>
/// What the person has taught the sorting: a group (its keyword) for a sender, or for everyone at a domain. Saved
/// before the groups became a list as "wants_time" and the like, which <see cref="Triage.Normalize"/> reads the same.
/// </summary>
public sealed record TriageLearning
{
    /// <summary>Each sender's usual group: set by the first correction of their mail, and used for all of it.</summary>
    public IReadOnlyDictionary<string, string> Senders { get; init; } = new Dictionary<string, string>();

    public IReadOnlyDictionary<string, string> Domains { get; init; } = new Dictionary<string, string>();

    /// <summary>
    /// Exceptions to a sender's usual group, one per kind of mail (its subject with numbers and dates taken out,
    /// <see cref="MoneyMail.Shape"/>): a client whose support mail is in Support and whose invoices are corrected to
    /// Invoices and payments keeps both, rather than all their mail following the last correction.
    /// </summary>
    public IReadOnlyList<TriageLesson> Lessons { get; init; } = [];
}

/// <summary>Mail from <see cref="Sender"/> whose subject has this <see cref="Shape"/> goes in this group.</summary>
public sealed record TriageLesson(string Sender, string Shape, string Group);

/// <summary>
/// Inbox triage: each new mail gets a suggested group, kept on the server as one of the mail categories. Webignite's
/// own groups are Quote requests, Support, Invoices and payments, Meetings and calls, Needs a decision and FYI (and
/// Family with the personal assistant tools), and the person can add their own with words of their own. Words in the
/// subject and preview suggest the group; what the person corrects is learned for that sender (and, after two of them
/// agree, their domain), and learning wins over words. The first correction sets where a sender's mail usually goes;
/// a later one to another group is kept for their mail like it only, so a sender who writes about different things
/// isn't all moved by one correction. Nothing is sorted until the person clicks Sort into groups or
/// the morning sweep does it.
/// </summary>
public static partial class Triage
{
    // The keywords stay the same if a group is renamed; the first two kept their old keywords when they were renamed
    // from Wants time and Wants money, so mail already sorted stays in them.
    public const string Meetings = "wants-time";
    public const string Money = "wants-money";
    public const string Decision = "decision";
    public const string Family = "family";
    public const string Fyi = "fyi";
    public const string Quotes = "quotes";
    public const string Support = "support";

    /// <summary>Webignite's own groups, in the order they are listed and counted.</summary>
    public static readonly IReadOnlyList<TriageGroupDef> BuiltIn =
    [
        new(Quotes, "Quote requests", "blue"),
        new(Support, "Support", "teal"),
        new(Money, "Invoices and payments", "orange"),
        new(Meetings, "Meetings and calls", "indigo"),
        new(Decision, "Needs a decision", "purple"),
        new(Family, "Family", "pink"),
        new(Fyi, "FYI", "grey"),
    ];

    /// <summary>
    /// The groups in use: Webignite's own, Family only with the personal assistant tools, and the person's own before FYI.
    /// </summary>
    public static IReadOnlyList<TriageGroupDef> Groups(IReadOnlyList<TriageGroupDef>? own = null, bool family = false) =>
        [.. BuiltIn.Where(g => g.Keyword is not (Fyi or Family) || (g.Keyword == Family && family)),
         .. (own ?? []).Where(g => g.Keyword.Length > 0 && BuiltIn.All(b => b.Keyword != g.Keyword)),
         .. BuiltIn.Where(g => g.Keyword == Fyi)];

    /// <summary>The default list, for callers that don't know the person's own groups.</summary>
    public static IReadOnlyList<TriageGroupDef> Default { get; } = Groups();

    /// <summary>A keyword as stored now: "wants_time" (as learning was once saved) reads as "wants-time".</summary>
    public static string Normalize(string keyword) => keyword.Trim().Replace('_', '-').ToLowerInvariant();

    /// <summary>
    /// The keyword for a group the person names: "own-" and the name in plain letters without accents, e.g. "own-hosting",
    /// as mail servers take nothing else in one. A name in another alphabet goes by a number made from it.
    /// </summary>
    public static string OwnKeyword(string name)
    {
        var folded = Writing.PlainText.Fold(name.Trim());
        var plain = string.Join('-', new string([.. folded.Select(c => char.IsAsciiLetterOrDigit(c) ? c : '-')]).Split('-', StringSplitOptions.RemoveEmptyEntries));
        if (plain.Length == 0 && folded.Any(char.IsLetterOrDigit))
            plain = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(folded)))[..10];
        return plain.Length == 0 ? "" : "own-" + plain;
    }

    /// <summary>The group's name, or the keyword itself for one no longer in the list.</summary>
    public static string Name(string keyword, IReadOnlyList<TriageGroupDef>? groups = null) =>
        (groups ?? BuiltIn).FirstOrDefault(g => g.Keyword == Normalize(keyword))?.Name ?? keyword;

    /// <summary>The keyword when it is one of the groups (Webignite's or the person's own); null otherwise.</summary>
    public static string? OfKeyword(string keyword, IReadOnlyList<TriageGroupDef>? groups = null)
    {
        var normal = Normalize(keyword);
        return groups is not null ? groups.Any(g => g.Keyword == normal) ? normal : null
            : BuiltIn.Any(g => g.Keyword == normal) || normal.StartsWith("own-", StringComparison.Ordinal) ? normal : null;
    }

    /// <summary>The group a mail is already in, if any.</summary>
    public static string? Current(MailSummary mail, IReadOnlyList<TriageGroupDef>? groups = null) =>
        mail.Keywords.Select(k => OfKeyword(k, groups)).FirstOrDefault(g => g is not null);

    /// <summary>The categories to add so every group has one, keeping any the person already has (and their names for them).</summary>
    public static IReadOnlyList<MailCategory> WithGroups(IReadOnlyList<MailCategory> existing, IReadOnlyList<TriageGroupDef>? groups = null) =>
        [.. existing, .. (groups ?? Default).Where(g => existing.All(c => !c.Keyword.Equals(g.Keyword, StringComparison.OrdinalIgnoreCase)))
            .Select(g => new MailCategory(g.Keyword, g.Name, g.Colour))];

    /// <summary>
    /// The categories with Webignite's old group names (Wants time, Wants money) given the new ones, unless the person
    /// renamed them; the keywords are the same, so the mail in them stays.
    /// </summary>
    public static IReadOnlyList<MailCategory> RenameOld(IReadOnlyList<MailCategory> existing) =>
        [.. existing.Select(c => (c.Keyword, c.Name) switch
        {
            (Meetings, "Wants time") => c with { Name = "Meetings and calls" },
            (Money, "Wants money") => c with { Name = "Invoices and payments" },
            _ => c,
        })];

    [GeneratedRegex(@"\b(meet(ing)?|call|catch[- ]?up|zoom|teams|diary|availab(le|ility)|free (on|at)|calendar|appointment|slot|coffee|lunch|chat|visit)\b", RegexOptions.IgnoreCase)]
    private static partial Regex TimeWords();

    [GeneratedRegex(@"\b(invoice|payment|pay|paid|fee|overdue|remittance|refund|statement|proof of payment|pop|eft|debit order|receipt)\b|£|\$|€|\bR ?\d", RegexOptions.IgnoreCase)]
    private static partial Regex MoneyWords();

    [GeneratedRegex(@"\b(approve|approval|decide|decision|sign[- ]?off|go ahead|which (one|option)|should we|confirm|choose|your call|let me know if)\b", RegexOptions.IgnoreCase)]
    private static partial Regex DecisionWords();

    [GeneratedRegex(@"\b(quote|quotation|estimate|proposal|pricing|price|cost(ing)?|how much|new (web)?site|redesign|rebuild|build (us )?a)\b", RegexOptions.IgnoreCase)]
    private static partial Regex QuoteWords();

    [GeneratedRegex(@"\b(not working|isn'?t working|broken|down|error|bug|issue|problem|can'?t log ?in|cannot log ?in|locked out|help|urgent|hacked|not loading|crash(ed)?|fix|support)\b", RegexOptions.IgnoreCase)]
    private static partial Regex SupportWords();

    [GeneratedRegex(@"\b(school|term|club|nursery|parents?|half[- ]term|pick[- ]?up|birthday|dentist|gp|swimming|ballet|football)\b", RegexOptions.IgnoreCase)]
    private static partial Regex FamilyWords();

    /// <summary>
    /// The group to suggest: what was learned for the sender, then their domain, then family addresses, then the
    /// person's own groups' words, then Webignite's words (a decision first, as asking for money or time to decide
    /// something is still a decision; support before quotes, as "price is wrong on the site" is a fix), else FYI.
    /// </summary>
    public static string Suggest(MailSummary mail, TriageLearning learned, IReadOnlyCollection<string> familyAddresses, IReadOnlyList<TriageGroupDef>? groups = null)
    {
        groups ??= Default;
        bool InUse(string keyword) => groups.Any(g => g.Keyword == keyword);
        var address = mail.From?.Address?.Trim().ToLowerInvariant() ?? "";
        if (address.Length > 0 && LessonFor(learned, address, MoneyMail.Shape(mail.Subject)) is { } lesson && InUse(Normalize(lesson.Group)))
            return Normalize(lesson.Group);
        if (address.Length > 0 && learned.Senders.TryGetValue(address, out var bySender) && InUse(Normalize(bySender)))
            return Normalize(bySender);
        if (Domain(address) is { } domain && learned.Domains.TryGetValue(domain, out var byDomain) && InUse(Normalize(byDomain)))
            return Normalize(byDomain);
        if (InUse(Family) && address.Length > 0 && familyAddresses.Contains(address, StringComparer.OrdinalIgnoreCase))
            return Family;
        var text = mail.Subject + " " + mail.Preview;
        foreach (var own in groups.Where(g => g.Own && g.Words.Count > 0))
            if (own.Words.Any(w => w.Trim().Length > 0 && Regex.IsMatch(text, $@"(?<!\w){Regex.Escape(w.Trim())}(?!\w)", RegexOptions.IgnoreCase)))
                return own.Keyword;
        if (DecisionWords().IsMatch(text) && InUse(Decision))
            return Decision;
        if (SupportWords().IsMatch(text) && InUse(Support))
            return Support;
        if (QuoteWords().IsMatch(text) && InUse(Quotes))
            return Quotes;
        if (MoneyWords().IsMatch(text) && InUse(Money))
            return Money;
        if (TimeWords().IsMatch(text) && InUse(Meetings))
            return Meetings;
        if (FamilyWords().IsMatch(text) && InUse(Family))
            return Family;
        return Fyi;
    }

    /// <summary>Lessons kept, newest last; the oldest go beyond this.</summary>
    public const int LessonsKept = 500;

    private static TriageLesson? LessonFor(TriageLearning learned, string sender, string shape) =>
        learned.Lessons.LastOrDefault(l => l.Sender == sender && l.Shape == shape);

    /// <summary>
    /// Learns from the person putting a mail in a group. The first time for a sender, their mail usually goes there
    /// from now on; once two senders at one domain agree, the domain does too (except the big mail providers, which
    /// aren't one business). After that, a mail of theirs put somewhere else is learned for their mail like it only
    /// (the same subject, numbers and dates aside), and put back in their usual group, that exception goes.
    /// </summary>
    public static TriageLearning Learn(TriageLearning learned, MailSummary mail, string keyword)
    {
        var address = mail.From?.Address?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(address))
            return learned;
        var group = Normalize(keyword);
        var shape = MoneyMail.Shape(mail.Subject);
        var senders = learned.Senders.ToDictionary(s => s.Key, s => Normalize(s.Value), StringComparer.OrdinalIgnoreCase);
        var lessons = learned.Lessons.Where(l => !(l.Sender == address && l.Shape == shape)).ToList();
        if (!senders.TryGetValue(address, out var usual))
            senders[address] = group;
        else if (usual != group)
            lessons.Add(new TriageLesson(address, shape, group));
        var domains = learned.Domains.ToDictionary(s => s.Key, s => Normalize(s.Value), StringComparer.OrdinalIgnoreCase);
        if (Domain(address) is { } domain && !Providers.Contains(domain)
            && senders.Count(s => Domain(s.Key) == domain && s.Value == group) >= 2)
            domains[domain] = group;
        return new TriageLearning { Senders = senders, Domains = domains, Lessons = lessons.Count > LessonsKept ? lessons[^LessonsKept..] : lessons };
    }

    private static readonly HashSet<string> Providers = new(StringComparer.OrdinalIgnoreCase)
    {
        "gmail.com", "googlemail.com", "outlook.com", "hotmail.com", "hotmail.co.uk", "live.com", "yahoo.com", "yahoo.co.uk", "icloud.com", "me.com", "aol.com", "btinternet.com", "sky.com",
        "webmail.co.za", "mweb.co.za", "telkomsa.net", "vodamail.co.za", "iafrica.com",
    };

    private static string? Domain(string address) => address.LastIndexOf('@') is var at and > 0 && at < address.Length - 1 ? address[(at + 1)..] : null;

    /// <summary>The inbox mail not yet in any group, each with the group it would go in.</summary>
    public static IReadOnlyList<(MailSummary Mail, string Group)> ToSort(IEnumerable<MailSummary> inbox, TriageLearning learned, IReadOnlyCollection<string> familyAddresses,
        IReadOnlyList<TriageGroupDef>? groups = null) =>
        [.. inbox.Where(m => Current(m, groups) is null).Select(m => (m, Suggest(m, learned, familyAddresses, groups)))];
}
