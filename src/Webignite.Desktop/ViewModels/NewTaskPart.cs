using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Projects;
using Webignite.Core.Tasks;

namespace Webignite.Desktop.ViewModels;

/// <summary>A task the New task panel saved: its id, and whether it is in a project or in My tasks.</summary>
public sealed record NewTaskSaved(string Id, bool InProject, string Said, DateOnly? Due);

/// <summary>
/// The New task panel, the one way a task is added from a mail, a client, a renewal, the agenda or a picture: the
/// words, the day, notes, and where it goes (My tasks or a project), shown and changeable before anything is saved
/// (<see cref="NewTasks"/>). Saving says where it went, in a note that opens it; Ctrl+Z takes it back.
/// </summary>
public sealed partial class NewTaskPart : ViewModelBase
{
    private readonly AppServices services;
    private readonly TaskStart start;
    private readonly Action? undone;

    /// <param name="undone">Told when Ctrl+Z takes the saved task back, so the page that asked can show it's gone.</param>
    public NewTaskPart(AppServices services, TaskStart start, Action? undone = null)
    {
        this.services = services;
        this.start = start;
        this.undone = undone;
        var projects = services.Projects.Projects();
        Places = NewTasks.Places(projects, services.Clients.List(), start.ClientId);
        Place = NewTasks.Suggest(start, Places, projects);
        Title = start.Title;
        Notes = start.Notes ?? "";
        Due = start.Due?.ToDateTime(TimeOnly.MinValue);
        Time = new TaskTimePart(services, null, null);
        opened = Typed;
    }

    // As it was opened, to know whether anything was typed.
    private readonly (string, string, DateTime?, string, RemindChoice?, TaskPlace) opened;
    private (string, string, DateTime?, string, RemindChoice?, TaskPlace) Typed => (Title, Notes, Due, Time.Text, Time.Remind, Place);

    internal bool HasTyping => Typed != opened;

    internal void SaveFirst() => Problem = "Save it or Cancel first.";

    /// <summary>"From a mail from Thandi Mokoena", under the heading.</summary>
    public string From => start.From;
    public bool HasFrom => From.Length > 0;

    [ObservableProperty]
    public partial string Title { get; set; } = "";

    partial void OnTitleChanged(string value) => Problem = "";

    [ObservableProperty] public partial string Notes { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDue))]
    public partial DateTime? Due { get; set; }

    /// <summary>A day is set, so a time and reminder can be.</summary>
    public bool HasDue => Due is not null;

    /// <summary>The time it's due by and the reminder before it.</summary>
    public TaskTimePart Time { get; }

    /// <summary>My tasks, then the client's projects, then the other running projects.</summary>
    public IReadOnlyList<TaskPlace> Places { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PlaceLine))]
    public partial TaskPlace Place { get; set; }

    /// <summary>What the place picked means, under the list.</summary>
    public string PlaceLine => Place.IsMyTasks
        ? "My tasks: your own list on My day, in no project. You can move it into a project later."
        : $"A task in {Place.Name}, given to you" + (start.Mail is null ? "." : ", linked to the mail.");

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProblem))]
    public partial string Problem { get; private set; } = "";

    public bool HasProblem => Problem.Length > 0;

    /// <summary>What was saved, once it has been; null while the panel is open or after Cancel.</summary>
    public NewTaskSaved? Saved { get; private set; }

    /// <summary>Saved or cancelled: the window or drawer holding the panel closes it.</summary>
    public event Action? Finished;

    [RelayCommand]
    private void Today() => Due = DateTime.Today;

    [RelayCommand]
    private void Tomorrow() => Due = DateTime.Today.AddDays(1);

    [RelayCommand]
    private void NoDate() => Due = null;

    [RelayCommand]
    internal void Save()
    {
        if (NewTasks.Problem(Title) is { } problem)
        {
            Problem = problem;
            return;
        }
        if (Time.HasProblem)
        {
            Problem = Time.Problem;
            return;
        }
        var today = DateOnly.FromDateTime(DateTime.Today);
        var due = Due is { } d ? DateOnly.FromDateTime(d) : (DateOnly?)null;
        var time = due is null ? null : Time.Time;
        var place = Place;
        var said = NewTasks.Said(Title, due, place, today, time);
        if (place.ProjectId is not { } projectId)
        {
            var todo = services.Store.SaveTask(NewTasks.ToTodo(start, Title, due, Notes, DateTimeOffset.UtcNow, TaskItem.NewId())
                with { DueTime = time, RemindBefore = Time.RemindBefore });
            TodosChanged();
            services.OfferOpen(said, () => services.Go.MyTasks(), () =>
            {
                services.Store.DeleteTask(todo.Id);
                TodosChanged();
                undone?.Invoke();
            });
            Saved = new NewTaskSaved(todo.Id, false, said, due);
        }
        else
        {
            var (task, problems) = services.Projects.AddTask(
                NewTasks.ToProjectTask(start, Title, due, Notes, projectId, services.Me().Id, ProjectRules.NewId())
                    with { DueTime = time, RemindBefore = Time.RemindBefore }, first: true);
            if (task is null)
            {
                Problem = string.Join(" ", problems);
                return;
            }
            services.OfferOpen(said, () => services.Go.ProjectTask(task.Id), () =>
            {
                services.Projects.DeleteTask(task.Id);
                undone?.Invoke();
            });
            Saved = new NewTaskSaved(task.Id, true, said, due);
        }
        Finished?.Invoke();
    }

    [RelayCommand]
    internal void Cancel() => Finished?.Invoke();

    private void TodosChanged()
    {
        services.TodayChanged();
        services.AreasChanged?.Invoke(["todos"]);
    }
}
