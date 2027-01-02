using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Calendar;
using Webignite.Core.Clients;
using Webignite.Core.Documents;
using Webignite.Core.Mail;
using Webignite.Core.Notes;
using Webignite.Core.Projects;
using Webignite.Core.Tasks;

namespace Webignite.Desktop.ViewModels;

// At a glance, the first row of the client page: what they owe, last contact, the next meeting and what is waiting on
// whom. The rules are in ClientGlance; the mail part fills in once it is read.
public partial class ClientDetailViewModel
{
    private ClientGlanceInput? glanceInput;
    private ClientGlance? glance;

    public string GlanceSummary => glance?.Summary ?? "";
    public bool GlanceAttention => glance is { } g && (g.Owed.Late || g.OnYou.Any(l => l.Late));
    public ClientGlanceRow? GlanceOwed => Row(glance?.Owed);
    public ClientGlanceRow? GlanceContact => Row(glance?.LastContact);
    public ClientGlanceRow? GlanceMeeting => Row(glance?.NextMeeting);
    public IReadOnlyList<ClientGlanceRow> GlanceOnYou { get; private set; } = [];
    public IReadOnlyList<ClientGlanceRow> GlanceOnThem { get; private set; } = [];

    private ClientGlanceRow? Row(GlanceLine? line) => line is null ? null : new ClientGlanceRow(line, this);

    private void ShowGlance(ClientSummary summary, IReadOnlyList<(ProjectTask Task, Project Project)> tasks) => ShowGlance(new ClientGlanceInput
    {
        Client = client, Today = Today, Documents = summary.Documents, Todos = summary.OpenTasks, Events = summary.UpcomingEvents,
        Tasks = [.. tasks.Select(t => (t.Task, t.Project.Name))], NoReplyNeeded = services.Settings.NoReplyNeeded,
        // The mail already read stays until it has been read again.
        Mail = glanceInput?.Mail ?? [], Unanswered = glanceInput?.Unanswered ?? [],
    });

    private void ShowGlanceMail(IReadOnlyList<MailSummary> mail, IReadOnlyList<UnansweredMail>? unanswered = null)
    {
        if (glanceInput is not { } input)
            return;
        var outgoing = new Dictionary<(string, string), bool>();
        bool IsOutgoing(MailSummary m)
        {
            if (!outgoing.TryGetValue((m.AccountId, m.Folder), out var yes))
                outgoing[(m.AccountId, m.Folder)] = yes = MailFolders.IsOutgoing(services.Store.ListMailFolders(m.AccountId).FirstOrDefault(f => f.Path == m.Folder)?.Role);
            return yes;
        }
        ShowGlance(input with { Mail = [.. mail.Select(m => new GlanceMail(m, IsOutgoing(m)))], Unanswered = unanswered ?? input.Unanswered });
    }

    private void ShowGlance(ClientGlanceInput input)
    {
        glanceInput = input;
        glance = ClientGlance.Of(input);
        GlanceOnYou = [.. glance.OnYou.Select(l => new ClientGlanceRow(l, this))];
        GlanceOnThem = [.. glance.OnThem.Select(l => new ClientGlanceRow(l, this))];
        foreach (var name in (string[])[nameof(GlanceSummary), nameof(GlanceAttention), nameof(GlanceOwed), nameof(GlanceContact), nameof(GlanceMeeting), nameof(GlanceOnYou), nameof(GlanceOnThem)])
            OnPropertyChanged(name);
    }

    internal void OpenGlance(object? what)
    {
        switch (what)
        {
            case StoredDocument stored:
                Editor = new DocumentEditorViewModel(services.Documents.Get(stored.Id) ?? stored, services, CloseEditor);
                break;
            case MailSummary mail:
                services.Go.Mail(mail);
                break;
            case TaskItem todo:
                OpenTask(todo);
                break;
            case ProjectTask task:
                OpenTask(task);
                break;
            case CalendarEvent ev:
                OpenEvent(ev);
                break;
            case Note note:
                services.Go.Note(note.Id);
                break;
        }
    }
}

/// <summary>A line of At a glance; a click opens what it is about.</summary>
public sealed partial class ClientGlanceRow(GlanceLine line, ClientDetailViewModel owner)
{
    public string Text => line.Text;
    public bool Late => line.Late;
    public bool CanOpen => line.Opens is not null;

    [RelayCommand]
    private void Open() => owner.OpenGlance(line.Opens);
}
