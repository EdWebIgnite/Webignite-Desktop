using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Projects;

namespace Webignite.Desktop.ViewModels;

// Dependencies, as Asana's: in the task pane, the tasks it's waiting on, in its project or another (found by typing
// part of a name, or picked from the list; taken off with the cross) and the ones it holds up. A task still waiting shows a small sign in the list, on its card and
// in the calendar.
public sealed partial class TaskDetail
{
    public ObservableCollection<DependencyRow> WaitingOn { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBlocking))]
    public partial string BlockingText { get; private set; } = "";

    public bool HasBlocking => BlockingText.Length > 0;

    private void LoadDependencies()
    {
        var tasks = services.Projects.LinkTasks(Task.ProjectId);
        WaitingOn.Clear();
        foreach (var blocker in TaskDependencies.BlockedBy(Task, tasks))
            WaitingOn.Add(new DependencyRow(blocker, TaskDependencies.Named(blocker, Task, page.ProjectName), this));
        var blocking = TaskDependencies.Blocking(Task, tasks);
        BlockingText = blocking.Count == 0 ? "" : "Holding up: " + string.Join(", ", blocking.Select(t => TaskDependencies.Named(t, Task, page.ProjectName)));
    }

    /// <summary>What is typed to find a task to wait on.</summary>
    [ObservableProperty] public partial string DependencyWords { get; set; } = "";

    /// <summary>The tasks it could wait on that fit what's typed, this project's first; the first of many.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NoDependencyChoices))]
    public partial IReadOnlyList<DependencyChoice> DependencyChoices { get; private set; } = [];

    public bool NoDependencyChoices => DependencyChoices.Count == 0;

    private const int ChoicesShown = 40;

    partial void OnDependencyWordsChanged(string value) => FindDependencies();

    /// <summary>Fills the choices: as the list opens, and with each letter typed.</summary>
    public void FindDependencies()
    {
        var projects = services.Projects.Projects();
        // Projects still running, and this one whatever it is.
        IReadOnlyList<Project> live = [.. ProjectRules.Listed(projects, showDone: false), .. projects.Where(p => p.Id == Task.ProjectId)];
        DependencyChoices = [.. TaskDependencies.Choices(Task, services.Projects.LinkTasks(Task.ProjectId), [.. live.DistinctBy(p => p.Id)], DependencyWords).Take(ChoicesShown)
            .Select(t => new DependencyChoice(t.Id, t.Title, t.ProjectId == Task.ProjectId ? "" : page.ProjectName(t.ProjectId) ?? ""))];
    }

    public void AddDependency(string blockerId)
    {
        var (saved, problems) = page.Ours(() => services.Projects.AddDependency(Task.Id, blockerId));
        Problem = saved is null ? string.Join(" ", problems) : "";
        AfterDependencies();
    }

    internal void RemoveDependency(DependencyRow row)
    {
        page.Ours(() => services.Projects.RemoveDependency(Task.Id, row.Task.Id));
        AfterDependencies();
    }

    internal void OpenTask(string id) => page.OpenTaskById(id);

    private void AfterDependencies()
    {
        if (services.Projects.GetTask(Task.Id) is { } fresh)
            Task = fresh;
        LoadDependencies();
        page.Refresh();
    }
}

/// <summary>A task the open one could wait on: its name, and its project when that is another one.</summary>
public sealed record DependencyChoice(string Id, string Title, string Project)
{
    public bool HasProject => Project.Length > 0;
}

/// <summary>A task the open one is waiting on: its name with its project when that is another one (click to open it), whether it's done, and a cross to take it off.</summary>
public sealed partial class DependencyRow(ProjectTask task, string name, TaskDetail detail) : ObservableObject
{
    public ProjectTask Task { get; } = task;
    public string Title => name;
    public bool Done => Task.Done;
    public bool Open => !Task.Done;

    [RelayCommand]
    private void Remove() => detail.RemoveDependency(this);

    [RelayCommand]
    internal void Show() => detail.OpenTask(Task.Id);
}
