using Webignite.Core.Mail;
using Webignite.Data;

namespace Webignite.Mail;

/// <summary>
/// Claude and ChatGPT making mail rules (filters) for new mail: one mailbox at a time, the same rules Eddie makes in
/// Mail, Rules, where they show and can be switched off or removed. Each one made is written in the list of what they
/// changed. A rule only ever moves, marks or gives a category: it never deletes mail.
/// </summary>
public sealed partial class AssistantTools
{
    /// <summary>More rules than this is a sign something is making them in a loop.</summary>
    public const int MostRules = 200;

    public sealed record RuleInfo(string Id, string Mailbox, string Said, bool On);

    public sealed record RuleMade(string Id, string Mailbox, string Said, bool AlreadyThere, string Note);

    /// <summary>The rules for the mailboxes shared with assistants, with what each does in plain words.</summary>
    public IReadOnlyList<RuleInfo> ListRules()
    {
        var visible = Visible();
        var rules = store.GetSetting<MailRuleSettings>(MailRuleSettings.SettingName) ?? new MailRuleSettings();
        return rules.Rules
            .Select(r => (Rule: r, Account: visible.FirstOrDefault(a => a.Id == r.AccountId)))
            .Where(x => x.Account is not null)
            .Select(x => new RuleInfo(x.Rule.Id, x.Account!.Address, Describe(x.Rule, x.Account), x.Rule.On))
            .ToList();
    }

    /// <summary>
    /// Makes a rule for new mail in one mailbox: mail matching <paramref name="match"/> (sender, domain, subject or to)
    /// and <paramref name="text"/> is moved to a folder, given a category, marked Important or marked read. A rule
    /// that does the same as one already there isn't made twice.
    /// </summary>
    public RuleMade CreateRule(string? mailbox, string? match, string? text, string? moveTo, string? category, bool markImportant, bool markRead, string who)
    {
        var account = OneMailbox(mailbox);
        var kind = (match ?? "").Trim().ToLowerInvariant() switch
        {
            "sender" or "from" => RuleMatch.Sender,
            "domain" => RuleMatch.Domain,
            "subject" => RuleMatch.Subject,
            "to" => RuleMatch.To,
            _ => throw new AssistantException("Say what the rule looks at: sender, domain, subject or to."),
        };
        string? path = null;
        if (!string.IsNullOrWhiteSpace(moveTo))
        {
            var folder = OneFolder(account, moveTo);
            if (folder.Role is FolderRole.Inbox or FolderRole.Drafts)
                throw new AssistantException($"A rule can't move mail to {folder.Name}. Pick another folder, or make one with create_mail_folder.");
            path = folder.Path;
        }
        string? keyword = null;
        if (!string.IsNullOrWhiteSpace(category))
        {
            var categories = store.GetSetting<List<MailCategory>>(MailCategories.SettingName) ?? [];
            var wanted = category.Trim();
            keyword = categories.FirstOrDefault(c => c.Name.Equals(wanted, StringComparison.OrdinalIgnoreCase)
                    || c.Keyword.Equals(wanted, StringComparison.OrdinalIgnoreCase))?.Keyword
                ?? throw new AssistantException(categories.Count == 0
                    ? "Eddie has no mail categories yet. He makes them in Mail."
                    : $"There is no category called {wanted}. The categories are: {string.Join(", ", categories.Select(c => c.Name))}.");
        }
        var rule = new MailRule
        {
            Id = MailRule.NewId(),
            AccountId = account.Id,
            Match = kind,
            Text = (text ?? "").Trim(),
            MoveTo = path,
            Category = keyword,
            MarkImportant = markImportant,
            MarkRead = markRead,
        };
        if (MailRules.Check(rule) is { Count: > 0 } problems)
            throw new AssistantException(string.Join(" ", problems));
        var settings = store.GetSetting<MailRuleSettings>(MailRuleSettings.SettingName) ?? new MailRuleSettings();
        if (settings.Rules.FirstOrDefault(r => MailRules.Same(r, rule)) is { } already)
            return new RuleMade(already.Id, account.Address, Describe(already, account), true,
                already.On ? "That rule is already there." : "That rule is already there, but switched off. Eddie switches it on in Mail, Rules.");
        if (settings.Rules.Count >= MostRules)
            throw new AssistantException($"There are {settings.Rules.Count} mail rules already, which is as many as Ignis keeps. Eddie can remove some in Mail, Rules.");
        store.SetSetting(MailRuleSettings.SettingName, settings with { Rules = [.. settings.Rules, rule] });
        var said = Describe(rule, account);
        AssistantLog.Add(store, clock.GetUtcNow(), who, "mail", account.Id, $"Made a mail rule in {account.Address}: {said}");
        AssistantSignal.Touch(store, "mail", clock);
        return new RuleMade(rule.Id, account.Address, said, false,
            "It works on new mail as it arrives, while Ignis is open. Eddie can run it on the inbox now, switch it off or remove it in Mail, Rules.");
    }

    private string Describe(MailRule rule, MailAccount account)
    {
        var folders = store.ListMailFolders(account.Id);
        var categories = store.GetSetting<List<MailCategory>>(MailCategories.SettingName) ?? [];
        return MailRules.Describe(rule,
            path => folders.FirstOrDefault(f => f.Path == path)?.Name ?? path,
            keyword => categories.FirstOrDefault(c => c.Keyword.Equals(keyword, StringComparison.OrdinalIgnoreCase))?.Name ?? keyword);
    }
}
