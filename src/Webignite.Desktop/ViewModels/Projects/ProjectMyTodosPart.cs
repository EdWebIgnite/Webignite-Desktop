using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core;
using Webignite.Core.Projects;
using Webignite.Core.Tasks;

namespace Webignite.Desktop.ViewModels;

// My to-dos in My tasks, as Asana's: to-dos are my own tasks in no project, listed with the tasks given to me by
// when they're due. They stay in their own list, so automatic reminders, the client page and Claude or ChatGPT
// keep working as before; one moved into a project becomes a task there.
public sealed partial class ProjectMyTodosPart(AppServices services, ProjectsViewModel page) : ViewModelBase
{
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddTodoCommand))]
    public partial string NewTodo { get; set; } = "";

    private bool CanAddTodo() => NewTodo.Trim().Length > 0;

    /// <summary>
    /// The one add box (<see cref="TaskTyping"/>): "Call the school Friday @Sam #Family" is a task due Friday, for
    /// Sam, in the Family project. With no project it is a task of my own in none. What was understood is said in a
    /// note that offers Undo.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanAddTodo))]
    private void AddTodo()
    {
        var (added, problem) = TypedTasks.Add(services, NewTodo, null, page.ShowMyTasks);
        if (added)
        {
            NewTodo = "";
            page.ShowMyTasks();
        }
        // After the list, which clears it.
        MyMessage = problem ?? "";
    }

    internal IReadOnlyList<TaskItem> MyTodos()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        services.Store.RaiseAutomaticTasks(services.Settings.Tasks, today);
        return services.Store.ListTasks();
    }

    internal void TickTodo(TaskItem todo, bool done)
    {
        var before = services.Store.ListTasks().FirstOrDefault(t => t.Id == todo.Id) ?? todo;
        services.Store.ChangeTask(todo.Id, t => t with { Done = done, DoneAt = done ? DateTimeOffset.UtcNow : null });
        TaskMoving.TodosChanged(services);
        services.OfferUndo(done ? $"Ticked off {todo.Title}" : $"{todo.Title} is back on the list", () =>
        {
            services.Store.ChangeTask(todo.Id, t => t with { Done = before.Done, DoneAt = before.DoneAt });
            TaskMoving.TodosChanged(services);
            page.ShowMyTasks();
        });
        Feedback.After(done ? Feedback.DoneTime(services.Settings.Appearance.Motion) : TimeSpan.Zero, page.ShowMyTasks);
    }

    internal void EditTodo(TaskItem todo) => services.Go.EditToDo(todo.Id);

    internal void SetTodoDue(TaskItem todo, DateOnly? due)
    {
        var before = services.Store.ListTasks().FirstOrDefault(t => t.Id == todo.Id) ?? todo;
        services.Store.ChangeTask(todo.Id, t => t with { Due = due, DueTime = due is null ? null : t.DueTime });
        TaskMoving.TodosChanged(services);
        page.ShowMyTasks();
        services.OfferUndo(due is { } day ? $"{todo.Title} moved to {Wording.DayPut(day, DateOnly.FromDateTime(DateTime.Today))}" : $"{todo.Title} has no date now", () =>
        {
            services.Store.ChangeTask(todo.Id, t => t with { Due = before.Due, DueTime = before.DueTime });
            TaskMoving.TodosChanged(services);
            page.ShowMyTasks();
        });
    }

    internal void DeleteTodo(TaskItem todo)
    {
        // Kept as stored now, not as the row last showed it, so Undo doesn't put back an older copy.
        todo = services.Store.ListTasks().FirstOrDefault(t => t.Id == todo.Id) ?? todo;
        services.Store.DeleteTask(todo.Id);
        TaskMoving.TodosChanged(services);
        page.ShowMyTasks();
        services.OfferUndo($"Removed \"{todo.Title}\"", () =>
        {
            services.Store.SaveTask(todo);
            TaskMoving.TodosChanged(services);
            page.ShowMyTasks();
        });
    }

    /// <summary>The client, or the quote or invoice, a to-do is about.</summary>
    internal void OpenTodoAbout(TaskItem todo)
    {
        if (todo.DocumentId is { } id && services.Documents.Get(id) is { } stored)
            services.Go.Document(stored);
        else if (services.Clients.Find(todo.Customer) is { } client)
            services.Go.Client(client);
    }

    internal bool TodoHasAbout(TaskItem todo) => todo.DocumentId is not null || services.Clients.Find(todo.Customer) is not null;

    /// <summary>Running projects a to-do can move into, for its right-click menu.</summary>
    internal IReadOnlyList<Project> ProjectsToMoveInto() => [.. ProjectRules.Listed(services.Projects.Projects(), false)];

    /// <summary>Moves a to-do into a project: a task there, given to me; the to-do goes. The note opens it; Ctrl+Z puts it back.</summary>
    internal void MoveTodoInto(TaskItem todo, Project project)
    {
        if (page.Ours(() => TaskMoving.TodoToProject(services, todo, project)) is not null)
            page.ShowMyTasks();
    }

    /// <summary>Who a to-do can be given to, for its right-click menu: your partner, or null when it can't reach them.</summary>
    internal string? GiveToName() => TaskMoving.GiveTo(services)?.Name;

    /// <summary>Gives a to-do to your partner (<see cref="TaskMoving.TodoToPartner"/>); Ctrl+Z puts it back.</summary>
    internal void GiveTodo(TaskItem todo)
    {
        if (page.Ours(() => TaskMoving.TodoToPartner(services, todo)) is not null)
            page.ShowMyTasks();
    }

    /// <summary>Makes a to-do both tick with your partner (<see cref="TaskMoving.TodoToBothTick"/>); Ctrl+Z puts it back.</summary>
    internal void BothTickTodo(TaskItem todo, int nagMinutes)
    {
        if (page.Ours(() => TaskMoving.TodoToBothTick(services, todo, nagMinutes)) is not null)
            page.ShowMyTasks();
    }

    /// <summary>A word about the last thing done to a to-do in My tasks, shown under its heading.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMyMessage))]
    public partial string MyMessage { get; internal set; } = "";

    public bool HasMyMessage => MyMessage.Length > 0;
}

/// <summary>A to-do in My tasks: tick it off, change when it's due, open what it's about, or move it into a project.</summary>
public sealed partial class TodoRow : ObservableObject
{
    private readonly ProjectsViewModel page;
    private readonly bool loading;

    public TodoRow(TaskItem todo, ProjectsViewModel page)
    {
        this.page = page;
        Todo = todo;
        loading = true;
        Done = todo.Done;
        loading = false;
    }

    public TaskItem Todo { get; }
    public string Title => Todo.Title;

    /// <summary>The line under its name: "To-do", with the client it's about.</summary>
    public string About => string.IsNullOrWhiteSpace(Todo.Customer) ? "No project" : $"No project · {Todo.Customer}";
    public bool IsAutomatic => Todo.Source == TaskSource.Auto;

    /// <summary>Who it is for and its company, as on a project task.</summary>
    public string ForName => page.PrincipalOf(Todo.For)?.Name ?? "";
    public string ForColour => page.PrincipalOf(Todo.For)?.Colour ?? "grey";
    public bool HasFor => page.PrincipalOf(Todo.For) is not null;
    public string CompanyName => page.CompanyOf(Todo.CompanyId)?.Name ?? "";
    public string CompanyColour => page.CompanyOf(Todo.CompanyId)?.Colour ?? "grey";
    public bool HasCompany => page.CompanyOf(Todo.CompanyId) is not null;

    public WhoMarks? Who => WhoMarks.For(page.PrincipalOf(Todo.For), page.CompanyOf(Todo.CompanyId));

    public string DueText => Todo.Due is { } due
        ? ProjectRules.DueLabel(due, DateOnly.FromDateTime(DateTime.Today)) + (Todo.DueTime is { } time ? " " + time.ToString("t", CultureInfo.CurrentCulture) : "")
        : "Due date";
    public bool HasDue => Todo.Due is not null;
    public bool IsLate => Todo.Due is { } due && !Done && due < DateOnly.FromDateTime(DateTime.Today);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Fade))]
    public partial bool Done { get; set; }

    public double Fade => Done ? 0.55 : 1;

    partial void OnDoneChanged(bool value)
    {
        if (!loading)
            page.MyTodosPart.TickTodo(Todo, value);
    }

    public void SetDue(DateOnly? due) => page.MyTodosPart.SetTodoDue(Todo, due);

    public bool HasAbout => page.MyTodosPart.TodoHasAbout(Todo);

    [RelayCommand]
    private void OpenAbout() => page.MyTodosPart.OpenTodoAbout(Todo);

    [RelayCommand]
    private void Delete() => page.MyTodosPart.DeleteTodo(Todo);

    /// <summary>Its details, time and reminder, in the tasks drawer.</summary>
    [RelayCommand]
    private void Edit() => page.MyTodosPart.EditTodo(Todo);

    public IReadOnlyList<Project> Projects => page.MyTodosPart.ProjectsToMoveInto();

    public void MoveInto(Project project) => page.MyTodosPart.MoveTodoInto(Todo, project);

    /// <summary>Your partner's name when this to-do can be given to them, else null.</summary>
    public string? GiveToName => page.MyTodosPart.GiveToName();

    public void GiveToPartner() => page.MyTodosPart.GiveTodo(Todo);

    public void BothTick(int nagMinutes) => page.MyTodosPart.BothTickTodo(Todo, nagMinutes);

    public string Tip => Todo.Notes is { Length: > 0 } notes ? notes : Title;

    public override string ToString() => Title.ToString(CultureInfo.CurrentCulture);
}
