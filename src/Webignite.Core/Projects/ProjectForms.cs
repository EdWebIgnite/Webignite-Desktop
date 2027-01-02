using System.Globalization;

namespace Webignite.Core.Projects;

/// <summary>Where a form stands.</summary>
public enum FormStatus { Draft, Open, Closed }

/// <summary>
/// Forms and surveys run for a project in another tool (Google Forms, Microsoft Forms or any other); Ignis keeps track of
/// them and doesn't make them. Each is a task of the project marked <see cref="ProjectTask.IsForm"/>, opening on its start
/// date and closing on its due date, so the closing day is on the calendar and in the lists like any due date, and the
/// results file is one of its files. It is done when it is closed.
/// </summary>
public static class ProjectForms
{
    /// <summary>The heading they are kept under, made with the first one.</summary>
    public const string HeadingName = "Forms and surveys";

    public static bool Is(ProjectTask task) => task is { IsForm: true, Deleted: null };

    public static FormStatus Status(ProjectTask form) => form.Done ? FormStatus.Closed : form.FormOpen ? FormStatus.Open : FormStatus.Draft;

    public static ProjectTask With(ProjectTask form, FormStatus status) => form with
    {
        Done = status == FormStatus.Closed,
        FormOpen = status == FormStatus.Open || (status == FormStatus.Closed && form.FormOpen),
    };

    /// <summary>Its closing date has passed while it still stands open.</summary>
    public static bool IsPast(ProjectTask form, DateOnly today) => Is(form) && !form.Done && form.Due is { } closes && closes < today;

    /// <summary>The open ones first, by the day they close, then drafts, then the closed ones.</summary>
    public static IReadOnlyList<ProjectTask> Listed(IEnumerable<ProjectTask> tasks) =>
        [.. tasks.Where(Is).OrderBy(f => Status(f) switch { FormStatus.Open => 0, FormStatus.Draft => 1, _ => 2 })
            .ThenBy(f => f.Due ?? DateOnly.MaxValue).ThenBy(f => f.Order)];

    /// <summary>"2 open, 1 draft", "All closed" or "None yet".</summary>
    public static string Count(IEnumerable<ProjectTask> tasks)
    {
        var forms = tasks.Where(Is).ToList();
        var open = forms.Count(f => Status(f) == FormStatus.Open);
        var draft = forms.Count(f => Status(f) == FormStatus.Draft);
        string[] parts = [open > 0 ? $"{open} open" : "", draft > 0 ? Wording.Count(draft, "draft") : ""];
        return forms.Count == 0 ? "None yet" : open + draft == 0 ? "All closed" : string.Join(", ", parts.Where(p => p.Length > 0));
    }

    /// <summary>"For staff. Opens 12 Jan, closes 30 Jan. 14 responses."</summary>
    public static string Line(ProjectTask form, DateOnly today)
    {
        var status = Status(form);
        var opens = form.Start is { } start ? (start > today || status == FormStatus.Draft ? "opens " : "opened ") + Wording.DayPut(start, today) : "";
        var closes = form.Due is { } due ? (due < today ? "closed " : "closes ") + Wording.DayPut(due, today) : "";
        if (IsPast(form, today))
            closes = "was to close " + Wording.DayPut(form.Due!.Value, today);
        string[] parts =
        [
            form.FormFor.Trim() is { Length: > 0 } who ? $"For {who}" : "",
            Wording.Capital(string.Join(", ", new[] { opens, closes }.Where(p => p.Length > 0))),
            form.FormResponses > 0 ? Wording.Count(form.FormResponses, "response") : status == FormStatus.Draft ? "" : "No responses yet",
        ];
        return string.Join(". ", parts.Where(p => p.Length > 0));
    }

    /// <summary>The link as it is kept: with https:// when it was typed without. Null with the problem when it isn't a web address.</summary>
    public static (string? Link, string? Problem) TidyLink(string typed)
    {
        var link = typed.Trim();
        if (link.Length == 0)
            return ("", null);
        if (!link.Contains("://", StringComparison.Ordinal))
            link = "https://" + link;
        return Uri.TryCreate(link, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http" && uri.Host.Contains('.', StringComparison.Ordinal) && !link.Contains(' ', StringComparison.Ordinal)
            ? (link, null)
            : (null, "That link isn't a web address. Copy it from the form's Share or Send button.");
    }

    /// <summary>The closing line of the mail that asks people to fill it in: " by 30 January 2027", or empty. In English whatever the PC.</summary>
    public static string MailBy(ProjectTask form) => form.Due is { } due ? " by " + due.ToString("d MMMM yyyy", CultureInfo.InvariantCulture) : "";

    /// <summary>The results: the newest CSV or Excel file on it.</summary>
    public static TaskAttachment? Results(ProjectTask form) => form.Attachments.Where(a => FormResults.CanRead(a.FileName)).MaxBy(a => a.Added);
}
