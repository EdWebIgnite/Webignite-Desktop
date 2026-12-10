using Webignite.Core.Alerts;
using Webignite.Core.Calendar;
using Webignite.Core.Clients;
using Webignite.Core.Mail;
using Webignite.Core.Projects;

namespace Webignite.Desktop;

/// <summary>
/// Gathers what the Planner picks are worked out from (the rules are in Core): a person's list
/// (<see cref="PersonLists"/>), Plan my day (<see cref="DayPlan"/>), a meeting's brief (<see cref="MeetingBriefs"/>)
/// and Find a time (<see cref="FindTime"/>). Reads only; changes go through the pages' own commands.
/// </summary>
public static class PlannerPicks
{
    public static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);

    /// <summary>The people worked for, without the family: one list each.</summary>
    public static IReadOnlyList<Principal> People(AppServices services) => [.. services.Team().People.Where(p => !p.Family)];

    /// <summary>The person in Contacts a person worked for is: "Sam" is Sam Mercer, by first name.</summary>
    public static Person? ContactOf(AppServices services, Principal person) => ContactOf(services.Store.ListContacts(), person.Name);

    public static Person? ContactOf(IEnumerable<Person> contacts, string name) =>
        contacts.FirstOrDefault(c => c.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
        ?? contacts.FirstOrDefault(c => c.Name.StartsWith(name + " ", StringComparison.OrdinalIgnoreCase));

    public static PersonList List(AppServices services, Principal person)
    {
        var today = Today;
        var contact = ContactOf(services, person);
        return PersonLists.Build(new PersonListFacts
        {
            Today = today,
            Person = person,
            Names = contact is null ? [] : [contact.Name],
            Addresses = contact is null ? [] : [.. contact.Emails.Select(e => e.Value)],
            Tasks = services.Projects.EveryTask(),
            Todos = services.Store.ListTasks(),
            Inbox = Summaries.Inbox(services, 300),
            Events = services.Store.ListEvents(today.AddDays(-14), today.AddDays(60)),
        });
    }

    /// <summary>The meetings that take a day's time for Plan my day: every diary looked after but the family's, and entries in no diary (the assistant's own).</summary>
    public static IReadOnlyList<CalendarEvent> WorkEvents(AppServices services, DateOnly day)
    {
        var family = services.Settings.Diaries.Calendars.Where(c => c.Family).Select(c => c.Key).ToHashSet(StringComparer.Ordinal);
        return [.. services.Store.ListEvents(day, day).Where(e => e.Calendar is null || !family.Contains(e.Calendar))];
    }

    /// <summary>The time now in the diaries' zone.</summary>
    public static DateTime TheirNow(AppServices services) => Sweeps.TheirTime(services.Settings.Diaries, DateTimeOffset.Now).DateTime;

    public static PlanFacts Plan(AppServices services, DateOnly day)
    {
        var diaries = services.Settings.Diaries;
        var now = TheirNow(services);
        return new PlanFacts
        {
            Day = day,
            Now = DateOnly.FromDateTime(now) == day ? TimeOnly.FromDateTime(now) : DateOnly.FromDateTime(now) > day ? new TimeOnly(23, 59) : null,
            WorkStart = diaries.WorkStart,
            WorkEnd = diaries.WorkEnd,
            TravelMinutes = diaries.TravelMinutes,
            Events = WorkEvents(services, day),
            // My day: tasks given to me or nobody, in projects still going; not the partner's, nor a finished project's.
            Tasks = services.Projects.Mine(services.Me().Id),
        };
    }

    /// <summary>Mail in every inbox and Sent folder kept on this PC, for the last mails with a meeting's people.</summary>
    public static List<MailSummary> InAndOut(AppServices services, int each)
    {
        var mail = new List<MailSummary>();
        foreach (var account in services.Store.ListMailAccounts())
            foreach (var folder in services.Store.ListMailFolders(account.Id).Where(f => f.Role is FolderRole.Inbox or FolderRole.Sent))
                mail.AddRange(services.Store.ListMailSummaries(account.Id, folder.Path, each));
        return mail;
    }

    public static MeetingPack Pack(AppServices services, CalendarEvent meeting)
    {
        var facts = new MeetingPackFacts
        {
            Meeting = meeting,
            Today = Today,
            Contacts = services.Store.ListContacts(),
            Clients = services.Clients.List(),
            Mail = InAndOut(services, 300),
            Tasks = services.Projects.EveryTask(),
            Projects = [.. Webignite.Core.Projects.Everyday.Hidden(services.Projects.Projects())],
            Todos = services.Store.ListTasks(),
            Documents = services.Documents.List(),
            PeopleWorkedFor = [.. People(services).Select(p => p.Name)],
        };
        var pack = MeetingBriefs.Gather(facts);
        if (pack.Client is not { } client)
            return pack;
        // The client's folder is read only once the client is known, and only its top level and one below.
        var root = Files.FileOps.ClientRoot(services.Settings.Files);
        var match = Webignite.Core.Files.ClientFolders.For(client, root is null ? [] : Files.FileOps.Folders(root));
        if (match.Fit != Webignite.Core.Files.ClientFolders.Fit.Sure || match.Folder is not { } folder || !Directory.Exists(folder))
            return pack;
        var files = new List<BriefFile>();
        void Read(string path, int depth)
        {
            foreach (var entry in Files.FileOps.List(path))
            {
                if (!entry.IsFolder)
                    files.Add(new BriefFile(entry.Path, new DateTimeOffset(entry.Modified)));
                else if (depth > 0)
                    Read(entry.Path, depth - 1);
            }
        }
        try
        {
            Read(folder, 1);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Webignite.Data.AppLog.Write("Reading a client's folder for a brief", e);
        }
        return pack with { Files = MeetingBriefs.Recent(files, Today) };
    }

    /// <summary>The diary keys of the people worked for, by their names (each person's diary shares their key).</summary>
    public static string? DiaryOf(AppServices services, Principal person) =>
        services.Settings.Diaries.Calendars.FirstOrDefault(c => !c.Family && (c.Key == person.Id || c.Name.Equals(person.Name, StringComparison.OrdinalIgnoreCase)))?.Key;

    /// <summary>The first name to greet someone by: "Daniel" for Daniel Ashby.</summary>
    public static string FirstName(string name) => name.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? name;
}
