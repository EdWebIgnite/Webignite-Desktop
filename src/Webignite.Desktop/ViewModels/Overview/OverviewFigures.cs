using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core;
using Webignite.Core.Documents;
using Webignite.Core.Mail;
using Webignite.Core.Overview;
using Webignite.Core.Projects;

namespace Webignite.Desktop.ViewModels;

/// <summary>
/// Overview's four headline figures: money past its date, quotes waiting, project tasks overdue and mail needing a
/// decision (<see cref="BusinessCards"/>). A click on one opens its list under the row, each line with what can be
/// done about it there; a second click, or another figure, closes it. The list is made only when opened.
/// </summary>
public sealed partial class OverviewViewModel
{
    [ObservableProperty]
    public partial HeadlineCard OwedCard { get; private set; } = new("", "", false);

    [ObservableProperty]
    public partial HeadlineCard QuotesCard { get; private set; } = new("0", "", false);

    [ObservableProperty]
    public partial HeadlineCard TasksCard { get; private set; } = new("0", "", false);

    [ObservableProperty]
    public partial HeadlineCard DecisionsCard { get; private set; } = new("0", "", false);

    /// <summary>The figure whose list is open under the row.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFigureList), nameof(FigureHeading), nameof(FigureEmpty), nameof(OwedOpen), nameof(QuotesOpen), nameof(TasksOpen), nameof(DecisionsOpen))]
    public partial FigureKind OpenFigure { get; private set; }

    public bool HasFigureList => OpenFigure != FigureKind.None;
    public bool OwedOpen => OpenFigure == FigureKind.Owed;
    public bool QuotesOpen => OpenFigure == FigureKind.Quotes;
    public bool TasksOpen => OpenFigure == FigureKind.Tasks;
    public bool DecisionsOpen => OpenFigure == FigureKind.Decisions;

    public ObservableCollection<FigureRow> FigureRows { get; } = [];

    public string FigureHeading => OpenFigure switch
    {
        FigureKind.Owed => "Invoices past their due date",
        FigureKind.Quotes => "Quotes waiting on clients",
        FigureKind.Tasks => "Project tasks past their date",
        FigureKind.Decisions => "Mail that needs a decision",
        _ => "",
    };

    public string FigureEmpty => OpenFigure switch
    {
        FigureKind.Owed => "Nothing is past its due date.",
        FigureKind.Quotes => "No quotes are waiting on clients.",
        FigureKind.Tasks => "Every project task is on time.",
        FigureKind.Decisions => "Nothing is waiting on a decision.",
        _ => "",
    };

    /// <summary>Opens a figure's list, or closes it when it is the one open.</summary>
    [RelayCommand]
    private void ToggleFigure(string which)
    {
        var kind = Enum.Parse<FigureKind>(which);
        OpenFigure = OpenFigure == kind ? FigureKind.None : kind;
        FillFigure();
    }

    [RelayCommand]
    private void CloseFigure()
    {
        OpenFigure = FigureKind.None;
        FillFigure();
    }

    /// <summary>Most lines a figure's list shows; the page it opens has the rest.</summary>
    public const int FigureShown = 12;

    private string? decisionKeyword;

    private void FillFigures(IReadOnlyList<StoredDocument> documents, DateOnly today)
    {
        OwedCard = BusinessCards.MoneyOwed(documents, today);
        QuotesCard = BusinessCards.QuotesWaiting(documents, today);
        TasksCard = BusinessCards.TasksOverdue(BusinessCards.OverdueTasks(services.Projects.Mine(services.Me().Id), services.Projects.Projects(), today),
            services.Projects.Projects(), today);
        decisionKeyword = AssistantCards.DecisionKeyword(services.Settings.MailCategories);
        DecisionsCard = decisionKeyword is { } decision
            ? AssistantCards.Decisions(Summaries.Inbox(services, 300), decision)
            : new HeadlineCard("0", "Add a mail group for decisions (Mail, Categories) to count them here.", false);
        FillFigure();
    }

    private void FillFigure()
    {
        FigureRows.Clear();
        var today = DateOnly.FromDateTime(DateTime.Today);
        IEnumerable<FigureRow> rows = OpenFigure switch
        {
            FigureKind.Owed => BusinessCards.OverdueInvoices(services.Documents.List(), today).Select(d => DocumentRow(d, BusinessCards.InvoiceLine(d, today), "Draft a reminder")),
            FigureKind.Quotes => BusinessCards.WaitingQuotes(services.Documents.List(), today).Select(d => DocumentRow(d, BusinessCards.QuoteLine(d, today), "Draft a follow-up")),
            FigureKind.Tasks => TaskRows(today),
            FigureKind.Decisions when decisionKeyword is { } keyword => BusinessCards.DecisionMail(Summaries.Inbox(services, 300), keyword).Select(m => MailRow(m, keyword)),
            _ => [],
        };
        foreach (var row in rows.Take(FigureShown))
            FigureRows.Add(row);
        OnPropertyChanged(nameof(HasFigureRows));
        OnPropertyChanged(nameof(NoFigureRows));
    }

    public bool HasFigureRows => FigureRows.Count > 0;
    public bool NoFigureRows => HasFigureList && FigureRows.Count == 0;

    /// <summary>Opens the page the open figure counts from: Quotes and invoices, the Planner or Mail.</summary>
    [RelayCommand]
    private void OpenFigurePage()
    {
        switch (OpenFigure)
        {
            case FigureKind.Owed:
                services.Go.To(Page.Invoices);
                break;
            case FigureKind.Quotes:
                services.Go.To(Page.Quotes);
                break;
            case FigureKind.Tasks:
                services.Go.MyTasks();
                break;
            case FigureKind.Decisions:
                services.Go.To(Page.Mail);
                break;
        }
    }

    private FigureRow DocumentRow(StoredDocument d, string detail, string chase) => FigureRow.ForDocument(services, d, detail, true, chase);

    private IEnumerable<FigureRow> TaskRows(DateOnly today)
    {
        var projects = services.Projects.Projects().ToDictionary(p => p.Id, p => p.Name, StringComparer.Ordinal);
        foreach (var task in BusinessCards.OverdueTasks(services.Projects.Mine(services.Me().Id), services.Projects.Projects(), today))
        {
            var late = Wording.Days(today.DayNumber - task.Due!.Value.DayNumber) + " late";
            var detail = projects.TryGetValue(task.ProjectId, out var name) ? $"{name}, {late}" : late;
            yield return new FigureRow(task.Title, detail, true,
            [
                new("Done", () => ChangeTask(task.Id, t => t with { Done = true })),
                new("Move to tomorrow", () => ChangeTask(task.Id, t => t with { Due = today.AddDays(1) })),
            ], () => services.Go.ProjectTask(task.Id));
        }
    }

    private Task ChangeTask(string id, Func<ProjectTask, ProjectTask> change)
    {
        var (_, problems) = services.Projects.ChangeTask(id, change);
        if (problems.Count > 0)
            services.ShowNote?.Invoke("Couldn't change the task", string.Join(" ", problems), null);
        Refresh();
        return Task.CompletedTask;
    }

    private FigureRow MailRow(MailSummary mail, string keyword) => new(
        mail.From?.Display is { Length: > 0 } from ? $"{from}: {mail.Subject}" : mail.Subject,
        mail.Date.ToLocalTime().ToString("g", System.Globalization.CultureInfo.CurrentCulture), false,
    [
        new("Decided", () => Regroup(mail, keyword, null, "Taken out of Needs a decision")),
        new("Not a decision", () => Regroup(mail, keyword, Triage.Fyi, "Moved to FYI; mail from this sender goes there from now on")),
        new("No reply needed", () => NoReply(mail, keyword)),
    ], () => services.Go.Mail(mail));

    // Nothing to answer, so nothing to decide either: the mail leaves Needs a decision as well as Needs you's replies,
    // and one Undo puts it back in both.
    private async Task NoReply(MailSummary mail, string keyword)
    {
        if (await InboxSorting.RegroupAsync(services, mail, keyword, null) is { } problem)
        {
            services.ShowNote?.Invoke("Couldn't change the mail", problem, null);
            return;
        }
        services.NoReplyNeeded(mail, () => PutBack(mail, keyword).Forget("Putting a mail back in Needs a decision", tell: true));
        Refresh();
    }

    private async Task PutBack(MailSummary mail, string keyword)
    {
        if (await InboxSorting.PutBackAsync(services, mail, keyword) is { } problem)
            services.ShowNote?.Invoke("Couldn't put the mail back", problem, null);
        Refresh();
    }

    private async Task Regroup(MailSummary mail, string from, string? to, string done)
    {
        if (await InboxSorting.RegroupAsync(services, mail, from, to) is { } problem)
        {
            services.ShowNote?.Invoke("Couldn't change the mail", problem, null);
            return;
        }
        services.ShowNote?.Invoke(done, mail.Subject, null);
        Refresh();
    }
}

/// <summary>One line in a figure's list: what it is, a short line under it, and what can be done about it there.</summary>
public sealed partial class FigureRow(string title, string detail, bool problem, IReadOnlyList<FigureAction> actions, Action open) : ObservableObject
{
    /// <summary>A quote or invoice: a click opens it; <paramref name="chase"/>, when given, drafts a reminder or follow-up to send.</summary>
    public static FigureRow ForDocument(AppServices services, StoredDocument d, string detail, bool problem, string? chase) => new(BusinessCards.DocumentTitle(d), detail, problem,
        chase is null ? [] :
        [
            new(chase, async () =>
            {
                var (message, trouble) = await Chasing.DraftAsync(services, services.Documents.Get(d.Id) ?? d);
                if (message is not null)
                    services.ShowNote?.Invoke(trouble ? "Couldn't draft it" : "Nothing to chase", message, null);
            }),
        ], () => services.Go.Document(services.Documents.Get(d.Id) ?? d));

    public string Title => title;
    public string Detail => detail;
    public bool Problem => problem;
    public IReadOnlyList<FigureAction> Actions => actions;

    [RelayCommand]
    private void Open() => open();
}

/// <summary>A button on a figure's line; busy while it runs, so a slow mailbox isn't clicked twice.</summary>
public sealed partial class FigureAction(string label, Func<Task> run) : ObservableObject
{
    public string Label => label;

    [ObservableProperty]
    public partial bool Busy { get; private set; }

    [RelayCommand]
    private async Task Run()
    {
        if (Busy)
            return;
        Busy = true;
        try
        {
            await run();
        }
        finally
        {
            Busy = false;
        }
    }
}
