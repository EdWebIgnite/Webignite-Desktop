using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Projects;

namespace Webignite.Desktop.ViewModels;

// My tasks: both-tick to-dos waiting on someone to check them (BothTick in Core).
public partial class ProjectsViewModel
{
    /// <summary>To check: both-tick to-dos waiting on me to confirm, above everything else in My tasks.</summary>
    private void ListToCheck(string me, TeamSettings team)
    {
        var toCheck = BothTick.ToCheck(services.Projects.AllTasks(Everyday.Id), me);
        if (toCheck.Count == 0)
            return;
        MyRows.Add(new MyGroupRow("To check", toCheck.Count, false));
        foreach (var task in toCheck)
            MyRows.Add(new BothTickRow(task, BothTick.Line(task, me, team.NameOf), canCheck: true, this));
    }

    /// <summary>Waiting for … to check: both-tick to-dos I ticked, under the usual groups.</summary>
    private void ListWaitingOnCheck(string me, TeamSettings team)
    {
        var all = services.Projects.AllTasks(Everyday.Id);
        foreach (var waiting in BothTick.WaitingOnCheck(all, me).GroupBy(t => t.CheckBy!))
        {
            MyRows.Add(new MyGroupRow($"Waiting for {team.NameOf(waiting.Key)} to check", waiting.Count(), false));
            foreach (var task in waiting)
                MyRows.Add(new BothTickRow(task, BothTick.Line(task, me, team.NameOf), canCheck: false, this));
        }
    }

    /// <summary>The checker confirms it's done: finished for both. Undo opens it for checking again.</summary>
    internal void ConfirmBothTick(ProjectTask task)
    {
        if (Ours(() => services.Projects.ChangeTask(task.Id, BothTick.Confirm)).Saved is null)
            return;
        services.OfferUndo($"Confirmed {task.Title}", () => services.Projects.ChangeTask(task.Id, t => t with { Checked = false }));
        ShowMyTasks();
    }

    /// <summary>The checker says it isn't done: back to its maker, with why, and their reminders start again.</summary>
    internal void SendBackBothTick(ProjectTask task, string why)
    {
        if (Ours(() => services.Projects.ChangeTask(task.Id, t => BothTick.SendBack(t, why))).Saved is null)
            return;
        services.OfferUndo($"Sent back {task.Title}", () => services.Projects.ChangeTask(task.Id, t => t with { Done = true, SentBack = null }));
        ShowMyTasks();
    }
}

/// <summary>A both-tick to-do under To check (Confirm, or Not done yet with why) or Waiting for … to check.</summary>
public sealed partial class BothTickRow(ProjectTask task, string line, bool canCheck, ProjectsViewModel page) : ObservableObject
{
    public ProjectTask Task { get; } = task;
    public string Title => Task.Title;
    public string Line { get; } = line;
    public bool CanCheck { get; } = canCheck;

    /// <summary>Not done yet was clicked: the box for why shows, with Send back.</summary>
    [ObservableProperty] public partial bool IsSendingBack { get; set; }

    [ObservableProperty] public partial string Why { get; set; } = "";

    [RelayCommand]
    private void Confirm() => page.ConfirmBothTick(Task);

    [RelayCommand]
    private void NotDone() => IsSendingBack = true;

    [RelayCommand]
    private void SendBack() => page.SendBackBothTick(Task, Why);

    [RelayCommand]
    private void CancelSendBack()
    {
        IsSendingBack = false;
        Why = "";
    }

    [RelayCommand]
    private void Open() => page.OpenTaskById(Task.Id);
}
