using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Webignite.Core.Calendar;
using Webignite.Core.Mail;
using Webignite.Core.Overview;
using Webignite.Core.Tasks;

namespace Webignite.Core.Projects;

/// <summary>The parts of one person's list, in the order the page and the update show them.</summary>
public enum PersonSection { NeedFromThem, InHand, Waiting, Done }

/// <summary>Where something they asked for came from.</summary>
public enum PersonSource { Task, Todo, Mail, DiaryAsk, Decision }

/// <summary>One thing on a person's list: what, where it stands, and what it is so a click can open it.</summary>
public sealed record PersonLine(PersonSection Section, PersonSource Source, string Title, string Standing)
{
    public string? TaskId { get; init; }
    public string? TodoId { get; init; }
    public MailSummary? Mail { get; init; }
    public string? EventId { get; init; }
    public DateOnly? Due { get; init; }

    /// <summary>Late, or a mail waiting more than three days: shown as a problem.</summary>
    public bool Late { get; init; }
}

/// <summary>What one person's list is built from.</summary>
public sealed record PersonListFacts
{
    public required DateOnly Today { get; init; }
    public required Principal Person { get; init; }

    /// <summary>Other names they go by, such as their full name in Contacts ("Sam Mercer").</summary>
    public IReadOnlyList<string> Names { get; init; } = [];

    /// <summary>Their mail addresses, from Contacts.</summary>
    public IReadOnlyList<string> Addresses { get; init; } = [];

    public IReadOnlyList<ProjectTask> Tasks { get; init; } = [];
    public IReadOnlyList<TaskItem> Todos { get; init; } = [];

    /// <summary>The inboxes, sorted into the triage groups.</summary>
    public IReadOnlyList<MailSummary> Inbox { get; init; } = [];

    /// <summary>The diaries around today, to see whether something asked for by mail is in one.</summary>
    public IReadOnlyList<CalendarEvent> Events { get; init; } = [];
}

public sealed record PersonList(Principal Person, IReadOnlyList<PersonLine> Lines)
{
    public IReadOnlyList<PersonLine> In(PersonSection section) => [.. Lines.Where(l => l.Section == section)];
    public int Count(PersonSection section) => Lines.Count(l => l.Section == section);
}

/// <summary>
/// Sam's list and Alex's list: everything one person the assistant works for asked for, and where each stands. Tasks
/// for them (open, waiting on someone else, done this week), their mail still to act on (by triage group, with the
/// task made from it), their diary asks (mail in Wants time: in the diary yet or not), and what is waiting on them
/// (tasks waiting for them, decisions others asked them for by name). The update and the agenda section are drafts.
/// </summary>
public static class PersonLists
{
    /// <summary>A mail from them still waiting after this many days is marked.</summary>
    public const int MailLateDays = 3;

    public static PersonList Build(PersonListFacts facts)
    {
        var today = facts.Today;
        var person = facts.Person;
        var names = facts.Names.Prepend(person.Name).Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var addresses = facts.Addresses.Select(a => a.Trim().ToLowerInvariant()).Where(a => a.Length > 0).ToHashSet();
        var lines = new List<PersonLine>();
        var weekStart = Dates.WeekStart(today);

        bool Names(string? text) => text is { Length: > 0 } && names.Any(n => text.Trim().Equals(n, StringComparison.OrdinalIgnoreCase)
            || Regex.IsMatch(text, $@"(^|\W){Regex.Escape(n)}(\W|$)", RegexOptions.IgnoreCase));
        string DueWords(DateOnly? due) => due is not { } d ? "In hand, no date"
            : d < today ? $"Late: was due {Wording.Day(d, today)}" : $"Due {Wording.Day(d, today)}";

        var tasks = facts.Tasks.Where(t => t.Deleted is null).ToList();
        foreach (var t in tasks.Where(t => t.For == person.Id))
        {
            if (t.Done)
            {
                if (Briefs.DoneOn(t, weekStart, today))
                    lines.Add(new PersonLine(PersonSection.Done, PersonSource.Task, t.Title, "Done") { TaskId = t.Id });
            }
            else if (Waiting.IsWaiting(t) && !Names(t.WaitingFor))
                lines.Add(new PersonLine(PersonSection.Waiting, PersonSource.Task, t.Title, Waiting.Line(t, today)) { TaskId = t.Id, Due = t.Due, Late = Waiting.DueANudge(t, today) });
            else if (!Waiting.IsWaiting(t))
                lines.Add(new PersonLine(PersonSection.InHand, PersonSource.Task, t.Title, DueWords(t.Due)) { TaskId = t.Id, Due = t.Due, Late = t.Due < today });
        }
        foreach (var t in tasks.Where(t => Waiting.IsWaiting(t) && Names(t.WaitingFor)))
            lines.Add(new PersonLine(PersonSection.NeedFromThem, PersonSource.Task, t.Title, $"Waiting on you for {Wording.Days(Waiting.DaysWaiting(t, today))}")
                { TaskId = t.Id, Due = t.Due, Late = Waiting.DueANudge(t, today) });
        foreach (var t in facts.Todos.Where(t => t.For == person.Id))
        {
            if (t.Done)
            {
                if (Briefs.DoneOn(t, weekStart, today))
                    lines.Add(new PersonLine(PersonSection.Done, PersonSource.Todo, t.Title, "Done") { TodoId = t.Id });
            }
            else
                lines.Add(new PersonLine(PersonSection.InHand, PersonSource.Todo, t.Title, DueWords(t.Due)) { TodoId = t.Id, Due = t.Due, Late = t.Due < today });
        }

        static string Key(MailSummary m) => m.MessageId is { Length: > 0 } id ? id : $"{m.AccountId}/{m.Folder}/{m.Uid}";
        foreach (var mail in facts.Inbox.Where(m => !m.Answered && m.From?.Address is { } a && addresses.Contains(a.Trim().ToLowerInvariant())).OrderBy(m => m.Date))
        {
            var group = Triage.Current(mail);
            if (group is TriageGroup.Fyi)
                continue;
            var days = Math.Max(0, today.DayNumber - DateOnly.FromDateTime(mail.Date.LocalDateTime).DayNumber);
            var task = tasks.FirstOrDefault(t => t.Mail is { } m && (m.MessageId is { Length: > 0 } id ? id == mail.MessageId : m.Uid == mail.Uid && m.Folder == mail.Folder && m.AccountId == mail.AccountId));
            var booked = facts.Events.FirstOrDefault(e => e.MailId == Key(mail));
            if (group == TriageGroup.WantsTime)
            {
                var standing = booked is not null ? $"In the diary for {Wording.Day(booked.Date, today)}" + (booked.Start is { } s ? " at " + s.ToString("HH:mm", CultureInfo.InvariantCulture) : "")
                    : task is not null ? (task.Done ? "Done: " : "Task: ") + task.Title
                    : $"Not in the diary yet, asked {Wording.Ago(days)}";
                lines.Add(new PersonLine(booked is null && task is not { Done: true } ? PersonSection.InHand : PersonSection.Done, PersonSource.DiaryAsk, mail.Subject, standing)
                    { Mail = mail, EventId = booked?.Id, TaskId = task?.Id, Late = booked is null && days > MailLateDays });
            }
            else
            {
                var standing = task is not null ? (task.Done ? "Done: " : "Task: ") + task.Title
                    : (group is { } g ? Triage.Name(g) : "Not sorted yet") + ", asked " + Wording.Ago(days);
                lines.Add(new PersonLine(task is { Done: true } ? PersonSection.Done : PersonSection.InHand, PersonSource.Mail, mail.Subject, standing)
                    { Mail = mail, TaskId = task?.Id, Late = task is null && days > MailLateDays });
            }
        }
        // Decisions others asked of them by name, in Needs a decision and not answered yet.
        foreach (var mail in facts.Inbox.Where(m => !m.Answered && Triage.Current(m) == TriageGroup.Decision
                     && !(m.From?.Address is { } a && addresses.Contains(a.Trim().ToLowerInvariant())) && Names(m.Subject + " " + m.Preview)))
            lines.Add(new PersonLine(PersonSection.NeedFromThem, PersonSource.Decision, mail.Subject, $"{mail.From?.Display ?? "Someone"} needs a decision") { Mail = mail });

        return new PersonList(person, [.. lines.OrderBy(l => l.Section).ThenBy(l => l.Late ? 0 : 1).ThenBy(l => l.Due ?? DateOnly.MaxValue)]);
    }

    private static string Line(PersonLine line) => line.Section == PersonSection.Done || line.Standing.Length == 0
        ? line.Title
        : $"{line.Title} ({char.ToLowerInvariant(line.Standing[0])}{line.Standing[1..]})";

    public static string Heading(PersonSection section) => section switch
    {
        PersonSection.NeedFromThem => "Need from you",
        PersonSection.InHand => "In hand",
        PersonSection.Waiting => "Waiting on",
        _ => "Done this week",
    };

    /// <summary>The order of the update: what is done first, as it is good news, and what is needed from them last.</summary>
    public static readonly IReadOnlyList<PersonSection> UpdateOrder = [PersonSection.Done, PersonSection.InHand, PersonSection.Waiting, PersonSection.NeedFromThem];

    /// <summary>A short status mail to the person: Done this week, In hand, Waiting on, Need from you.</summary>
    public static (string Subject, string Body) Update(PersonList list, DateOnly today, string myName)
    {
        var text = new StringBuilder($"Hi {list.Person.Name},\n\nHere's where your things stand.\n\n");
        foreach (var section in UpdateOrder)
        {
            var lines = list.In(section);
            text.Append(Heading(section)).Append('\n');
            if (lines.Count == 0)
                text.Append("- ").Append(section == PersonSection.NeedFromThem ? "Nothing at the moment." : "Nothing.").Append('\n');
            foreach (var line in lines.Take(10))
                text.Append("- ").Append(Line(line)).Append('\n');
            if (lines.Count > 10)
                text.Append(CultureInfo.InvariantCulture, $"- and {lines.Count - 10} more\n");
            text.Append('\n');
        }
        text.Append("Kind regards,\n").Append(myName);
        return ($"Where things stand, {today.ToString("d MMMM", CultureInfo.InvariantCulture)}", text.ToString());
    }

    /// <summary>The person's part of the weekly call's agenda: what is needed from them, then what is in hand and waiting, short.</summary>
    public static (string Heading, IReadOnlyList<string> Lines) Agenda(PersonList list)
    {
        var lines = new List<string>();
        lines.AddRange(list.In(PersonSection.NeedFromThem).Select(l => "Need from you: " + l.Title));
        lines.AddRange(list.In(PersonSection.InHand).Take(5).Select(l => "In hand: " + Line(l)));
        lines.AddRange(list.In(PersonSection.Waiting).Select(l => "Waiting on: " + Line(l)));
        var done = list.Count(PersonSection.Done);
        if (done > 0)
            lines.Add($"Done this week: {Wording.Count(done, "thing", "things")}");
        return ($"{list.Person.Name}'s list", lines);
    }
}
