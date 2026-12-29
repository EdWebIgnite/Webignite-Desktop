using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Webignite.Core.Layout;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Views;

public partial class CalendarView : FullBleedView
{
    private const double LeastDay = 84;
    private const double DayTop = 35;
    private const double ItemHeight = 19;
    private const double NarrowDay = 118;

    public CalendarView()
    {
        InitializeComponent();
        AgendaChipMenus.Listen(this, () => DataContext is CalendarViewModel calendar ? calendar.Refresh : null);
        MonthScroller.SizeChanged += (_, _) =>
        {
            Fit();
            // Whole weekday names while a day is wide enough for WEDNESDAY, short ones (WED) when it isn't.
            WeekdayBand.Classes.Set("narrow", MonthScroller.Bounds.Width / 7 < NarrowDay);
        };
        Layout.SizeChanged += (_, _) => Narrow();
        // The day's button takes the pointer once pressed, so the drag is started from moves it has handled too.
        DayGrid.AddHandler(PointerMovedEvent, ChipMoved, Avalonia.Interactivity.RoutingStrategies.Bubble, handledEventsToo: true);
        // Let go without dragging, or pressed on something else: nothing is held any more.
        DayGrid.AddHandler(PointerPressedEvent, (_, _) => chipPressed = null, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        DayGrid.AddHandler(PointerReleasedEvent, (_, _) => chipPressed = null, Avalonia.Interactivity.RoutingStrategies.Tunnel | Avalonia.Interactivity.RoutingStrategies.Bubble, handledEventsToo: true);
        DayGrid.AddHandler(DragDrop.DragOverEvent, DraggedOver);
        DayGrid.AddHandler(DragDrop.DropEvent, Dropped);
    }

    // A meeting or task dragged from one day of the month to another.
    private static readonly DataFormat<string> MonthDrag = DataFormat.CreateInProcessFormat<string>("webignite-month-item");
    private PointerPressedEventArgs? chipPressed;
    private Point chipPressedAt;
    // What is being dragged, for whichever Calendar it is dropped on: two can be open side by side.
    private static AgendaItemViewModel? chipDragging;
    private AgendaItemViewModel? chipPicked;

    private void ChipPressed(object? sender, PointerPressedEventArgs e)
    {
        chipPressed = null;
        // A double-click opens what it is about: the task, the invoice or quote, or the diary at that day.
        if (e.ClickCount == 2 && (sender as Control)?.DataContext is AgendaItemViewModel open && DataContext is CalendarViewModel opening
            && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            e.Handled = true;
            opening.Open(open.Item);
            return;
        }
        if ((sender as Control)?.DataContext is not AgendaItemViewModel { IsQuote: false, IsInvoice: false } item || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;
        chipPicked = item;
        chipPressed = e;
        chipPressedAt = e.GetPosition(this);
    }

    private void ChipMoved(object? sender, PointerEventArgs e) => DragChip(e).Forget("Moving something in the month");

    private async Task DragChip(PointerEventArgs e)
    {
        if (chipPressed is not { } start || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;
        var moved = e.GetPosition(this) - chipPressedAt;
        if (Math.Abs(moved.X) < 6 && Math.Abs(moved.Y) < 6)
            return;
        chipPressed = null;
        var data = new DataTransfer();
        data.Add(DataTransferItem.Create(MonthDrag, "item"));
        chipDragging = chipPicked;
        try
        {
            await DragDrop.DoDragDropAsync(start, data, DragDropEffects.Move);
        }
        finally
        {
            chipDragging = null;
        }
    }

    private static DayCellViewModel? DayAt(DragEventArgs e) =>
        (e.Source as Visual)?.GetSelfAndVisualAncestors().OfType<Button>().FirstOrDefault(b => b.Classes.Contains("day"))?.DataContext as DayCellViewModel;

    private void DraggedOver(object? sender, DragEventArgs e)
    {
        e.DragEffects = e.DataTransfer.Contains(MonthDrag) && DayAt(e) is not null ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    private void Dropped(object? sender, DragEventArgs e)
    {
        if (!e.DataTransfer.Contains(MonthDrag) || chipDragging is not { } item || DayAt(e) is not { } day || DataContext is not CalendarViewModel calendar)
            return;
        e.Handled = true;
        if (day.Date != item.Item.Date)
            calendar.MoveTo(item.Item, day.Date);
        chipDragging = null;
    }

    private double? startHeight;
    private Point startPoint;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        Watch(DataContext as CalendarViewModel);
        Spread();
    }

    /// <summary>The card beside the day panel for the month; across the whole page for the week, the two weeks and the diary, filling its height.</summary>
    private void Spread()
    {
        if (DataContext is not CalendarViewModel calendar)
            return;
        Grid.SetColumnSpan(MonthArea, calendar.IsMonth ? 1 : 3);
        SetMonthHeight(calendar.IsMonth ? calendar.MonthHeight : null);
    }

    /// <summary>The month at a dragged height, or filling the window when there is none.</summary>
    private void SetMonthHeight(double? height)
    {
        MonthArea.RowDefinitions[0].Height = height is { } h ? new GridLength(h) : new GridLength(1, GridUnitType.Star);
        MonthArea.VerticalAlignment = height is null ? Avalonia.Layout.VerticalAlignment.Stretch : Avalonia.Layout.VerticalAlignment.Top;
    }

    // The handle under the month: drag to set its height, saved on letting go.
    private void GripPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || e.ClickCount > 1)
            return;
        startHeight = MonthArea.RowDefinitions[0].ActualHeight;
        startPoint = e.GetPosition(this);
        e.Pointer.Capture(sender as IInputElement);
        e.Handled = true;
    }

    private void GripMoved(object? sender, PointerEventArgs e)
    {
        if (startHeight is not { } start)
            return;
        SetMonthHeight(CalendarSizing.Month(start + e.GetPosition(this).Y - startPoint.Y, MonthRoom()));
    }

    private void GripReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (startHeight is null)
            return;
        startHeight = null;
        e.Pointer.Capture(null);
        (DataContext as CalendarViewModel)?.KeepMonthHeight(MonthArea.RowDefinitions[0].ActualHeight);
    }

    private void GripReset(object? sender, TappedEventArgs e)
    {
        SetMonthHeight(null);
        (DataContext as CalendarViewModel)?.KeepMonthHeight(null);
    }

    // The room the month can take: the page's own row, less the handle.
    private double MonthRoom() => Math.Max(0, Layout.RowDefinitions[1].ActualHeight - MonthArea.RowDefinitions[1].ActualHeight);

    // The divider between the month and the day panel: its new width is saved.
    private void SideDragged(object? sender, Avalonia.Input.VectorEventArgs e)
    {
        var width = CalendarSizing.Side(Layout.ColumnDefinitions[2].ActualWidth, Layout.Bounds.Width);
        Layout.ColumnDefinitions[2].Width = new GridLength(width);
        (DataContext as CalendarViewModel)?.KeepSideWidth(width);
    }

    private CalendarViewModel? watched;

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        Watch(null);
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Watch(DataContext as CalendarViewModel);
    }

    private void Watch(CalendarViewModel? calendar)
    {
        if (watched is not null)
            watched.PropertyChanged -= MonthChanged;
        watched = calendar;
        if (watched is not null)
            watched.PropertyChanged += MonthChanged;
    }

    // A new month can have five weeks or six, which changes the room a day has.
    private void MonthChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CalendarViewModel.MonthTitle))
            Fit();
        else if (e.PropertyName == nameof(CalendarViewModel.IsMonth))
            Spread();
    }

    /// <summary>Tells the month how many items a day has room for at this size.</summary>
    private void Fit()
    {
        if (DataContext is not CalendarViewModel { Weeks: > 0 } calendar || MonthScroller.Bounds.Height <= 0)
            return;
        var day = Math.Max(LeastDay, MonthScroller.Bounds.Height / calendar.Weeks);
        calendar.FitPerDay((int)Math.Floor((day - DayTop) / ItemHeight));
    }

    /// <summary>The day panel at the width it was dragged to; otherwise narrower on a small window, giving the month more room.</summary>
    private void Narrow()
    {
        var side = DataContext is CalendarViewModel { SideWidth: { } saved }
            ? CalendarSizing.Side(saved, Layout.Bounds.Width)
            : Layout.Bounds.Width < 1000 ? 240 : 300;
        if (Layout.ColumnDefinitions[2].Width.Value != side)
            Layout.ColumnDefinitions[2].Width = new GridLength(side);
    }
}
