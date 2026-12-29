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

    /// <summary>
    /// Something was confirmed, declined, put back with Undo, or prepared by Claude or ChatGPT: Overview and Mail's
    /// From Claude and ChatGPT, which show the same ones, read them again.
    /// </summary>
    public event Action? Changed;

    internal void ChangedElsewhere() => Changed?.Invoke();

    private void Forget(string id)
    {
        services.Store.ChangeSetting<List<AssistantProposal>>("assistant-proposals", now => [.. (now ?? []).Where(p => p.Id != id)]);
        Changed?.Invoke();
    }

    /// <summary>Lets it go, with Undo; <paramref name="undone"/> shows it again on the page it was declined from.</summary>
    public void Decline(AssistantProposal proposal, Action? undone = null)
    {
        Forget(proposal.Id);
        services.OfferUndo($"Declined: {proposal.Title}", () =>
        {
            services.Store.ChangeSetting<List<AssistantProposal>>("assistant-proposals", now => [.. Proposals.With(now ?? [], proposal)]);
            Changed?.Invoke();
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
                problem = await OpenAsync(proposal);
                break;
        }
        if (problem is null)
            Forget(proposal.Id);
        return problem;
    }

    // A mail opens in Mail for the person to read, change and send. A reply goes from the mailbox the mail came to,
    // answers it as Reply does (addressed, threaded and quoting it), and says who drafted it.
    private async Task<string?> OpenAsync(AssistantProposal proposal)
    {
        var accounts = services.Store.ListMailAccounts();
        var mailbox = accounts.FirstOrDefault(a => a.Id == proposal.ReplyToAccount) ?? services.Drafts.EverydayMailbox;
        if (mailbox is null)
            return MailDrafts.NoMailbox;
        if (proposal.Kind == ProposalKind.Reply && proposal.ReplyToUid is { } uid && proposal.ReplyToFolder is { } folder
            && mailbox.Id == proposal.ReplyToAccount)
        {
            byte[] original;
            try
            {
                original = await services.Mail.GetMessageAsync(mailbox, folder, uid);
            }
            catch (Webignite.Mail.MailException e)
            {
                return "The mail it answers couldn't be opened: " + e.Message;
            }
            var reply = Webignite.Mail.MailComposer.Reply(original, mailbox, accounts.Select(a => a.Address).ToList(), all: false) with
            {
                Body = proposal.Body ?? "",
                DraftedBy = proposal.From,
            };
            return services.Go.ComposeMail(reply, null, null, null) ? null : MailDrafts.AnotherOpen;
        }
        var to = proposal.To is { } who && !who.Contains('@', StringComparison.Ordinal)
            ? Webignite.Core.Clients.ContactRules.Called(services.Store.ListContacts(), who)?.Emails.FirstOrDefault()?.Value ?? who
            : proposal.To;
        var opened = services.Drafts.Open(new MailDraft(mailbox, to, proposal.Subject ?? "", proposal.Body ?? "") { DraftedBy = proposal.From });
        return opened ? null : MailDrafts.AnotherOpen;
    }
}
