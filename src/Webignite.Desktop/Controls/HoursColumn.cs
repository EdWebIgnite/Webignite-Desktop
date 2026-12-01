using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Webignite.Desktop.Controls;

/// <summary>
/// One day's hours in the week: a line at each hour, and each timed item placed by its start and end, side by side
/// with whatever it overlaps (its lane out of the lanes its group needs, from <c>DayHours.Place</c>).
/// </summary>
public sealed class HoursColumn : Panel
{
    public static readonly StyledProperty<int> FirstHourProperty = AvaloniaProperty.Register<HoursColumn, int>(nameof(FirstHour), 8);
    public static readonly StyledProperty<int> LastHourProperty = AvaloniaProperty.Register<HoursColumn, int>(nameof(LastHour), 18);
    public static readonly StyledProperty<double> HourHeightProperty = AvaloniaProperty.Register<HoursColumn, double>(nameof(HourHeight), 44);
    public static readonly StyledProperty<IBrush?> LineProperty = AvaloniaProperty.Register<HoursColumn, IBrush?>(nameof(Line));

    public static readonly AttachedProperty<double> StartProperty = AvaloniaProperty.RegisterAttached<HoursColumn, Control, double>("Start");
    public static readonly AttachedProperty<double> EndProperty = AvaloniaProperty.RegisterAttached<HoursColumn, Control, double>("End");
    public static readonly AttachedProperty<int> LaneProperty = AvaloniaProperty.RegisterAttached<HoursColumn, Control, int>("Lane");
    public static readonly AttachedProperty<int> LanesProperty = AvaloniaProperty.RegisterAttached<HoursColumn, Control, int>("Lanes", 1);

    static HoursColumn()
    {
        AffectsMeasure<HoursColumn>(FirstHourProperty, LastHourProperty, HourHeightProperty);
        AffectsRender<HoursColumn>(LineProperty);
        AffectsParentArrange<HoursColumn>(StartProperty, EndProperty, LaneProperty, LanesProperty);
    }

    public int FirstHour { get => GetValue(FirstHourProperty); set => SetValue(FirstHourProperty, value); }
    public int LastHour { get => GetValue(LastHourProperty); set => SetValue(LastHourProperty, value); }
    public double HourHeight { get => GetValue(HourHeightProperty); set => SetValue(HourHeightProperty, value); }
    public IBrush? Line { get => GetValue(LineProperty); set => SetValue(LineProperty, value); }

    /// <summary>Minutes after midnight the item starts and ends.</summary>
    public static double GetStart(Control c) => c.GetValue(StartProperty);
    public static void SetStart(Control c, double v) => c.SetValue(StartProperty, v);
    public static double GetEnd(Control c) => c.GetValue(EndProperty);
    public static void SetEnd(Control c, double v) => c.SetValue(EndProperty, v);
    public static int GetLane(Control c) => c.GetValue(LaneProperty);
    public static void SetLane(Control c, int v) => c.SetValue(LaneProperty, v);
    public static int GetLanes(Control c) => c.GetValue(LanesProperty);
    public static void SetLanes(Control c, int v) => c.SetValue(LanesProperty, v);

    private double Y(double minutes) => (minutes / 60 - FirstHour) * HourHeight;

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? 140 : availableSize.Width;
        foreach (var child in Children)
        {
            // Measured as it is placed: as wide as its lane, as tall as its time.
            var item = Item(child);
            var lanes = Math.Max(1, GetLanes(item));
            child.Measure(new Size(width / lanes, Math.Max(18, Y(GetEnd(item)) - Y(GetStart(item)))));
        }
        return new Size(width, Math.Max(0, LastHour - FirstHour) * HourHeight);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        foreach (var child in Children)
        {
            var item = Item(child);
            var lanes = Math.Max(1, GetLanes(item));
            var laneWidth = finalSize.Width / lanes;
            var top = Math.Max(0, Y(GetStart(item)));
            var height = Math.Max(18, Y(GetEnd(item)) - top);
            child.Arrange(new Rect(GetLane(item) * laneWidth, top, Math.Max(0, laneWidth - 2), height));
        }
        return finalSize;
    }

    // In an ItemsControl the attached values are set on each item's container by a style (PlannerView.axaml).
    private static Control Item(Control child) => child;
}

/// <summary>The hour lines behind a day's hours: one at each hour from the first to the last.</summary>
public sealed class HourLines : Control
{
    public static readonly StyledProperty<int> FirstHourProperty = HoursColumn.FirstHourProperty.AddOwner<HourLines>();
    public static readonly StyledProperty<int> LastHourProperty = HoursColumn.LastHourProperty.AddOwner<HourLines>();
    public static readonly StyledProperty<double> HourHeightProperty = HoursColumn.HourHeightProperty.AddOwner<HourLines>();
    public static readonly StyledProperty<IBrush?> LineProperty = HoursColumn.LineProperty.AddOwner<HourLines>();

    static HourLines() => AffectsRender<HourLines>(FirstHourProperty, LastHourProperty, HourHeightProperty, LineProperty);

    public int FirstHour { get => GetValue(FirstHourProperty); set => SetValue(FirstHourProperty, value); }
    public int LastHour { get => GetValue(LastHourProperty); set => SetValue(LastHourProperty, value); }
    public double HourHeight { get => GetValue(HourHeightProperty); set => SetValue(HourHeightProperty, value); }
    public IBrush? Line { get => GetValue(LineProperty); set => SetValue(LineProperty, value); }

    public override void Render(DrawingContext context)
    {
        if (Line is not { } brush)
            return;
        var pen = new Pen(brush, 1);
        for (var hour = FirstHour; hour <= LastHour; hour++)
        {
            var y = Math.Round((hour - FirstHour) * HourHeight) + 0.5;
            context.DrawLine(pen, new Point(0, y), new Point(Bounds.Width, y));
        }
    }
}
