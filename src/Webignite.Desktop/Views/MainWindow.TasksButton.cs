using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Webignite.Core.Layout;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Views;

// The floating Tasks button can be dragged anywhere over the window; dropped near a side it goes against it as a tab.
// A press that doesn't move is a click and opens the drawer. Where it was dropped is kept (MainViewModel.TasksPlace).
public partial class MainWindow
{
    private Point? tasksPressedAt;
    private Thickness tasksStartedAt;
    private bool tasksDragging;

    private void WireTasksButton(MainViewModel main)
    {
        // Ahead of the button's own handling, so a drag can stop the click that would otherwise follow.
        TasksFloat.AddHandler(PointerPressedEvent, TasksPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        TasksFloat.AddHandler(PointerMovedEvent, TasksMoved, RoutingStrategies.Tunnel, handledEventsToo: true);
        TasksFloat.AddHandler(PointerReleasedEvent, TasksReleased, RoutingStrategies.Tunnel, handledEventsToo: true);
        TasksFloat.AddHandler(PointerCaptureLostEvent, (_, _) => EndTasksDrag(main), RoutingStrategies.Direct);
        if (TasksFloat.Parent is Control room)
            room.SizeChanged += (_, _) => PlaceTasksButton(main);
        PlaceTasksButton(main);
    }

    private Control? TasksRoom => TasksFloat.Parent as Control;

    private (double Width, double Height) TasksSize => (TasksFloat.Width, TasksFloat.Height);

    private void PlaceTasksButton(MainViewModel main)
    {
        if (TasksRoom is not { } room || tasksDragging)
            return;
        var place = main.TasksPlace;
        var (width, height) = TasksSize;
        var (left, top) = FloatPlacing.Position(place, room.Bounds.Width, room.Bounds.Height, width, height);
        TasksFloat.Margin = new Thickness(left, top, 0, 0);
        var edge = FloatPlacing.Edge(place);
        TasksFloat.Classes.Set("left", edge == FloatEdge.Left);
        TasksFloat.Classes.Set("open", edge == FloatEdge.None);
    }

    private void TasksPressed(object? sender, PointerPressedEventArgs e)
    {
        if (TasksRoom is not { } room || !e.GetCurrentPoint(TasksFloat).Properties.IsLeftButtonPressed)
            return;
        tasksPressedAt = e.GetPosition(room);
        tasksStartedAt = TasksFloat.Margin;
        tasksDragging = false;
    }

    private void TasksMoved(object? sender, PointerEventArgs e)
    {
        if (tasksPressedAt is not { } from || TasksRoom is not { } room)
            return;
        var at = e.GetPosition(room);
        var (dx, dy) = (at.X - from.X, at.Y - from.Y);
        if (!tasksDragging && !FloatPlacing.IsDrag(dx, dy))
            return;
        tasksDragging = true;
        var (width, height) = TasksSize;
        var left = Math.Clamp(tasksStartedAt.Left + dx, 0, Math.Max(0, room.Bounds.Width - width));
        var top = Math.Clamp(tasksStartedAt.Top + dy, 0, Math.Max(0, room.Bounds.Height - height));
        TasksFloat.Margin = new Thickness(left, top, 0, 0);
        TasksFloat.Classes.Set("left", false);
        TasksFloat.Classes.Set("open", true);
        e.Handled = true;
    }

    private void TasksReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!tasksDragging || DataContext is not MainViewModel main)
        {
            tasksPressedAt = null;
            return;
        }
        // A drag, not a click: the button doesn't see the release, and lets go of the pointer.
        e.Handled = true;
        e.Pointer.Capture(null);
        EndTasksDrag(main);
    }

    private void EndTasksDrag(MainViewModel main)
    {
        tasksPressedAt = null;
        if (!tasksDragging || TasksRoom is not { } room)
            return;
        tasksDragging = false;
        var (width, height) = TasksSize;
        main.MoveTasksButton(FloatPlacing.Dropped(TasksFloat.Margin.Left, TasksFloat.Margin.Top, room.Bounds.Width, room.Bounds.Height, width, height));
        PlaceTasksButton(main);
    }
}
