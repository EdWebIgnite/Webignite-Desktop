using System.Text.RegularExpressions;

namespace Webignite.Core.Mail;

/// <summary>The five groups mail is sorted into for the people the assistant works for.</summary>
public enum TriageGroup { WantsTime, WantsMoney, Decision, Family, Fyi }

/// <summary>What the person has taught the sorting: a group for a sender, or for everyone at a domain.</summary>
public sealed record TriageLearning
{
    public IReadOnlyDictionary<string, TriageGroup> Senders { get; init; } = new Dictionary<string, TriageGroup>();
    public IReadOnlyDictionary<string, TriageGroup> Domains { get; init; } = new Dictionary<string, TriageGroup>();
}

/// <summary>
/// Inbox triage: each new mail gets a suggested group (Wants time, Wants money, Needs a decision, Family, FYI), kept
/// on the server as one of the mail categories so phones see it too. Words in the subject and preview suggest the
/// group; what the person corrects is learned for that sender (and, after two of them agree, their domain), and
/// learning wins over words. Nothing is sorted until the person clicks Sort into groups.
/// </summary>
public static partial class Triage
{
    /// <summary>The groups as mail categories: keyword, name and colour. The keywords stay the same if a group is renamed.</summary>
    public static readonly IReadOnlyList<(TriageGroup Group, string Keyword, string Name, string Colour)> Groups =
    [
        (TriageGroup.WantsTime, "wants-time", "Wants time", "blue"),
        (TriageGroup.WantsMoney, "wants-money", "Wants money", "orange"),
        (TriageGroup.Decision, "decision", "Needs a decision", "purple"),
        (TriageGroup.Family, "family", "Family", "pink"),
        (TriageGroup.Fyi, "fyi", "FYI", "grey"),
    ];

    public static string Keyword(TriageGroup group) => Groups.First(g => g.Group == group).Keyword;
    public static string Name(TriageGroup group) => Groups.First(g => g.Group == group).Name;
    public static TriageGroup? OfKeyword(string keyword) =>
        Groups.FirstOrDefault(g => g.Keyword.Equals(keyword, StringComparison.OrdinalIgnoreCase)) is { Keyword: not null } found ? found.Group : null;

    /// <summary>The group a mail is already in, if any.</summary>
    public static TriageGroup? Current(MailSummary mail) => mail.Keywords.Select(OfKeyword).FirstOrDefault(g => g is not null);

    /// <summary>The categories to add so every group has one, keeping any the person already has.</summary>
    public static IReadOnlyList<MailCategory> WithGroups(IReadOnlyList<MailCategory> existing) =>
        [.. existing, .. Groups.Where(g => existing.All(c => !c.Keyword.Equals(g.Keyword, StringComparison.OrdinalIgnoreCase)))
            .Select(g => new MailCategory(g.Keyword, g.Name, g.Colour))];

    [GeneratedRegex(@"\b(meet(ing)?|call|catch[- ]?up|zoom|teams|diary|availab(le|ility)|free (on|at)|calendar|appointment|slot|coffee|lunch|chat|visit)\b", RegexOptions.IgnoreCase)]
    private static partial Regex TimeWords();

    [GeneratedRegex(@"\b(invoice|payment|pay|paid|quote|price|cost|fee|overdue|remittance|refund|budget|statement|£|\$|€)", RegexOptions.IgnoreCase)]
    private static partial Regex MoneyWords();

    [GeneratedRegex(@"\b(approve|approval|decide|decision|sign[- ]?off|go ahead|which (one|option)|should we|confirm|choose|your call|let me know if)\b", RegexOptions.IgnoreCase)]
    private static partial Regex DecisionWords();

    [GeneratedRegex(@"\b(school|term|club|nursery|parents?|half[- ]term|pick[- ]?up|birthday|dentist|gp|swimming|ballet|football)\b", RegexOptions.IgnoreCase)]
    private static partial Regex FamilyWords();

    /// <summary>
    /// The group to suggest: what was learned for the sender, then their domain, then family addresses, then words
    /// (a decision first, as asking for money or time to decide something is still a decision), else FYI.
    /// </summary>
    public static TriageGroup Suggest(MailSummary mail, TriageLearning learned, IReadOnlyCollection<string> familyAddresses)
    {
        var address = mail.From?.Address?.Trim().ToLowerInvariant() ?? "";
        if (address.Length > 0 && learned.Senders.TryGetValue(address, out var bySender))
            return bySender;
        if (Domain(address) is { } domain && learned.Domains.TryGetValue(domain, out var byDomain))
            return byDomain;
        if (address.Length > 0 && familyAddresses.Contains(address, StringComparer.OrdinalIgnoreCase))
            return TriageGroup.Family;
        var text = mail.Subject + " " + mail.Preview;
        if (DecisionWords().IsMatch(text))
            return TriageGroup.Decision;
        if (MoneyWords().IsMatch(text))
            return TriageGroup.WantsMoney;
        if (TimeWords().IsMatch(text))
            return TriageGroup.WantsTime;
        if (FamilyWords().IsMatch(text))
            return TriageGroup.Family;
        return TriageGroup.Fyi;
    }

    /// <summary>
    /// Learns from the person putting a mail in a group: its sender always goes there from now on; once two
    /// senders at one domain agree, the domain does too (except the big mail providers, which aren't one business).
    /// </summary>
    public static TriageLearning Learn(TriageLearning learned, MailSummary mail, TriageGroup group)
    {
        var address = mail.From?.Address?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(address))
            return learned;
        var senders = new Dictionary<string, TriageGroup>(learned.Senders, StringComparer.OrdinalIgnoreCase) { [address] = group };
        var domains = new Dictionary<string, TriageGroup>(learned.Domains, StringComparer.OrdinalIgnoreCase);
        if (Domain(address) is { } domain && !Providers.Contains(domain)
            && senders.Count(s => Domain(s.Key) == domain && s.Value == group) >= 2)
            domains[domain] = group;
        return new TriageLearning { Senders = senders, Domains = domains };
    }

    private static readonly HashSet<string> Providers = new(StringComparer.OrdinalIgnoreCase)
    {
        "gmail.com", "googlemail.com", "outlook.com", "hotmail.com", "hotmail.co.uk", "live.com", "yahoo.com", "yahoo.co.uk", "icloud.com", "me.com", "aol.com", "btinternet.com", "sky.com",
    };

    private static string? Domain(string address) => address.LastIndexOf('@') is var at and > 0 && at < address.Length - 1 ? address[(at + 1)..] : null;

    /// <summary>The inbox mail not yet in any group, each with the group it would go in.</summary>
    public static IReadOnlyList<(MailSummary Mail, TriageGroup Group)> ToSort(IEnumerable<MailSummary> inbox, TriageLearning learned, IReadOnlyCollection<string> familyAddresses) =>
        [.. inbox.Where(m => Current(m) is null).Select(m => (m, Suggest(m, learned, familyAddresses)))];
}
