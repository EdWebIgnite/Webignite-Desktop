using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Mail;

namespace Webignite.Desktop.ViewModels;

// Inbox triage: Sort into groups puts each inbox mail not yet in a group into the one suggested (Quote requests,
// Support, Invoices and payments, Meetings and calls, Needs a decision, the person's own groups, FYI), as mail
// categories kept on the server. Moving a mail to another group
// teaches it for that sender (MailTriage.Learn). Nothing is sorted until the button is clicked.
public partial class MailViewModel
{
    [RelayCommand]
    private async Task SortIntoGroups()
    {
        // The groups are categories: add the ones missing, keeping any the person renamed.
        var withGroups = Triage.WithGroups(Triage.RenameOld(services.Settings.MailCategories), MailTriage.Groups(services));
        if (!withGroups.SequenceEqual(services.Settings.MailCategories))
        {
            services.Settings.MailCategories = withGroups;
            LoadCategories();
        }
        var toSort = InboxSorting.ToSort(services);
        if (toSort.Count == 0)
        {
            SetStatus("Everything in the inbox is in a group already.", false);
            return;
        }
        var sorted = new List<(string Keyword, IReadOnlyList<MailSummary> Mail)>();
        foreach (var group in toSort.GroupBy(s => s.Group))
        {
            var keyword = group.Key;
            if (await SetCategory(keyword, true, [.. group.Select(s => s.Mail)], learn: false) is { Count: > 0 } done)
                sorted.Add((keyword, done));
        }
        SetStatus($"Sorted {Count(toSort.Count)}: " + string.Join(", ", toSort.GroupBy(s => s.Group).OrderByDescending(g => g.Count())
            .Select(g => $"{g.Count()} {Triage.Name(g.Key, MailTriage.Groups(services))}")) + ". Move any that are wrong and it learns.", false);
        // Sorting by itself learns nothing, so Undo only has to take off the groups this run put on.
        if (sorted.Count > 0)
            services.OfferUndo($"Sorted {Count(sorted.Sum(s => s.Mail.Count))} into groups", () => Unsort(sorted).Forget("Taking mail out of the groups", tell: true));
    }

    // Undo for Sort into groups: each mail comes out of the group this run put it in, if it is still in it
    // (InboxSorting, shared with the morning sweep's Undo).
    private async Task Unsort(IReadOnlyList<(string Keyword, IReadOnlyList<MailSummary> Mail)> sorted)
    {
        var updated = await InboxSorting.UnsortAsync(services,
            [.. sorted.SelectMany(s => s.Mail.Select(m => new Webignite.Core.Alerts.SortedMail(m.AccountId, m.Folder, m.Uid, s.Keyword)))]);
        if (!letGo)
            Updated(updated);
    }

    // Putting mail in a group takes it out of the others, and teaches the group for its senders.
    private async Task Regroup(string group, IReadOnlyList<MailSummary> mail, bool learn)
    {
        foreach (var other in MailTriage.Groups(services).Where(g => g.Keyword != group))
        {
            var inOther = mail.Where(m => MailCategories.Has(m, other.Keyword)).ToList();
            if (inOther.Count > 0)
                await SetCategory(other.Keyword, false, inOther);
        }
        if (learn)
            MailTriage.Learn(services, mail, group);
    }
}
