using Webignite.Core.Mail;
using Webignite.Data;

namespace Webignite.Mail;

/// <summary>
/// Claude and ChatGPT making mail rules (filters) for new mail: one mailbox at a time, the same rules Eddie makes in
/// Mail, Rules, where they show and can be switched off or removed. They can change and remove rules too. Each rule
/// made, changed or removed is written in the list of what they changed, with Put back. A rule only ever moves, marks
/// or gives a category: it never deletes mail.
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
    // From the rules as stored at that moment: the app changes them too.
    private void ChangeRules(Func<IReadOnlyList<MailRule>, IReadOnlyList<MailRule>> change) =>
        store.ChangeSetting<MailRuleSettings>(MailRuleSettings.SettingName, now => (now ?? new()) with { Rules = change((now ?? new()).Rules) });

    public RuleMade CreateRule(string? mailbox, string? match, string? text, string? moveTo, string? category, bool markImportant, bool markRead, string who)
    {
        var account = OneMailbox(mailbox);
        var kind = RuleKind(match) ?? throw new AssistantException("Say what the rule looks at: sender, domain, subject or to.");
        var path = string.IsNullOrWhiteSpace(moveTo) ? null : RuleFolder(account, moveTo);
        var keyword = string.IsNullOrWhiteSpace(category) ? null : RuleCategory(category);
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
                already.On ? "That rule is already there." : "That rule is already there, but switched off. The user switches it on in Mail, Rules.");
        if (settings.Rules.Count >= MostRules)
            throw new AssistantException($"There are {settings.Rules.Count} mail rules already, which is as many as Ignis keeps. The user can remove some in Mail, Rules.");
        ChangeRules(now => [.. now, rule]);
        var said = Describe(rule, account);
        AssistantLog.Add(store, clock.GetUtcNow(), who, "mail", account.Id, $"Made a mail rule in {account.Address}: {said}",
            field: MailRuleUndo.Field, before: MailRuleUndo.Keep(rule.Id, null));
        AssistantSignal.Touch(store, "mail", clock);
        return new RuleMade(rule.Id, account.Address, said, false,
            "It works on new mail as it arrives, while Ignis is open. The user can run it on the inbox now, switch it off or remove it in Mail, Rules.");
    }

    /// <summary>
    /// Changes a rule: only what is given changes. "none" for <paramref name="moveTo"/> or <paramref name="category"/>
    /// stops it moving mail or giving a category. <paramref name="on"/> switches it on or off.
    /// </summary>
    public RuleMade UpdateRule(string? id, string? match, string? text, string? moveTo, string? category, bool? markImportant, bool? markRead,
        bool? on, string who)
    {
        var (was, account) = OneRule(id);
        var rule = was;
        if (!string.IsNullOrWhiteSpace(match))
            rule = rule with { Match = RuleKind(match) ?? throw new AssistantException("A rule looks at sender, domain, subject or to.") };
        if (text is not null)
            rule = rule with { Text = text.Trim() };
        if (!string.IsNullOrWhiteSpace(moveTo))
            rule = rule with { MoveTo = IsNone(moveTo) ? null : RuleFolder(account, moveTo) };
        if (!string.IsNullOrWhiteSpace(category))
            rule = rule with { Category = IsNone(category) ? null : RuleCategory(category) };
        if (markImportant is { } important)
            rule = rule with { MarkImportant = important };
        if (markRead is { } read)
            rule = rule with { MarkRead = read };
        if (on is { } isOn)
            rule = rule with { On = isOn };
        if (rule == was)
            return new RuleMade(was.Id, account.Address, Describe(was, account), true, "Nothing changed: the rule already does that.");
        if (MailRules.Check(rule) is { Count: > 0 } problems)
            throw new AssistantException(string.Join(" ", problems));
        ChangeRules(now => [.. now.Select(r => r.Id == rule.Id ? rule : r)]);
        var said = Describe(rule, account);
        AssistantLog.Add(store, clock.GetUtcNow(), who, "mail", account.Id,
            $"Changed a mail rule in {account.Address}. Now: {said}{(rule.On ? "" : " Switched off.")} Before: {Describe(was, account)}{(was.On ? "" : " Switched off.")}",
            field: MailRuleUndo.Field, before: MailRuleUndo.Keep(was.Id, was));
        AssistantSignal.Touch(store, "mail", clock);
        return new RuleMade(rule.Id, account.Address, said, false, rule.On ? "Changed. The user can put it back from the list of what you changed." : "Changed, and switched off.");
    }

    /// <summary>Removes a rule. Eddie can put it back from the list of what assistants changed.</summary>
    public RuleInfo DeleteRule(string? id, string who)
    {
        var (rule, account) = OneRule(id);
        ChangeRules(now => [.. now.Where(r => r.Id != rule.Id)]);
        var said = Describe(rule, account);
        AssistantLog.Add(store, clock.GetUtcNow(), who, "mail", account.Id, $"Removed a mail rule from {account.Address}: {said}",
            field: MailRuleUndo.Field, before: MailRuleUndo.Keep(rule.Id, rule));
        AssistantSignal.Touch(store, "mail", clock);
        return new RuleInfo(rule.Id, account.Address, said, false);
    }

    /// <summary>A rule by its id from list_mail_rules, in a mailbox shared with assistants.</summary>
    private (MailRule Rule, MailAccount Account) OneRule(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
            throw new AssistantException("Say which rule: its id from list_mail_rules.");
        var rules = store.GetSetting<MailRuleSettings>(MailRuleSettings.SettingName) ?? new MailRuleSettings();
        var rule = rules.Rules.FirstOrDefault(r => r.Id == id.Trim());
        var account = rule is null ? null : Visible().FirstOrDefault(a => a.Id == rule.AccountId);
        return rule is null || account is null
            ? throw new AssistantException("There is no rule with that id in a mailbox shared with assistants. See list_mail_rules.")
            : (rule, account);
    }

    private static RuleMatch? RuleKind(string? match) => (match ?? "").Trim().ToLowerInvariant() switch
    {
        "sender" or "from" => RuleMatch.Sender,
        "domain" => RuleMatch.Domain,
        "subject" => RuleMatch.Subject,
        "to" => RuleMatch.To,
        _ => null,
    };

    private string RuleFolder(MailAccount account, string moveTo)
    {
        var folder = OneFolder(account, moveTo);
        if (folder.Role is FolderRole.Inbox or FolderRole.Drafts or FolderRole.Trash or FolderRole.Junk)
            throw new AssistantException(folder.Role is FolderRole.Trash or FolderRole.Junk
                ? $"An assistant's rule can't move mail to {folder.Name}: deleting is the user's. They can make that rule themselves in Mail, Rules."
                : $"A rule can't move mail to {folder.Name}. Pick another folder, or make one with create_mail_folder.");
        if (Snooze.IsSnoozeFolder(folder))
            throw new AssistantException($"{folder.Name} is where Ignis keeps mail put away until later, and nothing would bring this back. Pick another folder.");
        return folder.Path;
    }

    private string RuleCategory(string category)
    {
        var categories = store.GetSetting<List<MailCategory>>(MailCategories.SettingName) ?? [];
        var wanted = category.Trim();
        return categories.FirstOrDefault(c => c.Name.Equals(wanted, StringComparison.OrdinalIgnoreCase)
                || c.Keyword.Equals(wanted, StringComparison.OrdinalIgnoreCase))?.Keyword
            ?? throw new AssistantException(categories.Count == 0
                ? "The user has no mail categories yet. They make them in Mail."
                : $"There is no category called {wanted}. The categories are: {string.Join(", ", categories.Select(c => c.Name))}.");
    }

    private static bool IsNone(string text) => text.Trim().Equals("none", StringComparison.OrdinalIgnoreCase);

    private string Describe(MailRule rule, MailAccount account)
    {
        var folders = store.ListMailFolders(account.Id);
        var categories = store.GetSetting<List<MailCategory>>(MailCategories.SettingName) ?? [];
        return MailRules.Describe(rule,
            path => folders.FirstOrDefault(f => f.Path == path)?.Name ?? path,
            keyword => categories.FirstOrDefault(c => c.Keyword.Equals(keyword, StringComparison.OrdinalIgnoreCase))?.Name ?? keyword);
    }
}
