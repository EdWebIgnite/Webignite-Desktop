using System.Globalization;
using Webignite.Core.Calendar;
using Webignite.Core.Documents;
using Webignite.Core.Mail;
using Webignite.Core.Overview;
using Webignite.Core.Projects;
using Webignite.Core.Tasks;

namespace Webignite.Core.Clients;

/// <summary>A line of the client at a glance, with what it opens: a quote or invoice, a mail, a to-do, a project's task or a diary entry.</summary>
public sealed record GlanceLine(string Text, bool Late = false, object? Opens = null);

/// <summary>A mail with the client, and whether it went out from one of your mailboxes.</summary>
public sealed record GlanceMail(MailSummary Mail, bool Outgoing);

/// <summary>What the glance is made from. All of it is this client's only.</summary>
public sealed record ClientGlanceInput
{
    public required Client Client { get; init; }
    public required DateOnly Today { get; init; }
    public IReadOnlyList<StoredDocument> Documents { get; init; } = [];
    public IReadOnlyList<TaskItem> Todos { get; init; } = [];
    public IReadOnlyList<(ProjectTask Task, string Project)> Tasks { get; init; } = [];
    public IReadOnlyList<CalendarEvent> Events { get; init; } = [];

    /// <summary>The latest mail with them, both ways.</summary>
    public IReadOnlyList<GlanceMail> Mail { get; init; } = [];

    /// <summary>Your mail to them that asked something and had no answer.</summary>
    public IReadOnlyList<UnansweredMail> Unanswered { get; init; } = [];

    /// <summary>People waved off as needing no reply, up to a date.</summary>
    public IReadOnlyDictionary<string, DateTimeOffset> NoReplyNeeded { get; init; } = new Dictionary<string, DateTimeOffset>();
}

/// <summary>
/// A client at a glance, for the top of their page: what they owe, when you were last in touch, the next meeting, and
/// what is waiting on them and on you.
/// </summary>
public sealed record ClientGlance(GlanceLine Owed, GlanceLine LastContact, GlanceLine NextMeeting, IReadOnlyList<GlanceLine> OnThem, IReadOnlyList<GlanceLine> OnYou)
{
    /// <summary>"R 3 500.00 owed, 2 waiting on you": the row's line while it is folded.</summary>
    public string Summary
    {
        get
        {
            var parts = new List<string> { Owed.Text };
            if (OnYou.Count > 0)
                parts.Add($"{OnYou.Count} waiting on you");
            if (OnThem.Count > 0)
                parts.Add($"{OnThem.Count} on them");
            return string.Join(", ", parts);
        }
    }

    public static ClientGlance Of(ClientGlanceInput input)
    {
        var today = input.Today;
        var documents = BusinessCards.ForClient(input.Documents, input.Client, today);
        return new ClientGlance(OwedLine(input.Documents, today), Contact(input), Meeting(input.Events, today), Theirs(input, documents), Yours(input, documents));
    }

    private static GlanceLine OwedLine(IReadOnlyList<StoredDocument> documents, DateOnly today)
    {
        var owing = documents.Where(d => Receivables.Outstanding(d) > 0).ToList();
        if (owing.Count == 0)
            return new("Nothing owed");
        var owed = Money.ShowSum(owing, Receivables.Outstanding);
        var late = owing.Where(d => Receivables.IsOverdue(d, today)).ToList();
        return late.Count == 0 ? new($"{owed} owed, none of it late")
            : late.Count == owing.Count ? new($"{owed} owed, all of it late", Late: true)
            : new($"{owed} owed, {Money.ShowSum(late, Receivables.Outstanding)} of it late", Late: true);
    }

    private static GlanceLine Contact(ClientGlanceInput input)
    {
        var mail = input.Mail.Where(m => Day(m.Mail) <= input.Today).MaxBy(m => m.Mail.Date);
        var note = input.Client.Log.Where(n => n.Date <= input.Today).MaxBy(n => n.Date);
        // On the same day the mail is the one with a time to it, and something to open.
        if (mail is not null && (note is null || Day(mail.Mail) >= note.Date))
            return new($"{When(Day(mail.Mail), input.Today)}: {(mail.Outgoing ? "you mailed them" : "they mailed you")} about {Subject(mail.Mail)}", Opens: mail.Mail);
        return note is null ? new("No mail or notes with them yet") : new($"{When(note.Date, input.Today)}: {Short(note.Text)}");
    }

    private static GlanceLine Meeting(IReadOnlyList<CalendarEvent> events, DateOnly today) =>
        events.Where(e => e.Date >= today).OrderBy(e => e.Date).ThenBy(e => e.Start ?? TimeOnly.MinValue).FirstOrDefault() is not { } next ? new("Nothing in the calendar")
        : new($"{Wording.Capital(Wording.Day(next.Date, today))}{(next.Start is { } at ? " at " + at.ToString("HH:mm", CultureInfo.InvariantCulture) : "")}: {next.Title}", Opens: next);

    private static List<GlanceLine> Theirs(ClientGlanceInput input, IReadOnlyList<(StoredDocument Stored, ClientDocumentState State)> documents)
    {
        var lines = new List<GlanceLine>();
        foreach (var (stored, state) in documents)
            if (state == ClientDocumentState.Late)
                lines.Add(new($"Pay {Named(stored)}: {BusinessCards.InvoiceLine(stored, input.Today)}", Late: true, Opens: stored));
            else if (state == ClientDocumentState.QuoteWaiting)
                lines.Add(new($"Answer {Named(stored)}: {BusinessCards.QuoteLine(stored, input.Today)}", Opens: stored));
        lines.AddRange(input.Unanswered.Select(u => new GlanceLine($"Answer your mail, {Subject(u.Mail)}: {Wording.Ago(u.Days)}", Opens: u.Mail)));
        lines.AddRange(input.Tasks.Where(t => Waiting.IsWaiting(t.Task)).Select(t => new GlanceLine($"{t.Task.Title}: {LowerFirst(Waiting.Line(t.Task, input.Today))}", Opens: t.Task)));
        return lines;
    }

    private static List<GlanceLine> Yours(ClientGlanceInput input, IReadOnlyList<(StoredDocument Stored, ClientDocumentState State)> documents)
    {
        var today = input.Today;
        var lines = new List<GlanceLine>();
        // The newest mail of each conversation, when it is theirs, unanswered and not waved off.
        foreach (var conversation in input.Mail.GroupBy(m => MailThreads.Topic(m.Mail.Subject)))
        {
            var newest = conversation.MaxBy(m => m.Mail.Date)!;
            var mail = newest.Mail;
            if (!newest.Outgoing && !mail.Answered && Day(mail) >= today.AddDays(-MorningSummary.ReplyDays)
                && !Webignite.Core.Mail.Unanswered.IsMailing(mail, mail.Preview) && !MorningSummary.NeedsNoReply(input.NoReplyNeeded, mail))
                lines.Add(new($"Reply to {mail.From?.Display ?? input.Client.Called}, {Subject(mail)}: {Wording.Ago(today.DayNumber - Day(mail).DayNumber)}", Opens: mail));
        }
        var work = input.Todos.Select(t => (t.Title, t.Due, Opens: (object)t))
            .Concat(input.Tasks.Where(t => !Waiting.IsWaiting(t.Task)).Select(t => (t.Task.Title, t.Task.Due, Opens: (object)t.Task)));
        // Only what is late or due this week: the whole list is in Tasks and coming up.
        lines.AddRange(work.Where(t => t.Due is { } due && due < today.AddDays(7)).OrderBy(t => t.Due)
            .Select(t => new GlanceLine(t.Due < today ? $"{t.Title}: due {Wording.DayPut(t.Due!.Value, today)}, late" : $"{t.Title}: due {Wording.Day(t.Due!.Value, today)}",
                Late: t.Due < today, Opens: t.Opens)));
        lines.AddRange(documents.Where(d => d.State == ClientDocumentState.Draft)
            .Select(d => new GlanceLine($"Send {Named(d.Stored)}: {Money.Show(d.Stored, d.Stored.Document.Total ?? 0)}", Opens: d.Stored)));
        return lines;
    }

    private static string Named(StoredDocument d) =>
        (d.Document.Kind == DocumentKind.Quote ? "quote" : "invoice") + (OwnInvoicing.NumberOf(d) is { Length: > 0 } number ? " " + number : "");

    private static DateOnly Day(MailSummary mail) => DateOnly.FromDateTime(mail.Date.LocalDateTime);

    private static string When(DateOnly day, DateOnly today) => Wording.Capital(Wording.Day(day, today));

    private static string Subject(MailSummary mail) => string.IsNullOrWhiteSpace(mail.Subject) ? "(no subject)" : mail.Subject.Trim();

    private static string Short(string text)
    {
        var line = text.Trim().Split('\n')[0].Trim();
        return line.Length <= 90 ? line : line[..89].TrimEnd() + "…";
    }

    private static string LowerFirst(string text) => text.Length == 0 ? text : char.ToLowerInvariant(text[0]) + text[1..];
}
