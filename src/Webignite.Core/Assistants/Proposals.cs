namespace Webignite.Core.Assistants;

public enum ProposalKind { Task, MoveMeeting, Reply, Summary, Chase }

/// <summary>
/// Something Claude or ChatGPT prepared that waits in the app for the person to Confirm or Decline: a task to add,
/// a meeting to move, or a mail (a reply, a summary, a chase) to open in Mail. Nothing happens until Confirm, and
/// even then a mail only opens: sending it is the person's. Kept in setting <c>assistant-proposals</c>.
/// </summary>
public sealed record AssistantProposal
{
    public required string Id { get; init; }
    public required ProposalKind Kind { get; init; }

    /// <summary>"Claude" or "ChatGPT".</summary>
    public required string From { get; init; }

    /// <summary>One line on what it is, as the person sees it.</summary>
    public required string Title { get; init; }

    /// <summary>Why, or anything more, in the assistant's words.</summary>
    public string? Why { get; init; }
    public DateTimeOffset Created { get; init; }

    // A task: the add box's line (a day, a time, @who, #project, ! read from it).
    public string? TaskLine { get; init; }

    // A meeting to move: which, and to when.
    public string? EventId { get; init; }
    public DateOnly? NewDate { get; init; }
    public TimeOnly? NewStart { get; init; }
    public TimeOnly? NewEnd { get; init; }

    // A mail: who to, what about, the words; for a reply, the mail it answers.
    public string? To { get; init; }
    public string? Subject { get; init; }
    public string? Body { get; init; }
    public string? ReplyToAccount { get; init; }
    public string? ReplyToFolder { get; init; }
    public uint? ReplyToUid { get; init; }

    public static string NewId() => Guid.CreateVersion7().ToString("N");
}

/// <summary>The rules for proposals: what makes one complete, and how many may wait at once.</summary>
public static class Proposals
{
    /// <summary>The most that may wait; past it the oldest are let go, so a runaway assistant can't flood the page.</summary>
    public const int Most = 30;

    /// <summary>What is missing from a proposal, or null when it can wait for the person.</summary>
    public static string? Check(AssistantProposal p) => p.Kind switch
    {
        ProposalKind.Task when string.IsNullOrWhiteSpace(p.TaskLine) => "Say what the task is.",
        ProposalKind.MoveMeeting when p.EventId is null || p.NewDate is null || p.NewStart is null => "Say which meeting and the new day and start time.",
        ProposalKind.MoveMeeting when p.NewEnd is { } end && end <= p.NewStart => "The new end is before the new start.",
        ProposalKind.Reply or ProposalKind.Summary or ProposalKind.Chase when string.IsNullOrWhiteSpace(p.Body) => "Write the words of the mail.",
        ProposalKind.Reply when p.ReplyToUid is null => "Say which mail it answers.",
        _ when p.Title.Length > 200 => "Keep the title under 200 letters.",
        _ when (p.Body?.Length ?? 0) > 20_000 => "Keep the mail under 20,000 letters.",
        _ => null,
    };

    /// <summary>The proposals with one more, the oldest let go past <see cref="Most"/>.</summary>
    public static IReadOnlyList<AssistantProposal> With(IReadOnlyList<AssistantProposal> waiting, AssistantProposal added) =>
        [.. waiting.Append(added).OrderByDescending(p => p.Created).Take(Most).OrderBy(p => p.Created)];
}
