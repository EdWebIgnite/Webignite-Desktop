using System.Globalization;
using System.Text;
using Webignite.Core.Clients;
using Webignite.Core.Documents;
using Webignite.Core.Mail;
using Webignite.Core.Notes;
using Webignite.Core.Projects;
using Webignite.Core.Tasks;

namespace Webignite.Core.Search;

public enum HitKind { Client, Person, Project, Quote, Invoice, Mail, Todo, ProjectTask, Note, Login, File, Page, Setting }

/// <summary>
/// A page, a tool or a Settings section, so typing its name ("renewals", "backups") goes there. The key is the app's own
/// way of opening it; the words are more it can be found by, such as what it does.
/// </summary>
public sealed record SearchPlace(string Key, string Title, string Detail, bool IsSetting = false);

/// <summary>One search result. Exactly one of the references is set, matching the kind.</summary>
public sealed record SearchHit(HitKind Kind, string Title, string Detail, int Score)
{
    public Client? Client { get; init; }
    public StoredDocument? Document { get; init; }
    public MailSummary? Mail { get; init; }
    public TaskItem? Task { get; init; }
    public Note? Note { get; init; }
    public Person? Person { get; init; }
    public Project? Project { get; init; }
    public ProjectTask? ProjectTask { get; init; }

    /// <summary>A site login, found by its site name, address, username or notes. Never by its password.</summary>
    public SiteLogin? Login { get; init; }

    /// <summary>The client a site login belongs to.</summary>
    public Client? LoginClient { get; init; }

    public string? FilePath { get; init; }

    /// <summary>The page, tool or Settings section a Page or Setting hit opens.</summary>
    public SearchPlace? Place { get; init; }

    /// <summary>Whether two hits are the same thing, also when their words are alike, such as two mails with one subject.</summary>
    public bool IsSame(SearchHit other) => Kind == other.Kind && Equals(Id, other.Id);

    private object? Id => Client?.Id ?? Person?.Id ?? Project?.Id ?? Document?.Id ?? Task?.Id ?? ProjectTask?.Id ?? Note?.Id ?? Login?.Id ?? FilePath ?? Place?.Key
        ?? (object?)(Mail is { } m ? (m.AccountId, m.Folder, m.Uid) : null);

    public string KindLabel => Kind switch
    {
        HitKind.Page => "Page",
        HitKind.Setting => "Settings",
        HitKind.Client => "Client",
        HitKind.Person => "Person",
        HitKind.Quote => "Quote",
        HitKind.Invoice => "Invoice",
        HitKind.Mail => "Mail",
        HitKind.Todo or HitKind.ProjectTask => "Task",
        HitKind.Project => "Project",
        HitKind.Note => "Note",
        HitKind.Login => "Site login",
        _ => "File",
    };
}

/// <summary>What Ctrl+K looks through.</summary>
public sealed record SearchSources
{
    public IReadOnlyList<Client> Clients { get; init; } = [];
    public IReadOnlyList<StoredDocument> Documents { get; init; } = [];
    public IReadOnlyList<MailSummary> Mail { get; init; } = [];
    public IReadOnlyList<TaskItem> Tasks { get; init; } = [];

    public IReadOnlyList<Project> Projects { get; init; } = [];

    /// <summary>The tasks in the projects; done ones are left out by the search.</summary>
    public IReadOnlyList<ProjectTask> ProjectTasks { get; init; } = [];

    /// <summary>Notes, Deleted ones left out by the search.</summary>
    public IReadOnlyList<Note> Notes { get; init; } = [];

    public IReadOnlyList<SiteLogin> Logins { get; init; } = [];

    /// <summary>People in Contacts.</summary>
    public IReadOnlyList<Person> People { get; init; } = [];

    /// <summary>Paths of files and folders to match by name: recent files and what's in the client folders.</summary>
    public IReadOnlyList<string> Files { get; init; } = [];

    /// <summary>More to find a file by: its tags, and the words around a match found inside it.</summary>
    public IReadOnlyDictionary<string, string> FileWords { get; init; } = new Dictionary<string, string>();

    /// <summary>The pages, tools and Settings sections, found by name.</summary>
    public IReadOnlyList<SearchPlace> Places { get; init; } = [];
}

/// <summary>
/// Search across clients, projects and their tasks, quotes, invoices, mail, to-dos, notes, site logins, files and renewals, and the app's
/// own pages, tools and Settings sections. Every word typed must appear somewhere;
/// a match at the start of the title ranks highest. Accents and case don't matter.
/// </summary>
public static class QuickSearch
{
    public const int Limit = 30;
    private const int PerKind = 8;

    public static IReadOnlyList<SearchHit> Find(string query, SearchSources sources)
    {
        var words = Words(query);
        if (words.Length == 0)
            return [];
        var hits = new List<SearchHit>();

        Add(hits, words, sources.Clients.Select(c => new SearchHit(HitKind.Client, c.Name,
            Join(c.ContactPerson, c.Email, c.Phone, c.Website), 0) { Client = c }),
            c => Join(c.Client!.Notes, c.Client.Address));

        Add(hits, words, sources.People.Select(p => new SearchHit(HitKind.Person, p.Name,
            Join(p.Role, ClientName(sources.Clients, p.ClientId) ?? p.Company, p.Email, p.Phone), 0) { Person = p }),
            h => Join(string.Join(" ", h.Person!.Emails.Select(e => e.Value)), string.Join(" ", h.Person.Phones.Select(e => e.Value)),
                string.Join(" ", h.Person.Groups), h.Person.Notes));

        Add(hits, words, Everyday.Hidden(sources.Projects).Select(p => new SearchHit(HitKind.Project, p.Name,
            Join(ClientName(sources.Clients, p.ClientId), p.Due?.ToString("d MMM yyyy", CultureInfo.InvariantCulture)), 0) { Project = p }),
            h => h.Project!.Notes);

        foreach (var kind in new[] { DocumentKind.Quote, DocumentKind.Invoice })
        {
            Add(hits, words, sources.Documents.Where(d => d.Document.Kind == kind).Select(d => new SearchHit(
                kind == DocumentKind.Quote ? HitKind.Quote : HitKind.Invoice,
                Join(Webignite.Core.Documents.OwnInvoicing.NumberOf(d), d.Document.Customer.Name),
                Join(d.Document.Reference, d.Document.Total is { } total ? Money.Show(total, d.Document.Currency) : null,
                    d.Document.Date?.ToString("d MMM yyyy", CultureInfo.InvariantCulture)), 0) { Document = d }),
                h => Join(string.Join(" ", h.Document!.Document.Lines.Select(l => l.Description)), h.Document.Document.Customer.Email));
        }

        Add(hits, words, sources.Mail.OrderByDescending(m => m.Date).Select(m => new SearchHit(HitKind.Mail,
            string.IsNullOrWhiteSpace(m.Subject) ? "(no subject)" : m.Subject,
            Join(m.From?.Display, m.Date.ToLocalTime().ToString("d MMM yyyy", CultureInfo.InvariantCulture)), 0) { Mail = m }),
            h => Join(h.Mail!.From?.Address, h.Mail.Preview));

        Add(hits, words, sources.Tasks.Where(t => !t.Done).Select(t => new SearchHit(HitKind.Todo, t.Title,
            Join(t.Customer, t.Due?.ToString("d MMM yyyy", CultureInfo.InvariantCulture)), 0) { Task = t }),
            h => h.Task!.Notes ?? "");

        var projects = sources.Projects.ToDictionary(p => p.Id, StringComparer.Ordinal);
        Add(hits, words, sources.ProjectTasks.Where(t => !t.Done).Select(t => new SearchHit(HitKind.ProjectTask, t.Title,
            Join(projects.GetValueOrDefault(t.ProjectId)?.Name, t.Due?.ToString("d MMM yyyy", CultureInfo.InvariantCulture)), 0) { ProjectTask = t }),
            h => Join(h.ProjectTask!.Notes, string.Join(" ", h.ProjectTask.Tags), ClientName(sources.Clients, h.ProjectTask.ClientId)));

        Add(hits, words, sources.Notes.Where(n => n.Deleted is null).OrderByDescending(n => n.Changed).Select(n => new SearchHit(HitKind.Note,
            NoteRules.Name(n), Join(ClientName(sources.Clients, n.ClientId), n.Folder), 0) { Note = n }),
            h => h.Note!.Text);

        // The password is never looked at or shown: only what the login is for and who signs in.
        Add(hits, words, sources.Logins.Select(l => (Login: l, Client: sources.Clients.FirstOrDefault(c => c.Id == l.ClientId)))
            .Where(x => x.Client is not null)
            .Select(x => new SearchHit(HitKind.Login, x.Login.Site, Join(x.Client!.Name, SiteLogins.Shown(x.Login.Address), x.Login.UserName), 0)
            { Login = x.Login, LoginClient = x.Client }),
            h => h.Login!.Notes ?? "");

        Add(hits, words, sources.Files.Concat(sources.FileWords.Keys).Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(p => new SearchHit(HitKind.File, FileName(p), Join(Folder(p), sources.FileWords.GetValueOrDefault(p)), 0) { FilePath = p }),
            _ => "");

        // Pages and tools, then Settings sections: found by their name, or by what they do.
        foreach (var setting in new[] { false, true })
            Add(hits, words, sources.Places.Where(p => p.IsSetting == setting).DistinctBy(p => p.Key, StringComparer.Ordinal)
                .Select(p => new SearchHit(setting ? HitKind.Setting : HitKind.Page, p.Title, setting ? "Settings" : p.Detail, 0) { Place = p }),
                h => h.Place!.Detail);

        return hits.OrderByDescending(h => h.Score).ThenBy(h => h.Kind).Take(Limit).ToList();
    }

    private static void Add(List<SearchHit> hits, string[] words, IEnumerable<SearchHit> candidates, Func<SearchHit, string> more)
    {
        var found = new List<SearchHit>();
        foreach (var hit in candidates)
        {
            var title = Fold(hit.Title);
            var rest = Fold(hit.Detail + " " + more(hit));
            var score = 0;
            var all = true;
            foreach (var word in words)
            {
                if (title.StartsWith(word, StringComparison.Ordinal))
                    score += 30;
                else if (title.Contains(" " + word, StringComparison.Ordinal))
                    score += 20;
                else if (title.Contains(word, StringComparison.Ordinal))
                    score += 12;
                else if (rest.Contains(word, StringComparison.Ordinal))
                    score += 5;
                else
                {
                    all = false;
                    break;
                }
            }
            if (all)
                found.Add(hit with { Score = score });
        }
        hits.AddRange(found.OrderByDescending(h => h.Score).Take(PerKind));
    }

    private static string? ClientName(IReadOnlyList<Client> clients, string? id) =>
        id is null ? null : clients.FirstOrDefault(c => c.Id == id)?.Name;

    // Split on both slashes so a Windows path reads right wherever it's shown.
    private static string FileName(string path) => path.TrimEnd('\\', '/')[(path.TrimEnd('\\', '/').LastIndexOfAny(['\\', '/']) + 1)..];

    private static string Folder(string path)
    {
        var trimmed = path.TrimEnd('\\', '/');
        var cut = trimmed.LastIndexOfAny(['\\', '/']);
        return cut > 0 ? trimmed[..cut] : "";
    }

    private static string[] Words(string query) =>
        Fold(query).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>Lower case, without accents, so "Lerato" finds "léràto" and "INV-0107" finds "inv-0107".</summary>
    public static string Fold(string text) => Writing.PlainText.Fold(text);

    private static string Join(params string?[] parts) => string.Join(" · ", parts.Where(p => !string.IsNullOrWhiteSpace(p)));
}
