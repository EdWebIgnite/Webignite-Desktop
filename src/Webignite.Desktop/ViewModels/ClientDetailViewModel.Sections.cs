using System.Collections.Specialized;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Webignite.Core.Clients;

namespace Webignite.Desktop.ViewModels;

// The client page's folding rows: which are open and in what order (the same for every client), and the
// one-line summary each shows while closed.
public partial class ClientDetailViewModel
{
    public static readonly IReadOnlyList<string> SectionKeys = ["glance", "todo", "documents", "mail", "timeline", "people", "checklist", "projects", "logins", "files"];

    private SectionsViewModel? sections;

    /// <summary>Made the first time the page asks, so it reads the saved layout once.</summary>
    public SectionsViewModel Sections => sections ??= MakeSections();

    private SectionsViewModel MakeSections()
    {
        var made = new SectionsViewModel(services.Settings, "client", SectionKeys, ["glance", "todo", "documents"], newOnTop: ["glance"]);
        // Each summary follows what it sums up.
        void Follow(INotifyCollectionChanged list, params string[] names) => list.CollectionChanged += (_, _) =>
        {
            foreach (var name in names)
                OnPropertyChanged(name);
        };
        Follow(Tasks, nameof(TodoSummary), nameof(TodoAttention));
        Follow(Events, nameof(TodoSummary));
        Follow(Documents, nameof(DocumentsSummary), nameof(DocumentsAttention));
        Follow(Mail, nameof(MailSummary));
        Follow(People, nameof(PeopleSummary));
        Follow(OnboardingItems, nameof(ChecklistSummary));
        Follow(Logins, nameof(LoginsSummary));
        Follow(NoteLinks, nameof(FilesSummary));
        Follow(LogEntries, nameof(FilesSummary));
        Follow(FileRows, nameof(FilesSummary));
        PropertyChanged += SummaryInputs;
        made.PropertyChanged += (_, _) => FitParts();
        FitParts(made);
        return made;
    }

    /// <summary>All mail with this client, to read and answer on their page; there only while the Mail section is open.</summary>
    [ObservableProperty] public partial MailboxViewModel? Mailbox { get; private set; }

    /// <summary>Their mail, quotes, invoices, meetings and notes by date; there only while the Timeline section is open.</summary>
    [ObservableProperty] public partial ClientTimelineViewModel? Timeline { get; private set; }

    private bool left; // another page or client is open now

    // The mailbox and the timeline are made as their section opens and let go as it closes.
    private void FitParts(SectionsViewModel? with = null)
    {
        bool Wanted(string key) => !left && !isNew && (with ?? sections)?.IsOpen(key) == true;
        if (Wanted("mail") != Mailbox is not null)
        {
            var gone = Mailbox;
            Mailbox = gone is null ? new MailboxViewModel(services, Webignite.Core.Mail.MailScope.Client(client.Id)) : null;
            gone?.Dispose();
        }
        if (Wanted("timeline") != Timeline is not null)
        {
            var gone = Timeline;
            Timeline = gone is null ? new ClientTimelineViewModel(services, client.Id, OpenGlance) : null;
            gone?.Dispose();
        }
    }

    private void SummaryInputs(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(Owed):
                OnPropertyChanged(nameof(DocumentsSummary));
                break;
            case nameof(TimeSummary):
                OnPropertyChanged(nameof(ProjectsSummary));
                break;
            case nameof(FolderPath):
                OnPropertyChanged(nameof(FilesSummary));
                break;
            case nameof(OnboardingProgress):
                OnPropertyChanged(nameof(ChecklistSummary));
                break;
        }
    }

    public string TodoSummary
    {
        get
        {
            var overdue = Tasks.Count(t => t.IsOverdue);
            var open = Tasks.Count switch { 0 => "Nothing to do", 1 => "1 to do", var n => $"{n} to do" };
            var parts = new List<string> { open };
            if (overdue > 0)
                parts.Add($"{overdue} overdue");
            if (Events.Count > 0)
                parts.Add(Events.Count == 1 ? "1 coming up" : $"{Events.Count} coming up");
            return string.Join(", ", parts);
        }
    }

    public bool TodoAttention => Tasks.Any(t => t.IsOverdue);

    public string DocumentsSummary =>
        HasOwed ? Owed
        : Documents.Count switch { 0 => "None yet", 1 => "1 quote or invoice", var n => $"{n} quotes and invoices" };

    public bool DocumentsAttention => Documents.Any(d => d.IsOverdue);

    public string MailSummary => Mail.Count switch
    {
        0 => "None found",
        _ => $"Latest {Mail[0].When}",
    };

    public string PeopleSummary => People.Count switch
    {
        0 => "Nobody yet",
        <= 2 => string.Join(", ", People.Select(p => p.Name)),
        _ => $"{People[0].Name}, {People[1].Name} and {People.Count - 2} more",
    };

    public string ChecklistSummary => HasOnboarding ? Onboarding.Progress(client) : "Not started";

    public string ProjectsSummary => (ProjectRows.Count, ShowsTime) switch
    {
        (0, true) => TimeSummary.TrimEnd('.'),
        (0, false) => "No projects yet",
        (var n, true) => $"{(n == 1 ? "1 project" : $"{n} projects")}, {LowerFirst(TimeSummary.TrimEnd('.'))}",
        (var n, false) => n == 1 ? "1 project" : $"{n} projects",
    };

    /// <summary>Time is switched on (Settings, Features): the hourly rates and the time logged show. Off, the section is only projects.</summary>
    public bool ShowsTime => services.Settings.Features.Has(Webignite.Core.Layout.Feature.Time);

    public string ProjectsTitle => ShowsTime ? "Projects and time" : "Projects";

    public string ProjectsHint => ShowsTime
        ? "Add a project, like New website or Monthly SEO. It's in the Planner too, and you can log time and file mail under it."
        : "Add a project, like New website or Monthly SEO. It's in the Planner too, and you can file mail under it.";

    private static string LowerFirst(string text) => text.Length == 0 ? text : char.ToLowerInvariant(text[0]) + text[1..];

    public string LoginsSummary => Logins.Count switch { 0 => "None yet", 1 => "1 saved", var n => $"{n} saved" };

    public string FilesSummary
    {
        get
        {
            var notes = NoteLinks.Count + LogEntries.Count;
            var parts = new List<string> { HasFolder ? "Folder linked" : "No folder" };
            if (FileRows.Count > 0)
                parts.Add(FileRows.Count == 1 ? "1 file" : $"{FileRows.Count} files");
            if (notes > 0)
                parts.Add(notes == 1 ? "1 note" : $"{notes} notes");
            return string.Join(", ", parts);
        }
    }
}
