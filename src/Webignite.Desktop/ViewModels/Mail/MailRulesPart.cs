using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Mail;
using Webignite.Mail;

namespace Webignite.Desktop.ViewModels;

/// <summary>Mail rules: run on new inbox mail after each check, or once on the open folder.</summary>
public sealed partial class MailRulesPart(AppServices services, MailViewModel page) : ViewModelBase
{
    private MailRulesViewModel? rulesPage;

    /// <summary>The page for adding and changing rules, made when first opened.</summary>
    public MailRulesViewModel RulesPage => rulesPage ??= new MailRulesViewModel(page);

    [ObservableProperty]
    public partial bool ShowRules { get; set; }

    // Rules take the place of the mail itself on the page, so the page says when that changes.
    partial void OnShowRulesChanged(bool value) => page.RulesShownChanged();

    [RelayCommand]
    private void ManageRules()
    {
        RulesPage.Load();
        ShowRules = true;
    }

    internal void CloseRules() => ShowRules = false;

    /// <summary>What "Run the rules now" works on: the open folder, or every inbox from All inboxes. Null for other lists.</summary>
    internal string? RulesTarget => page.CurrentCategory is not null || page.Search.Trim().Length > 0 ? null : page.CurrentFolder switch
    {
        { Kind: FolderKind.Folder } f => f.Name,
        { Kind: FolderKind.AllInboxes } => "all inboxes",
        _ => null,
    };

    /// <summary>What every rule would do to the mail in the open folder, or in every inbox, before anything is done.</summary>
    internal IReadOnlyList<RuleOutcome> PlanRules()
    {
        IEnumerable<MailSummary> mail = page.CurrentFolder switch
        {
            { Kind: FolderKind.Folder } f => services.Store.ListMailSummaries(f.Mailbox.Id, f.Path, 5000),
            { Kind: FolderKind.AllInboxes } => page.Accounts.SelectMany(a => services.Store.ListMailFolders(a.Id).Where(f => f.Role == FolderRole.Inbox)
                .SelectMany(f => services.Store.ListMailSummaries(a.Id, f.Path, 5000))),
            _ => [],
        };
        return services.MailCheck.Possible(MailRules.Apply(services.Settings.MailRules.Rules, mail), e => page.SetStatus(e, true));
    }

    /// <summary>The names shown for a folder and a category, for the line that says what would change.</summary>
    internal string Preview(IReadOnlyList<RuleOutcome> outcomes) => MailRules.Preview(outcomes,
        (account, path) => services.Store.ListMailFolders(account).FirstOrDefault(f => f.Path == path)?.Name ?? path,
        keyword => page.CategoryList.FirstOrDefault(c => c.Keyword.Equals(keyword, StringComparison.OrdinalIgnoreCase))?.Name ?? keyword);

    /// <summary>Does what was planned, with Undo. Returns how many mails changed, and what went wrong if not all could be.</summary>
    internal async Task<(int Changed, string? Problem)> RunRulesNow(IReadOnlyList<RuleOutcome> outcomes)
    {
        var problems = new List<string>();
        var done = await services.MailCheck.CarryAsync(outcomes, problems.Add);
        if (problems.Count > 0)
            page.SetStatus("A mail rule couldn't finish: " + string.Join(" ", problems), true);
        if (done.Count > 0)
            services.OfferUndo($"The mail rules changed {MailViewModel.Count(done.Count)}", () => UndoRules(done).Forget("Undoing the mail rules", tell: true));
        return (done.Count, problems.Count == 0 ? null : string.Join(" ", problems));
    }

    private async Task UndoRules(IReadOnlyList<RuleDone> done)
    {
        await services.MailCheck.PutBackAsync(done, e => page.SetStatus("Not all of it could be put back: " + e, true));
        page.Reload();
    }
}
