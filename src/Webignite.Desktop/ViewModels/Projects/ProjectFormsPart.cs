using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core;
using Webignite.Core.Layout;
using Webignite.Core.Projects;

namespace Webignite.Desktop.ViewModels;

// Forms and surveys (ProjectForms in Core): the ones run for the project in another tool, each a task under its own
// heading, with a mail that asks people to fill it in and a summary of its results file.
public sealed partial class ProjectFormsPart(AppServices services, ProjectsViewModel page) : ViewModelBase
{
    private string? editing;
    private string? resultsOf;

    public ObservableCollection<FormRow> Forms { get; } = [];

    public bool Shows => services.Settings.Features.Has(Feature.Forms);
    public bool NothingYet => Forms.Count == 0;

    [ObservableProperty] public partial string CountText { get; private set; } = "";

    /// <summary>The boxes of a new form, or of the one being changed, are showing.</summary>
    [ObservableProperty] public partial bool IsEditing { get; private set; }

    public bool IsNew => editing is null;
    public string SaveText => IsNew ? "Add" : "Save";

    [ObservableProperty] public partial string Name { get; set; } = "";
    [ObservableProperty] public partial string Link { get; set; } = "";
    [ObservableProperty] public partial string For { get; set; } = "";
    [ObservableProperty] public partial DateTime? Opens { get; set; }
    [ObservableProperty] public partial DateTime? Closes { get; set; }
    [ObservableProperty] public partial string Responses { get; set; } = "";

    /// <summary>Who forms were for before, on any project.</summary>
    public ObservableCollection<string> ForChoices { get; } = [];

    partial void OnNameChanged(string value)
    {
        if (IsEditing && IsNew)
            page.HalfTyped("form", value);
    }

    internal void BringBack(string projectId)
    {
        resultsOf = null;
        Fill(null);
        Name = services.HalfTyped("form:" + projectId);
        IsEditing = Name.Length > 0;
    }

    internal void Load()
    {
        OnPropertyChanged(nameof(Shows));
        Forms.Clear();
        if (page.open is not { } project || !Shows)
            return;
        var today = DateOnly.FromDateTime(DateTime.Today);
        var tasks = services.Projects.AllTasks(project.Id);
        foreach (var task in ProjectForms.Listed(tasks))
            Forms.Add(new FormRow(task, today, this, task.Id == resultsOf));
        CountText = NothingYet ? "" : ProjectForms.Count(tasks);
        OnPropertyChanged(nameof(NothingYet));
    }

    private void Fill(ProjectTask? form)
    {
        editing = form?.Id;
        Name = form?.Title ?? "";
        Link = form?.FormLink ?? "";
        For = form?.FormFor ?? "";
        Opens = form?.Start?.ToDateTime(TimeOnly.MinValue);
        Closes = form?.Due?.ToDateTime(TimeOnly.MinValue);
        Responses = form is { FormResponses: > 0 } ? form.FormResponses.ToString(CultureInfo.CurrentCulture) : "";
        ForChoices.Clear();
        foreach (var who in services.Projects.Projects().SelectMany(p => services.Projects.AllTasks(p.Id)).Where(ProjectForms.Is).Select(t => t.FormFor.Trim())
            .Where(w => w.Length > 0).Distinct(StringComparer.CurrentCultureIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase))
            ForChoices.Add(who);
        OnPropertyChanged(nameof(IsNew));
        OnPropertyChanged(nameof(SaveText));
    }

    [RelayCommand]
    private void StartAdd()
    {
        Fill(null);
        IsEditing = true;
    }

    internal void Edit(ProjectTask form)
    {
        Fill(form);
        IsEditing = true;
    }

    [RelayCommand]
    private void Cancel()
    {
        page.HalfTyped("form", "");
        IsEditing = false;
        Fill(null);
        page.Message = "";
    }

    [RelayCommand]
    private void Save()
    {
        if (page.open is not { } project)
            return;
        DateOnly? opens = Opens is { } from ? DateOnly.FromDateTime(from) : null, closes = Closes is { } to ? DateOnly.FromDateTime(to) : null;
        ProjectTask? saved;
        IReadOnlyList<string> problems;
        if (editing is not { } id)
            (saved, problems) = page.Ours(() => services.Projects.AddForm(project.Id, Name, Link, For, opens, closes));
        else if (ProjectForms.TidyLink(Link) is var (link, wrong) && link is null)
            (saved, problems) = (null, [wrong!]);
        else if (Responses.Trim() is { Length: > 0 } typed && !int.TryParse(typed, NumberStyles.None, CultureInfo.CurrentCulture, out _))
            (saved, problems) = (null, ["Type the number of responses as a whole number."]);
        else
            (saved, problems) = page.Ours(() => services.Projects.ChangeTask(id, t => t with
            {
                Title = Name, FormLink = link, FormFor = For.Trim(), Start = opens, Due = closes,
                FormResponses = int.TryParse(Responses.Trim(), NumberStyles.None, CultureInfo.CurrentCulture, out var count) ? count : 0,
            }));
        page.Message = saved is null ? string.Join(" ", problems) : "";
        if (saved is null)
            return;
        Cancel();
        page.ShowTasks();
    }

    internal void SetStatus(ProjectTask form, FormStatus status)
    {
        page.Ours(() => services.Projects.ChangeTask(form.Id, t => ProjectForms.With(t, status)));
        page.ShowTasks();
    }

    internal void Open(ProjectTask form) => page.OpenTaskById(form.Id);

    internal void OpenLink(ProjectTask form)
    {
        if (Uri.TryCreate(form.FormLink, UriKind.Absolute, out var link))
            AppServices.OpenInBrowser(link).Forget("Opening a form", tell: true);
    }

    internal void Remove(ProjectTask form) => page.DeleteTask(form);

    /// <summary>Opens a mail with the form's link, to the project's people; others can be typed in. Once it has gone, a draft form counts as open.</summary>
    internal void Mail(ProjectTask form)
    {
        if (page.open is not { } project)
            return;
        ProjectMailing.Draft(services, project, services.Settings.ProjectMails.Form,
            new Dictionary<string, string> { ["Form"] = form.Title.Trim(), ["Link"] = form.FormLink, ["By"] = ProjectForms.MailBy(form) },
            () =>
            {
                services.Projects.ChangeTask(form.Id, t => t with { FormMailed = DateTimeOffset.Now, FormOpen = true });
                page.ShowTasks();
            });
    }

    /// <summary>The results file, kept with the form; its number of responses is taken from it and the summary opens.</summary>
    internal async Task Attach(ProjectTask form, string path)
    {
        page.Message = "";
        if (!FormResults.CanRead(path))
        {
            page.Message = "Results can be read from a CSV or Excel (.xlsx) file. Export them from the form's tool as one of those.";
            return;
        }
        var summary = await Task.Run(() => FormResults.Read(path, File.ReadAllBytes(path)));
        if (summary is null)
        {
            page.Message = $"No answers could be read from {Path.GetFileName(path)}.";
            return;
        }
        if (page.Ours(() => services.Projects.Attach(form.Id, path)).Problem is { } problem)
        {
            page.Message = problem;
            return;
        }
        page.Ours(() => services.Projects.ChangeTask(form.Id, t => t with { FormResponses = summary.Responses }));
        resultsOf = form.Id;
        page.ShowTasks();
    }

    internal void ShowResults(ProjectTask form, bool show)
    {
        resultsOf = show ? form.Id : null;
        foreach (var row in Forms)
            row.ShowResults(row.Task.Id == resultsOf);
    }

    /// <summary>The summary of a form's results file, or why there is none.</summary>
    internal async Task<(FormSummary? Summary, string Problem)> Results(ProjectTask form)
    {
        if (ProjectForms.Results(form) is not { } file)
            return (null, "");
        var path = services.Projects.PathOf(form.Id, file);
        if (!File.Exists(path))
            return (null, $"{file.FileName} isn't on this PC yet. It comes over with sync when it was added on the other one.");
        var summary = await Task.Run(() => FormResults.Read(file.FileName, File.ReadAllBytes(path)));
        return (summary, summary is null ? $"No answers could be read from {file.FileName}." : "");
    }
}

/// <summary>A form or survey: where it stands, when it closes, how many answered, and its results once its file is attached.</summary>
public sealed partial class FormRow : ObservableObject
{
    private readonly ProjectFormsPart part;

    public FormRow(ProjectTask task, DateOnly today, ProjectFormsPart part, bool showsResults)
    {
        Task = task;
        this.part = part;
        IsPast = ProjectForms.IsPast(task, today);
        Line = ProjectForms.Line(task, today);
        MailedText = task.FormMailed is { } at ? $"Mailed {Wording.Ago(Math.Max(0, today.DayNumber - DateOnly.FromDateTime(at.LocalDateTime).DayNumber))}" : "";
        if (showsResults)
            ShowResults(true);
    }

    public ProjectTask Task { get; }
    public string Title => Task.Title;
    public string Line { get; }
    public bool IsPast { get; }
    public string MailedText { get; }
    public bool HasLink => Task.FormLink.Length > 0;

    public static IReadOnlyList<string> Statuses { get; } = ["Draft", "Open", "Closed"];

    public int StatusIndex
    {
        get => (int)ProjectForms.Status(Task);
        set
        {
            if (value >= 0 && value != StatusIndex)
                part.SetStatus(Task, (FormStatus)value);
        }
    }

    public bool HasResults => ProjectForms.Results(Task) is not null;
    public string ResultsText => ShowsResults ? "Hide the results" : "Show the results";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ResultsText))]
    public partial bool ShowsResults { get; private set; }

    [ObservableProperty] public partial string ResultsNote { get; private set; } = "";

    public ObservableCollection<FormQuestionRow> Questions { get; } = [];

    /// <summary>The last reading of the results file, for tests.</summary>
    internal Task Reading { get; private set; } = System.Threading.Tasks.Task.CompletedTask;

    internal void ShowResults(bool show)
    {
        if (show == ShowsResults)
            return;
        ShowsResults = show;
        Questions.Clear();
        ResultsNote = "";
        if (show)
            (Reading = ReadResults()).Forget("Reading a form's results", tell: true);
    }

    private async Task ReadResults()
    {
        ResultsNote = "Reading the results…";
        var (summary, problem) = await part.Results(Task);
        if (!ShowsResults)
            return;
        ResultsNote = summary is null ? problem : $"{Wording.Count(summary.Responses, "response")} in {ProjectForms.Results(Task)?.FileName}";
        foreach (var question in summary?.Questions ?? [])
            Questions.Add(new FormQuestionRow(question));
    }

    [RelayCommand]
    private void ToggleResults() => part.ShowResults(Task, !ShowsResults);

    [RelayCommand]
    private void Open() => part.Open(Task);

    [RelayCommand]
    private void OpenLink() => part.OpenLink(Task);

    [RelayCommand]
    private void Mail() => part.Mail(Task);

    [RelayCommand]
    private void Edit() => part.Edit(Task);

    [RelayCommand]
    private void Remove() => part.Remove(Task);

    public Task Attach(string path) => part.Attach(Task, path);
}

/// <summary>A question of a form's results: a bar per answer, or what people wrote.</summary>
public sealed partial class FormQuestionRow(FormQuestion question) : ObservableObject
{
    /// <summary>How many written answers show before Show all.</summary>
    public const int TextsShown = 5;

    public string Title => question.Title;
    public string About => string.Join(", ", new[]
    {
        question.Answered == 0 ? "Nobody answered" : $"{question.Answered} answered",
        question.Average is { } average ? $"average {average.ToString("0.0", CultureInfo.CurrentCulture)}" : "",
        question.Several ? "could pick more than one" : "",
    }.Where(p => p.Length > 0));

    public IReadOnlyList<FormAnswerRow> Answers { get; } = [.. question.Answers.Select(a => new FormAnswerRow(a))];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Texts), nameof(MoreText))]
    public partial bool All { get; private set; }

    public IReadOnlyList<string> Texts => All ? question.Texts : [.. question.Texts.Take(TextsShown)];
    public bool HasMore => question.Texts.Count > TextsShown;
    public string MoreText => All ? "Show fewer" : $"Show all {question.Texts.Count}";

    [RelayCommand]
    private void ShowAll() => All = !All;
}

/// <summary>An answer, how often it was given and its share.</summary>
public sealed class FormAnswerRow(FormAnswer answer)
{
    public string Text => answer.Text;
    public double Share => answer.Share;
    public string Count => $"{answer.Times} ({Math.Round(answer.Share * 100)}%)";
}
