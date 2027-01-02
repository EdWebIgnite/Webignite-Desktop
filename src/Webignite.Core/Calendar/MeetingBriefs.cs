using System.Globalization;
using System.Text;
using Webignite.Core.Clients;
using Webignite.Core.Documents;
using Webignite.Core.Mail;
using Webignite.Core.Projects;
using Webignite.Core.Tasks;

namespace Webignite.Core.Calendar;

/// <summary>A file in the client's folder and when it last changed.</summary>
public sealed record BriefFile(string Path, DateTimeOffset Changed)
{
    public string Name => System.IO.Path.GetFileName(Path);
}

/// <summary>What a meeting brief is gathered from: the meeting, and what the app knows about the people in it.</summary>
public sealed record MeetingPackFacts
{
    public required CalendarEvent Meeting { get; init; }
    public required DateOnly Today { get; init; }
    public IReadOnlyList<Person> Contacts { get; init; } = [];
    public IReadOnlyList<Client> Clients { get; init; } = [];

    /// <summary>Mail in and out (inboxes and Sent), newest or not; the brief picks the last few with the people coming.</summary>
    public IReadOnlyList<MailSummary> Mail { get; init; } = [];
    public IReadOnlyList<ProjectTask> Tasks { get; init; } = [];
    public IReadOnlyList<Project> Projects { get; init; } = [];
    public IReadOnlyList<TaskItem> Todos { get; init; } = [];
    public IReadOnlyList<StoredDocument> Documents { get; init; } = [];

    /// <summary>The files in the client's folder (the page reads them once the client is known).</summary>
    public IReadOnlyList<BriefFile> Files { get; init; } = [];

    /// <summary>The people worked for, by name, so they aren't taken for the client.</summary>
    public IReadOnlyList<string> PeopleWorkedFor { get; init; } = [];

    /// <summary>Whether a meeting linked to a project brings what the project's earlier meetings left open (the Meetings on projects feature).</summary>
    public bool WithProject { get; init; }
}

/// <summary>Someone coming to a meeting, as Contacts knows them (or just the name on the invitation).</summary>
public sealed record PackPerson(string Name, string? Email, string? Company, string? Role, string? Notes, string? ContactId)
{
    public string Line => Name + (Role is { Length: > 0 } || Company is { Length: > 0 }
        ? ", " + string.Join(", ", new[] { Role, Company }.Where(s => !string.IsNullOrWhiteSpace(s)))
        : "");
}

/// <summary>A meeting's brief: who, their client, the last mails, what is open for them, files lately changed, the agenda.</summary>
public sealed record MeetingPack(CalendarEvent Meeting, IReadOnlyList<PackPerson> People, Client? Client, IReadOnlyList<MailSummary> LastMails,
    IReadOnlyList<string> OpenTasks, IReadOnlyList<string> Money, IReadOnlyList<BriefFile> Files)
{
    public string? Agenda => Meeting.Notes is { Length: > 0 } notes ? notes.Trim() : null;
    public string? JoinLink => Meeting.JoinLink;

    /// <summary>For a meeting of a project: its last meeting and what is still open from it and from the client (<see cref="ProjectSessions.ForBrief"/>).</summary>
    public IReadOnlyList<(string Heading, IReadOnlyList<string> Lines)> Project { get; init; } = [];
}

/// <summary>
/// Meeting prep packs: for a meeting, who is coming (matched to Contacts by address, else by whole name), the client
/// they are with (the meeting's own, else a person's, else one whose address it is), the last three mails with them,
/// open tasks and to-dos for that client, its unpaid invoices and open quotes, files in its folder changed in the last
/// two weeks, the agenda and the link to join. Read only: gathering a brief changes nothing.
/// </summary>
public static class MeetingBriefs
{
    public const int Mails = 3, FilesShown = 5, FileDays = 14;

    /// <summary>The next working day after today: tomorrow, or Monday after a Friday or a weekend.</summary>
    public static DateOnly NextWorkingDay(DateOnly today)
    {
        var day = today.AddDays(1);
        while (day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
            day = day.AddDays(1);
        return day;
    }

    /// <summary>The meetings on a day worth a brief: timed, not in the family's diary, not a task block, with someone invited or a client.</summary>
    public static IReadOnlyList<CalendarEvent> Worth(IEnumerable<CalendarEvent> events, DiarySettings diaries, DateOnly day) =>
        [.. events.Where(e => e.Date == day && e.Start is not null && !DayPlan.IsBlock(e)
                && diaries.Calendars.FirstOrDefault(c => c.Key == e.Calendar) is not { Family: true }
                && (e.Attendees.Count > 0 || e.Customer is { Length: > 0 }))
            .OrderBy(e => e.Start)];

    public static MeetingPack Gather(MeetingPackFacts facts)
    {
        var meeting = facts.Meeting;
        var people = meeting.Attendees.Where(a => !string.IsNullOrWhiteSpace(a)).Select(a => Person(facts.Contacts, a.Trim())).ToList();
        var client = ClientOf(facts, people);
        var addresses = people.Where(p => !facts.PeopleWorkedFor.Any(n => SameName(p.Name, n))).Select(p => p.Email).OfType<string>()
            .Select(a => a.ToLowerInvariant()).ToHashSet();
        if (client?.Email is { Length: > 0 } clientMail)
            foreach (var address in clientMail.Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                addresses.Add(address.ToLowerInvariant());
        bool With(MailSummary m) => (m.From?.Address is { } from && addresses.Contains(from.ToLowerInvariant()))
            || m.To.Concat(m.Cc).Any(p => addresses.Contains(p.Address.ToLowerInvariant()));
        var mails = facts.Mail.Where(With).OrderByDescending(m => m.Date).DistinctBy(m => m.MessageId ?? $"{m.AccountId}/{m.Folder}/{m.Uid}").Take(Mails).ToList();
        return new MeetingPack(meeting, people, client, mails, client is null ? [] : OpenTasks(facts, client), client is null ? [] : Money(facts, client),
            Recent(facts.Files, facts.Today))
        {
            Project = facts.WithProject ? ProjectSessions.ForBrief(meeting, facts.Projects, facts.Tasks, facts.Today) : [],
        };
    }

    private static bool SameName(string name, string worksFor) =>
        name.Equals(worksFor, StringComparison.OrdinalIgnoreCase) || name.StartsWith(worksFor + " ", StringComparison.OrdinalIgnoreCase);

    private static PackPerson Person(IReadOnlyList<Person> contacts, string attendee)
    {
        var known = ContactRules.Named(contacts, attendee);
        if (known is null)
            return attendee.Contains('@', StringComparison.Ordinal)
                ? new PackPerson(attendee, attendee, null, null, null, null)
                : new PackPerson(attendee, null, null, null, null, null);
        return new PackPerson(known.Name, known.Email, known.Company, known.Role, PeopleNotes.ForBrief(known), known.Id);
    }

    private static Client? ClientOf(MeetingPackFacts facts, IReadOnlyList<PackPerson> people)
    {
        if (ClientDirectory.Find(facts.Clients, facts.Meeting.Customer) is { } named)
            return named;
        if (facts.WithProject && ProjectSessions.ProjectOf(facts.Projects, facts.Meeting.Id)?.ClientId is { } projects && facts.Clients.FirstOrDefault(c => c.Id == projects) is { } its)
            return its;
        foreach (var person in people)
        {
            if (person.ContactId is { } id && facts.Contacts.FirstOrDefault(c => c.Id == id)?.ClientId is { } clientId
                && facts.Clients.FirstOrDefault(c => c.Id == clientId) is { } theirs)
                return theirs;
            if (ClientMail.For(facts.Clients, person.Email) is { } byMail)
                return byMail;
            if (person.Company is { Length: > 0 } company && facts.Clients.FirstOrDefault(c => ClientDirectory.Key(c.Called) == ClientDirectory.Key(company) || ClientDirectory.Matches(c, company)) is { } byCompany)
                return byCompany;
        }
        return null;
    }

    private static List<string> OpenTasks(MeetingPackFacts facts, Client client)
    {
        var projects = facts.Projects.Where(p => p.ClientId == client.Id).Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
        var names = ClientNames.Keys(facts.Clients, client);
        string Due(DateOnly? due) => due is { } d ? $" (due {Wording.Day(d, facts.Today)})" : "";
        return
        [
            .. facts.Tasks.Where(t => !t.Done && t.Deleted is null && (t.ClientId == client.Id || projects.Contains(t.ProjectId)))
                .OrderBy(t => t.Due ?? DateOnly.MaxValue).Select(t => t.Title + Due(t.Due)),
            .. facts.Todos.Where(t => !t.Done && names.Contains(ClientDirectory.Key(t.Customer))).OrderBy(t => t.Due ?? DateOnly.MaxValue).Select(t => t.Title + Due(t.Due)),
        ];
    }

    private static List<string> Money(MeetingPackFacts facts, Client client)
    {
        var names = ClientNames.Keys(facts.Clients, client);
        bool Theirs(StoredDocument d) => names.Contains(ClientDirectory.Key(d.Document.Customer.Name)) || ClientDirectory.Key(client.Called) == ClientDirectory.Key(d.Document.Customer.Name);
        var lines = new List<string>();
        foreach (var d in facts.Documents.Where(Theirs).OrderBy(d => d.Document.DueOrExpiryDate ?? DateOnly.MaxValue))
        {
            var number = OwnInvoicing.NumberOf(d) ?? d.Document.Number ?? (d.Document.Kind == DocumentKind.Quote ? "Quote" : "Invoice");
            if (Receivables.IsOpenInvoice(d))
                lines.Add($"{number}: {Documents.Money.Show(Receivables.Outstanding(d), d.Document.Currency)} unpaid"
                    + (d.Document.DueOrExpiryDate is { } due ? (due < facts.Today ? $", overdue since {Wording.Day(due, facts.Today)}" : $", due {Wording.Day(due, facts.Today)}") : ""));
            else if (Receivables.IsOpenQuote(d, facts.Today))
                lines.Add($"{number}: quote for {Documents.Money.Show(d.Document.Total ?? 0, d.Document.Currency)} waiting on them");
        }
        return lines;
    }

    /// <summary>Files changed in the last two weeks, newest first, the first five.</summary>
    public static IReadOnlyList<BriefFile> Recent(IEnumerable<BriefFile> files, DateOnly today) =>
        [.. files.Where(f => DateOnly.FromDateTime(f.Changed.LocalDateTime) >= today.AddDays(-FileDays)).OrderByDescending(f => f.Changed).Take(FilesShown)];

    private static string Day(DateOnly day) => day.ToString("dddd d MMMM", CultureInfo.InvariantCulture);
    private static string T(TimeOnly? time) => time?.ToString("HH:mm", CultureInfo.InvariantCulture) ?? "All day";

    /// <summary>"Call with Ashby and Cole, Tuesday 1 December, 09:30 to 10:30".</summary>
    public static string When(CalendarEvent meeting) =>
        $"{Day(meeting.Date)}, {T(meeting.Start)}" + (meeting.End is { } end ? " to " + T(end) : "") + (meeting.Location is { Length: > 0 } where ? ", " + where : "");

    /// <summary>The brief as headed sections, the same for the panel, the mail and the PDF.</summary>
    public static IReadOnlyList<(string Heading, IReadOnlyList<string> Lines)> Sections(MeetingPack pack, DateOnly today)
    {
        var sections = new List<(string, IReadOnlyList<string>)>
        {
            ("Who's coming", pack.People.Count == 0 ? ["Nobody is invited yet."] : [.. pack.People.Select(p => p.Line)]),
        };
        if (pack.Client is { } client)
            sections.Add(("Client", [client.Called + (client.ContactPerson is { Length: > 0 } who && !client.Called.Contains(who, StringComparison.OrdinalIgnoreCase) ? ", " + who : "")]));
        sections.Add(("Agenda", pack.Agenda is { } agenda ? [.. agenda.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)] : ["No agenda yet."]));
        if (pack.JoinLink is { Length: > 0 } link)
            sections.Add(("Join", [link]));
        sections.AddRange(pack.Project);
        sections.Add(("Last mails", pack.LastMails.Count == 0 ? ["No mail with them on this PC."]
            : [.. pack.LastMails.Select(m => $"{Wording.Capital(Wording.Day(DateOnly.FromDateTime(m.Date.LocalDateTime), today))}, {m.From?.Display ?? "?"}: {m.Subject}")]));
        if (pack.Client is not null)
        {
            sections.Add(("Open tasks", pack.OpenTasks.Count == 0 ? ["Nothing open for them."] : [.. pack.OpenTasks]));
            sections.Add(("Invoices and quotes", pack.Money.Count == 0 ? ["Nothing owed and no quotes waiting."] : [.. pack.Money]));
            if (pack.Files.Count > 0)
                sections.Add(("Files changed lately", [.. pack.Files.Select(f => $"{f.Name} ({Wording.Day(DateOnly.FromDateTime(f.Changed.LocalDateTime), today)})")]));
        }
        var notes = pack.People.Where(p => p.Notes is not null).Select(p => $"{p.Name}: {p.Notes}").ToList();
        if (notes.Count > 0)
            sections.Add(("Notes on the people", notes));
        return sections;
    }

    /// <summary>The brief as a mail to the person it is for, to read and send.</summary>
    public static (string Subject, string Body) Draft(MeetingPack pack, DateOnly today, string? toFirstName, string myName)
    {
        var text = new StringBuilder($"Hi {(toFirstName is { Length: > 0 } n ? n : "")},\n\n".Replace("Hi ,", "Hi,", StringComparison.Ordinal));
        text.Append(CultureInfo.InvariantCulture, $"Here's a short brief for {pack.Meeting.Title}: {When(pack.Meeting)}.\n\n");
        foreach (var (heading, lines) in Sections(pack, today))
        {
            text.Append(heading).Append('\n');
            foreach (var line in lines)
                text.Append("- ").Append(line).Append('\n');
            text.Append('\n');
        }
        text.Append("Kind regards,\n").Append(myName);
        return ($"Brief: {pack.Meeting.Title}, {pack.Meeting.Date.ToString("ddd d MMM", CultureInfo.InvariantCulture)} {T(pack.Meeting.Start)}", text.ToString());
    }
}
