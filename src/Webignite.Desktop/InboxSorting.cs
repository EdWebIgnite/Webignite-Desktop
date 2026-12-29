using Webignite.Core.Alerts;
using Webignite.Core.Mail;

namespace Webignite.Desktop;

/// <summary>
/// Sort into groups without a page: what the Mail page's button does (<see cref="Triage.ToSort"/> over every
/// mailbox's inbox, with what was learned and the family's addresses, learning nothing from the sort itself), and
/// its Undo, which takes off only the groups a run put on. Used by the morning sweep and by the Mail page's Undo.
/// In the demo nothing is on a server, so the groups change on this PC only.
/// </summary>
public static class InboxSorting
{
    /// <summary>The inbox mail not yet in a group, each with the group it would go in. Adds the groups to the categories first if missing.</summary>
    public static IReadOnlyList<(MailSummary Mail, string Group)> ToSort(AppServices services)
    {
        var groups = MailTriage.Groups(services);
        var withGroups = Triage.WithGroups(Triage.RenameOld(services.Settings.MailCategories), groups);
        if (!withGroups.SequenceEqual(services.Settings.MailCategories))
            services.Settings.MailCategories = withGroups;
        return Triage.ToSort(Summaries.Inbox(services, 300), services.Settings.TriageLearned, MailTriage.FamilyAddresses(services), groups);
    }

    /// <summary>Puts each mail in its group. Returns what was put where, and the problems from mailboxes that couldn't be reached.</summary>
    public static async Task<(IReadOnlyList<SortedMail> Sorted, IReadOnlyList<string> Problems)> SortAsync(AppServices services,
        IReadOnlyList<(MailSummary Mail, string Group)> toSort)
    {
        var sorted = new List<SortedMail>();
        var problems = new List<string>();
        var mailboxes = services.Store.ListMailAccounts();
        foreach (var group in toSort.GroupBy(s => (s.Mail.AccountId, Keyword: s.Group)))
        {
            if (mailboxes.FirstOrDefault(a => a.Id == group.Key.AccountId) is not { } account)
                continue;
            var mail = group.Select(s => s.Mail).ToList();
            if (await SetAsync(services, account, mail, group.Key.Keyword, true) is { } problem)
            {
                problems.Add(problem);
                continue;
            }
            sorted.AddRange(mail.Select(m => new SortedMail(m.AccountId, m.Folder, m.Uid, group.Key.Keyword)));
        }
        return (sorted, problems.Distinct().ToList());
    }

    /// <summary>Undo for a sort: each mail comes out of the group the run put it in, if it is still in it. Returns the mail as it is now, and the problems from mailboxes that couldn't be reached.</summary>
    public static async Task<(IReadOnlyList<MailSummary> Updated, IReadOnlyList<string> Problems)> UnsortAsync(AppServices services, IEnumerable<SortedMail> sorted)
    {
        var mailboxes = services.Store.ListMailAccounts();
        var updated = new List<MailSummary>();
        var problems = new List<string>();
        foreach (var group in sorted.GroupBy(s => (s.AccountId, s.Folder, s.Keyword)))
        {
            if (mailboxes.FirstOrDefault(a => a.Id == group.Key.AccountId) is not { } account)
                continue;
            // The mail as it is now: moved or changed since, it is left as it is.
            var uids = group.Select(m => m.Uid).ToHashSet();
            var now = services.Store.ListMailSummaries(account.Id, group.Key.Folder)
                .Where(m => uids.Contains(m.Uid) && MailCategories.Has(m, group.Key.Keyword)).ToList();
            if (now.Count == 0)
                continue;
            if (await SetAsync(services, account, now, group.Key.Keyword, false) is { } problem)
                problems.Add(problem);
            else
                updated.AddRange(now.Select(m => MailCategories.With(m, group.Key.Keyword, false)));
        }
        return (updated, problems.Distinct().ToList());
    }

    /// <summary>
    /// Takes one mail out of a group and, when <paramref name="to"/> is given, into another (learned for its sender, as
    /// moving it in Mail is), from outside the Mail page. Returns the problem when its mailbox couldn't be reached.
    /// </summary>
    public static async Task<string?> RegroupAsync(AppServices services, MailSummary mail, string from, string? to)
    {
        if (services.Store.ListMailAccounts().FirstOrDefault(a => a.Id == mail.AccountId) is not { } account)
            return "Its mailbox isn't set up here any more.";
        if (await SetAsync(services, account, [mail], from, false) is { } problem)
            return problem;
        if (!services.IsDemo)
            services.Store.SaveMailSummaries([MailCategories.With(mail, from, false)]);
        if (to is null)
            return null;
        var moved = MailCategories.With(mail, from, false);
        if (await SetAsync(services, account, [moved], to, true) is { } second)
            return second;
        if (!services.IsDemo)
            services.Store.SaveMailSummaries([MailCategories.With(moved, to, true)]);
        MailTriage.Learn(services, [mail], to);
        return null;
    }

    /// <summary>Puts a mail back in a group it was taken out of (Undo). Returns a problem, or null.</summary>
    public static async Task<string?> PutBackAsync(AppServices services, MailSummary mail, string keyword)
    {
        if (services.Store.ListMailAccounts().FirstOrDefault(a => a.Id == mail.AccountId) is not { } account)
            return "Its mailbox isn't set up here any more.";
        var without = MailCategories.With(mail, keyword, false);
        if (await SetAsync(services, account, [without], keyword, true) is { } problem)
            return problem;
        if (!services.IsDemo)
            services.Store.SaveMailSummaries([MailCategories.With(without, keyword, true)]);
        return null;
    }

    private static async Task<string?> SetAsync(AppServices services, MailAccount account, IReadOnlyList<MailSummary> mail, string keyword, bool on)
    {
        if (services.IsDemo)
        {
            services.Store.SaveMailSummaries(mail.Select(m => MailCategories.With(m, keyword, on)));
            return null;
        }
        try
        {
            await services.Mail.SetCategoryAsync(account, mail, keyword, on);
            return null;
        }
        catch (Webignite.Mail.MailException e)
        {
            Webignite.Data.AppLog.Write("Sorting mail into groups", e);
            return $"{account.Address} couldn't be reached, so its inbox wasn't sorted.";
        }
    }

    /// <summary>The mail a sort changed, back as summaries the Mail page can show, from the store.</summary>
    public static IReadOnlyList<MailSummary> AsTheyAre(AppServices services, IEnumerable<SortedMail> sorted) =>
        [.. sorted.GroupBy(s => (s.AccountId, s.Folder)).SelectMany(g =>
            services.Store.GetMailSummaries(g.Key.AccountId, g.Key.Folder, g.Select(s => s.Uid).ToHashSet()).Values)];
}
