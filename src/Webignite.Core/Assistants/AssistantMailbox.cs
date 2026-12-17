using Webignite.Core.Mail;

namespace Webignite.Core.Assistants;

/// <summary>A draft Claude or ChatGPT saved in a mailbox's Drafts folder, and which of them did.</summary>
public sealed record AssistantDraft(MailSummary Mail, string DraftedBy);

/// <summary>
/// One row of Mail's From Claude and ChatGPT: a mail an assistant prepared that waits to be confirmed (a reply, a
/// summary, a chase), or a draft one of them saved in Drafts.
/// </summary>
public sealed record AssistantMailEntry(string Key, string Title, string From, DateTimeOffset When, AssistantProposal? Proposal, AssistantDraft? Draft)
{
    public bool IsDraft => Draft is not null;

    /// <summary>What it is, for the row: "Reply, from Claude" or "Draft in accounts@..., from ChatGPT".</summary>
    public string What(string? mailbox = null) => Proposal?.Kind switch
    {
        ProposalKind.Reply => "Reply",
        ProposalKind.Summary => "Summary",
        ProposalKind.Chase => "Chase",
        _ => mailbox is { Length: > 0 } ? $"Draft in {mailbox}" : "Draft",
    } + $", from {From}";
}

/// <summary>
/// Mail's From Claude and ChatGPT: the mail proposals waiting on Overview (the same ones, so confirming or declining
/// in either place takes it off both) and the drafts the assistants saved, newest first. Tasks and meeting moves stay
/// on Overview only.
/// </summary>
public static class AssistantMailbox
{
    public const string Name = "From Claude and ChatGPT";

    public static bool IsMail(ProposalKind kind) => kind is ProposalKind.Reply or ProposalKind.Summary or ProposalKind.Chase;

    public static IReadOnlyList<AssistantMailEntry> Entries(IEnumerable<AssistantProposal> proposals, IEnumerable<AssistantDraft> drafts) =>
    [
        .. proposals.Where(p => IsMail(p.Kind))
            .Select(p => new AssistantMailEntry("p:" + p.Id, p.Title, p.From, p.Created, p, null))
            .Concat(drafts.Select(d => new AssistantMailEntry($"d:{d.Mail.AccountId}/{d.Mail.Folder}/{d.Mail.Uid}",
                string.IsNullOrWhiteSpace(d.Mail.Subject) ? "(no subject)" : d.Mail.Subject, d.DraftedBy, d.Mail.Date, null, d)))
            .OrderByDescending(e => e.When),
    ];

    /// <summary>The count beside the row; the row is there only when it is more than nought.</summary>
    public static int Count(IEnumerable<AssistantProposal> proposals, IEnumerable<AssistantDraft> drafts) =>
        proposals.Count(p => IsMail(p.Kind)) + drafts.Count();
}
