using Webignite.Core.Assistants;
using Webignite.Core.Calendar;

namespace Webignite.Desktop;

/// <summary>
/// What Claude and ChatGPT prepared (<see cref="AssistantProposal"/>, setting <c>assistant-proposals</c>), confirmed
/// or declined by the person on Overview. Confirm adds the task (with Undo), moves the meeting (in Google too, with
/// Undo), or opens the mail in Mail to read and send. Decline lets it go. Nothing an assistant prepares goes further
/// than this without the person.
/// </summary>
public sealed class AssistantProposals(AppServices services)
{
    public IReadOnlyList<AssistantProposal> Waiting => services.Store.GetSetting<List<AssistantProposal>>("assistant-proposals") ?? [];

    private void Forget(string id) =>
        services.Store.SetSetting("assistant-proposals", Waiting.Where(p => p.Id != id).ToList());

    /// <summary>Lets it go, with Undo; <paramref name="undone"/> shows it again on the page it was declined from.</summary>
    public void Decline(AssistantProposal proposal, Action? undone = null)
    {
        Forget(proposal.Id);
        services.OfferUndo($"Declined: {proposal.Title}", () =>
        {
            services.Store.SetSetting("assistant-proposals", Proposals.With(Waiting, proposal));
            undone?.Invoke();
        });
    }

    /// <summary>Does what was proposed. Returns a problem to show, or null when it is done.</summary>
    public async Task<string?> ConfirmAsync(AssistantProposal proposal)
    {
        string? problem;
        switch (proposal.Kind)
        {
            case ProposalKind.Task:
                var (added, why) = TypedTasks.Add(services, proposal.TaskLine ?? "", null);
                problem = added ? null : why ?? "The task couldn't be added.";
                break;
            case ProposalKind.MoveMeeting:
                var today = DateOnly.FromDateTime(DateTime.Today);
                if (services.Store.ListEvents(today.AddDays(-1), today.AddDays(90)).FirstOrDefault(e => e.Id == proposal.EventId) is not { } meeting)
                    return "That meeting isn't in the diaries any more.";
                var moved = meeting with { Date = proposal.NewDate!.Value, Start = proposal.NewStart, End = proposal.NewEnd };
                problem = await services.GoogleDiaries.MakeAsync(new DiaryProposal(proposal.Id, DiaryFlagKind.Clash, proposal.Title, meeting, moved));
                break;
            default:
                problem = Open(proposal);
                break;
        }
        if (problem is null)
            Forget(proposal.Id);
        return problem;
    }

    // A mail opens in Mail for the person to read, change and send; the reply goes from the mailbox it came to.
    private string? Open(AssistantProposal proposal)
    {
        var accounts = services.Store.ListMailAccounts();
        var mailbox = accounts.FirstOrDefault(a => a.Id == proposal.ReplyToAccount) ?? services.Drafts.EverydayMailbox;
        if (mailbox is null)
            return MailDrafts.NoMailbox;
        var to = proposal.To is { } who && !who.Contains('@', StringComparison.Ordinal)
            ? services.Store.ListContacts().FirstOrDefault(c => c.Name.StartsWith(who, StringComparison.OrdinalIgnoreCase))?.Emails.FirstOrDefault()?.Value ?? who
            : proposal.To;
        var opened = services.Drafts.Open(new MailDraft(mailbox, to, proposal.Subject ?? "", proposal.Body ?? "")
        {
            Note = $"Prepared by {proposal.From}. Read it through and change anything before you send it.",
        });
        return opened ? null : MailDrafts.AnotherOpen;
    }
}
