using System.Globalization;
using Webignite.Core.Documents;

namespace Webignite.Core.Projects;

/// <summary>
/// What a project still needs from its client: documents, information, approvals. Each is a task of the project marked
/// <see cref="ProjectTask.ClientNeed"/>, so it has a note, files and comments like any other, waits on the person it was
/// asked of (<see cref="Waiting"/>, so it also shows on My day and can be chased there) and is due on the day it is
/// needed by. It is done when it comes in.
/// </summary>
public static class ClientNeeds
{
    /// <summary>The heading they are kept under, made with the first one, so they stay together on the list and the board.</summary>
    public const string HeadingName = "From the client";

    public static bool IsOutstanding(ProjectTask task) => task is { ClientNeed: true, Done: false, Deleted: null };

    public static bool IsLate(ProjectTask task, DateOnly today) => IsOutstanding(task) && task.Due is { } due && due < today;

    /// <summary>What hasn't come yet: the longest asked first, what hasn't been asked for yet last.</summary>
    public static IReadOnlyList<ProjectTask> Outstanding(IEnumerable<ProjectTask> tasks) =>
        [.. tasks.Where(IsOutstanding).OrderBy(t => t.WaitingSince ?? DateOnly.MaxValue).ThenBy(t => t.Due ?? DateOnly.MaxValue).ThenBy(t => t.Order)];

    /// <summary>What came in, the latest first.</summary>
    public static IReadOnlyList<ProjectTask> CameIn(IEnumerable<ProjectTask> tasks) =>
        [.. tasks.Where(t => t is { ClientNeed: true, Done: true, Deleted: null }).OrderByDescending(CameAt)];

    /// <summary>When it was ticked as in.</summary>
    public static DateTimeOffset CameAt(ProjectTask task) => task.Fields.TryGetValue("done", out var stamp) ? stamp.At : task.Changed.At;

    /// <summary>"Thandi Nkosi, asked 3 days ago", or "Not asked for yet".</summary>
    public static string AskedLine(ProjectTask task, DateOnly today)
    {
        var who = task.WaitingFor?.Trim() ?? "";
        var asked = task.WaitingSince is { } since ? $"asked {Wording.Ago(Math.Max(0, today.DayNumber - since.DayNumber))}" : "not asked for yet";
        return who.Length > 0 ? $"{who}, {asked}" : Wording.Capital(asked);
    }

    /// <summary>"3 outstanding, 1 late", or "Nothing outstanding".</summary>
    public static string Count(IEnumerable<ProjectTask> tasks, DateOnly today)
    {
        var open = tasks.Where(IsOutstanding).ToList();
        var late = open.Count(t => IsLate(t, today));
        return open.Count == 0 ? "Nothing outstanding" : $"{open.Count} outstanding" + (late > 0 ? $", {late} late" : "");
    }

    /// <summary>
    /// The list as it goes in the mail, a line each with the day it's needed by. The mail is in English whatever the PC.
    /// </summary>
    public static string MailLines(IEnumerable<ProjectTask> outstanding) =>
        string.Join("\n", outstanding.Select(t => "- " + t.Title.Trim()
            + (t.Due is { } due ? $" (by {due.ToString("d MMMM yyyy", CultureInfo.InvariantCulture)})" : "")));

    /// <summary>The list went out: what hadn't been asked for yet has been asked for now.</summary>
    public static ProjectTask Asked(ProjectTask task, DateOnly today, string? who) =>
        !IsOutstanding(task) || task.WaitingSince is not null ? task
            : task with { WaitingSince = today, WaitingFor = string.IsNullOrWhiteSpace(task.WaitingFor) ? who : task.WaitingFor };
}

/// <summary>
/// The wording of the mails a project sends its client, changed in Settings, Email wording and the same for the whole
/// workspace (setting <c>project-mails</c>). Each is only ever opened as a draft.
/// </summary>
public sealed record ProjectMails
{
    public const string SettingName = "project-mails";

    /// <summary>What the project still needs from the client.</summary>
    public EmailTemplate Needs { get; init; } = new(
        "What we still need for [Project]",
        """
        Hi [Contact First Name],

        To keep [Project] moving, we still need the following from you:

        [List]

        If anything isn't clear, just reply to this mail.

        Thank you,
        [Your Name]
        """);

    /// <summary>A form or survey to fill in (<see cref="ProjectForms"/>).</summary>
    public EmailTemplate Form { get; init; } = new(
        "[Form], for [Project]",
        """
        Hi [Contact First Name],

        Please fill in this form[By]. It helps us with [Project].

        [Form]
        [Link]

        Thank you,
        [Your Name]
        """);

    /// <summary>How a milestone or phase went for them (<see cref="ProjectFeedback"/>).</summary>
    public EmailTemplate Feedback { get; init; } = new(
        "How did it go? [Phase]",
        """
        Hi [Contact First Name],

        [Phase] is done, and I'd like to know how it went for you. Two short questions:

        1. How would you rate it, from 1 (poor) to 5 (excellent)?
        2. What could be better?

        Just reply to this mail. A line or two is enough.

        Thank you,
        [Your Name]
        """);

    /// <summary>The notes of a meeting, to the people who were there (<see cref="ProjectSessions"/>).</summary>
    public EmailTemplate Meeting { get; init; } = new(
        "Notes from [Meeting], [Date]",
        """
        Hi [Contact First Name],

        Thank you for your time. Here are the notes from [Meeting] on [Date].

        [Notes]

        What happens next:

        [Actions]

        If I missed anything, just reply to this mail.

        Kind regards,
        [Your Name]
        """);

    /// <summary>The placeholders filled in. One nobody gave a value for is left as it is and named, as in quote and invoice mail.</summary>
    public static FilledEmail Fill(EmailTemplate template, IReadOnlyDictionary<string, string> values)
    {
        var unfilled = new List<string>();
        string Put(string text) => System.Text.RegularExpressions.Regex.Replace(text, @"\[([A-Za-z ]{2,40})\]", match =>
        {
            if (values.FirstOrDefault(v => string.Equals(v.Key, match.Groups[1].Value.Trim(), StringComparison.OrdinalIgnoreCase)) is { Value: { } value })
                return value;
            unfilled.Add(match.Value);
            return match.Value;
        });
        var (subject, body) = (Put(template.Subject).Trim(), Put(template.Body.Replace("\r", "", StringComparison.Ordinal)).Trim());
        return new FilledEmail(subject, body, [.. unfilled.Distinct()]);
    }
}
