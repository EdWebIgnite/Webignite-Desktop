using Webignite.Core.Calendar;

namespace Webignite.Desktop;

/// <summary>
/// The right-click menu on something in the calendar, the same in the month, the week, the planner and Overview's
/// Today: open it (<see cref="AgendaLinks"/>), join its meeting, move it to tomorrow (<see cref="AgendaMoves"/>),
/// make a to-do of a meeting, and remove a meeting or to-do. Each change offers Undo and tells the calendar pages.
/// </summary>
public static class AgendaMenu
{
    public static IReadOnlyList<MenuLine> For(AppServices services, AgendaItem item, Action refresh)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var tomorrow = today.AddDays(1);
        var calendarEvent = item.Kind == AgendaKind.Event ? services.Store.GetEvent(item.SourceId) : null;
        var lines = new List<MenuLine> { new("Open", () => AgendaLinks.Open(services, item)) };
        if (calendarEvent?.JoinLink is { } link && Uri.TryCreate(link, UriKind.Absolute, out var url) && url.Scheme == Uri.UriSchemeHttps)
            lines.Add(new("Join", () => AppServices.OpenInBrowser(url).Forget("Opening a meeting's link", tell: true)) { Tip = link });
        if (item.Kind is AgendaKind.Event or AgendaKind.Task or AgendaKind.ProjectTask && item.Date != tomorrow && !item.Done)
            lines.Add(new("Move to tomorrow", () =>
            {
                if (AgendaMoves.Move(services, item, tomorrow, null, refresh) is { } problem)
                    services.ShowNote?.Invoke("It can't move", problem, null);
                Changed(services, refresh);
            }));
        if (calendarEvent is not null)
        {
            lines.Add(new("Make a task…", () => MakeTask(services, calendarEvent)) { Tip = "Opens New task, due that day: you pick where it goes" });
            if (calendarEvent.Start is not null && !DayPlan.IsBlock(calendarEvent))
                lines.Add(new("Prepare a brief", () => services.Go.Brief(calendarEvent.Id)) { Tip = "Who's coming, their client, the last mails, what's open and owed, and the agenda" });
            if (calendarEvent.TaskId is { } taskId && services.Projects.GetTask(taskId) is { } blocked)
                lines.Add(new($"Open {blocked.Title}", () => services.Go.ProjectTask(taskId)) { Tip = "The task this time is set aside for" });
        }
        if (item.Kind == AgendaKind.ProjectTask && services.Projects.GetTask(item.SourceId) is { } task)
        {
            lines.Add(MenuLine.Separator);
            lines.AddRange(TaskMenus.For(services, task).Where(l => l.Header != "Put in the diary"));
        }
        if (calendarEvent is not null || item.Kind == AgendaKind.Task)
        {
            lines.Add(MenuLine.Separator);
            lines.Add(new("Remove", () => Remove(services, item, refresh)));
        }
        return lines;
    }

    private static void Changed(AppServices services, Action refresh)
    {
        refresh();
        services.AreasChanged?.Invoke(["calendar", "todos"]);
    }

    // The New task panel, from a diary entry: its day, its client, and where it goes shown before it's added.
    private static void MakeTask(AppServices services, CalendarEvent calendarEvent) =>
        services.Go.NewTask(Webignite.Core.Tasks.TaskStart.Of(CalendarEvents.ToTask(calendarEvent, DateTimeOffset.UtcNow),
            services.Clients.Find(calendarEvent.Customer)?.Id, $"From {calendarEvent.Title} in the diary"));

    /// <summary>Takes a meeting out of the diary, or a to-do off the list; Undo puts it back.</summary>
    public static void Remove(AppServices services, AgendaItem item, Action refresh)
    {
        if (item.Kind == AgendaKind.Event && services.Store.GetEvent(item.SourceId) is { GoogleId: not null } inGoogle)
        {
            services.ShowNote?.Invoke("Not taken out", AgendaMoves.InGoogle(inGoogle, "deleted"), null);
        }
        else if (item.Kind == AgendaKind.Event && services.Store.GetEvent(item.SourceId) is { } gone)
        {
            services.Store.DeleteEvent(gone.Id);
            Changed(services, refresh);
            services.OfferUndo($"Took {gone.Title} out of the diary", () =>
            {
                services.Store.SaveEvent(gone);
                Changed(services, refresh);
            });
        }
        else if (item.Kind == AgendaKind.Task && services.Store.ListTasks().FirstOrDefault(t => t.Id == item.SourceId) is { } todo)
        {
            services.Store.DeleteTask(todo.Id);
            Changed(services, refresh);
            services.OfferUndo($"Removed {todo.Title}", () =>
            {
                services.Store.SaveTask(todo);
                Changed(services, refresh);
            });
        }
    }
}

/// <summary>
/// Hears right-clicks on the calendar chips of a whole view at once, so the chips carry nothing of their own: the
/// chip under the pointer gives the item, and the view says how to show the change.
/// </summary>
public static class AgendaChipMenus
{
    public static void Listen(Avalonia.Controls.Control view, Func<Action?> refresh) =>
        view.AddHandler(Avalonia.Controls.Control.ContextRequestedEvent, (_, e) =>
        {
            if (e.Handled || App.Services is not { } services || refresh() is not { } shown
                || Avalonia.VisualTree.VisualExtensions.FindAncestorOfType<Controls.AgendaChip>(e.Source as Avalonia.Visual, includeSelf: true)?.DataContext is not { } context)
                return;
            var item = context switch
            {
                ViewModels.AgendaItemViewModel row => row.Item,
                ViewModels.TimedItem timed => timed.Item.Item,
                _ => null,
            };
            if (item is not null)
                e.Handled = Menus.Show(e.Source as Avalonia.Controls.Control, AgendaMenu.For(services, item, shown));
        });
}
