using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Webignite.Core.Calendar;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Views;

public partial class PlannerView : UserControl
{
    private static readonly DataFormat<string> WeekDrag = DataFormat.CreateInProcessFormat<string>("webignite-week-item");
    private PointerPressedEventArgs? pressed;
    private Point pressedAt;
    private AgendaItemViewModel? dragging;

    public PlannerView()
    {
        InitializeComponent();
        AgendaChipMenus.Listen(this, () => Week is { } week ? week.Refresh : null);
        AddHandler(DragDrop.DragOverEvent, DraggedOver);
        AddHandler(DragDrop.DropEvent, Dropped);
        // Whole weekday names while a day is wide enough for WEDNESDAY, short ones (WED) when it isn't.
        WeekBand.SizeChanged += (_, e) => WeekBand.Classes.Set("narrow", e.NewSize.Width / 7 < 118);
    }

    private PlannerViewModel? Week => DataContext as PlannerViewModel;

    // Dragging something to another day, or to a time in a day's hours.
    private void ChipPressed(object? sender, PointerPressedEventArgs e)
    {
        pressed = null;
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;
        dragging = (sender as Control)?.DataContext switch
        {
            AgendaItemViewModel item => item,
            TimedItem timed => timed.Item,
            _ => null,
        };
        // A double-click opens what it is about: the task, the invoice or quote, or the diary at that day.
        if (e.ClickCount == 2 && dragging is not null && Week is { } week)
        {
            e.Handled = true;
            var open = dragging;
            dragging = null;
            week.Open(open.Item);
            return;
        }
        if (dragging is null || dragging.IsQuote || dragging.IsInvoice)
            return;
        pressed = e;
        pressedAt = e.GetPosition(this);
    }

    private void ChipMoved(object? sender, PointerEventArgs e) => Drag(e).Forget("Moving something in the week");

    private async Task Drag(PointerEventArgs e)
    {
        if (pressed is not { } start || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;
        var moved = e.GetPosition(this) - pressedAt;
        if (Math.Abs(moved.X) < 6 && Math.Abs(moved.Y) < 6)
            return;
        pressed = null;
        var data = new DataTransfer();
        data.Add(DataTransferItem.Create(WeekDrag, "item"));
        await DragDrop.DoDragDropAsync(start, data, DragDropEffects.Move);
        dragging = null;
    }

    private static Border? Target(DragEventArgs e) =>
        (e.Source as Visual)?.GetSelfAndVisualAncestors().OfType<Border>().FirstOrDefault(b => b.Classes.Contains("weekday") || b.Classes.Contains("weekhours"));

    private void DraggedOver(object? sender, DragEventArgs e)
    {
        e.DragEffects = e.DataTransfer.Contains(WeekDrag) && Target(e) is not null ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    private void Dropped(object? sender, DragEventArgs e)
    {
        if (!e.DataTransfer.Contains(WeekDrag) || dragging is not { } item || Target(e) is not { DataContext: PlannerDayViewModel day } target || Week is not { } week)
            return;
        e.Handled = true;
        // On a day's hours, at the time under the pointer; on its name, the same time on that day.
        TimeOnly? at = target.Classes.Contains("weekhours") ? DayHours.TimeAt(e.GetPosition(target).Y, week.FirstHour, PlannerViewModel.HourHeight) : null;
        week.Move(item.Item, day.Date, at);
        dragging = null;
    }

    // A day's add line: Enter adds the task on that day, Esc or leaving it empty closes it.
    private void AddKey(object? sender, KeyEventArgs e)
    {
        if ((sender as Control)?.DataContext is not PlannerDayViewModel day)
            return;
        if (e.Key == Key.Enter)
        {
            day.AddCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            day.NewTask = "";
            day.IsAdding = false;
            e.Handled = true;
        }
    }

    private void AddLost(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is PlannerDayViewModel { NewTask.Length: 0 } day)
            day.IsAdding = false;
    }
}
