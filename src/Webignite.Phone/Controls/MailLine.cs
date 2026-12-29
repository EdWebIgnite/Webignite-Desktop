using System.ComponentModel;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Webignite.Core.Clients;
using Webignite.Phone.ViewModels;

namespace Webignite.Phone.Controls;

/// <summary>
/// One mail in the list, drawn as a single piece: a circle with the sender's initials, who it's from, a paperclip,
/// a flag when flagged, when, the subject with a blue dot when unread, the mailbox or folder, and a line of the mail. Built from text blocks and panels each row was some
/// twenty-five controls, which is what made the list stutter; this is one, whose words are laid out once and kept.
/// </summary>
public sealed class MailLine : Control
{
    public static readonly StyledProperty<MailRow?> RowProperty = AvaloniaProperty.Register<MailLine, MailRow?>(nameof(Row));
    public static readonly StyledProperty<IBrush?> FillProperty = AvaloniaProperty.Register<MailLine, IBrush?>(nameof(Fill));
    public static readonly StyledProperty<IBrush?> PressedFillProperty = AvaloniaProperty.Register<MailLine, IBrush?>(nameof(PressedFill));
    public static readonly StyledProperty<IBrush?> InkProperty = AvaloniaProperty.Register<MailLine, IBrush?>(nameof(Ink));
    public static readonly StyledProperty<IBrush?> MutedProperty = AvaloniaProperty.Register<MailLine, IBrush?>(nameof(Muted));
    public static readonly StyledProperty<IBrush?> DotProperty = AvaloniaProperty.Register<MailLine, IBrush?>(nameof(Dot));
    public static readonly StyledProperty<IBrush?> LineProperty = AvaloniaProperty.Register<MailLine, IBrush?>(nameof(Line));
    public static readonly StyledProperty<IBrush?> InitialsProperty = AvaloniaProperty.Register<MailLine, IBrush?>(nameof(Initials));
    // The circle's colour, by the name Monogram gives it.
    public static readonly StyledProperty<IBrush?> BlueProperty = AvaloniaProperty.Register<MailLine, IBrush?>(nameof(Blue));
    public static readonly StyledProperty<IBrush?> PurpleProperty = AvaloniaProperty.Register<MailLine, IBrush?>(nameof(Purple));
    public static readonly StyledProperty<IBrush?> OrangeProperty = AvaloniaProperty.Register<MailLine, IBrush?>(nameof(Orange));
    public static readonly StyledProperty<IBrush?> TealProperty = AvaloniaProperty.Register<MailLine, IBrush?>(nameof(Teal));
    public static readonly StyledProperty<IBrush?> PinkProperty = AvaloniaProperty.Register<MailLine, IBrush?>(nameof(Pink));
    public static readonly StyledProperty<IBrush?> GreyProperty = AvaloniaProperty.Register<MailLine, IBrush?>(nameof(Grey));
    /// <summary>Behind a picked mail, and its circle with a tick.</summary>
    public static readonly StyledProperty<IBrush?> PickedFillProperty = AvaloniaProperty.Register<MailLine, IBrush?>(nameof(PickedFill));
    public static readonly StyledProperty<IBrush?> PickedCircleProperty = AvaloniaProperty.Register<MailLine, IBrush?>(nameof(PickedCircle));
    public static readonly StyledProperty<Geometry?> TickIconProperty = AvaloniaProperty.Register<MailLine, Geometry?>(nameof(TickIcon));
    public static readonly StyledProperty<Geometry?> FlagIconProperty = AvaloniaProperty.Register<MailLine, Geometry?>(nameof(FlagIcon));
    public static readonly StyledProperty<Geometry?> ClipIconProperty = AvaloniaProperty.Register<MailLine, Geometry?>(nameof(ClipIcon));
    public static readonly StyledProperty<bool> IsPressedProperty = AvaloniaProperty.Register<MailLine, bool>(nameof(IsPressed));
    public static readonly StyledProperty<double> BigProperty = AvaloniaProperty.Register<MailLine, double>(nameof(Big), 17);
    public static readonly StyledProperty<double> NormalProperty = AvaloniaProperty.Register<MailLine, double>(nameof(Normal), 15);
    public static readonly StyledProperty<double> SmallProperty = AvaloniaProperty.Register<MailLine, double>(nameof(Small), 13);

    private const double Edge = 16, Circle = 42, Left = Edge + Circle + 12, Right = 16, Above = 12, Gap = 2, ClipSize = 14.4, DotSize = 9;

    private Words? words;

    static MailLine()
    {
        AffectsRender<MailLine>(FillProperty, PressedFillProperty, DotProperty, LineProperty, ClipIconProperty, IsPressedProperty,
            PickedFillProperty, PickedCircleProperty, TickIconProperty, FlagIconProperty, BlueProperty, PurpleProperty, OrangeProperty, TealProperty, PinkProperty, GreyProperty);
        AffectsMeasure<MailLine>(BigProperty, NormalProperty, SmallProperty);
        // The words carry their own ink, so another look lays them out again.
        foreach (var property in (AvaloniaProperty[])[InkProperty, MutedProperty, InitialsProperty, BigProperty, NormalProperty, SmallProperty])
            property.Changed.AddClassHandler<MailLine>((line, _) => line.Forget());
        RowProperty.Changed.AddClassHandler<MailLine>((line, e) => line.Turned(e.OldValue as MailRow, e.NewValue as MailRow));
    }

    public MailRow? Row { get => GetValue(RowProperty); set => SetValue(RowProperty, value); }
    public IBrush? Fill { get => GetValue(FillProperty); set => SetValue(FillProperty, value); }
    public IBrush? PressedFill { get => GetValue(PressedFillProperty); set => SetValue(PressedFillProperty, value); }
    public IBrush? Ink { get => GetValue(InkProperty); set => SetValue(InkProperty, value); }
    public IBrush? Muted { get => GetValue(MutedProperty); set => SetValue(MutedProperty, value); }
    public IBrush? Dot { get => GetValue(DotProperty); set => SetValue(DotProperty, value); }
    public IBrush? Line { get => GetValue(LineProperty); set => SetValue(LineProperty, value); }
    public IBrush? Initials { get => GetValue(InitialsProperty); set => SetValue(InitialsProperty, value); }
    public IBrush? Blue { get => GetValue(BlueProperty); set => SetValue(BlueProperty, value); }
    public IBrush? Purple { get => GetValue(PurpleProperty); set => SetValue(PurpleProperty, value); }
    public IBrush? Orange { get => GetValue(OrangeProperty); set => SetValue(OrangeProperty, value); }
    public IBrush? Teal { get => GetValue(TealProperty); set => SetValue(TealProperty, value); }
    public IBrush? Pink { get => GetValue(PinkProperty); set => SetValue(PinkProperty, value); }
    public IBrush? Grey { get => GetValue(GreyProperty); set => SetValue(GreyProperty, value); }
    public IBrush? PickedFill { get => GetValue(PickedFillProperty); set => SetValue(PickedFillProperty, value); }
    public IBrush? PickedCircle { get => GetValue(PickedCircleProperty); set => SetValue(PickedCircleProperty, value); }
    public Geometry? TickIcon { get => GetValue(TickIconProperty); set => SetValue(TickIconProperty, value); }
    public Geometry? FlagIcon { get => GetValue(FlagIconProperty); set => SetValue(FlagIconProperty, value); }
    public Geometry? ClipIcon { get => GetValue(ClipIconProperty); set => SetValue(ClipIconProperty, value); }
    public bool IsPressed { get => GetValue(IsPressedProperty); set => SetValue(IsPressedProperty, value); }
    public double Big { get => GetValue(BigProperty); set => SetValue(BigProperty, value); }
    public double Normal { get => GetValue(NormalProperty); set => SetValue(NormalProperty, value); }
    public double Small { get => GetValue(SmallProperty); set => SetValue(SmallProperty, value); }

    /// <summary>The words of the row at one width.</summary>
    private sealed class Words
    {
        public required double Width { get; init; }
        public required TextLayout From { get; init; }
        public TextLayout? Count { get; init; }
        public required TextLayout When { get; init; }
        public required TextLayout Letters { get; init; }
        public required string Colour { get; init; }
        public required TextLayout Subject { get; init; }
        public TextLayout? Folder { get; init; }
        public TextLayout? Preview { get; init; }

        public double Height => Math.Max(Above + Circle + Above + 1, Lines);

        private double Lines => Above + Math.Max(From.Height, When.Height) + Gap + Subject.Height
            + (Folder is { } folder ? Gap + folder.Height : 0) + (Preview is { } preview ? Gap + preview.Height : 0) + Above + 1;

        public void Free()
        {
            From.Dispose();
            Count?.Dispose();
            When.Dispose();
            Letters.Dispose();
            Subject.Dispose();
            Folder?.Dispose();
            Preview?.Dispose();
        }
    }

    private void Turned(MailRow? was, MailRow? now)
    {
        if (was is not null)
            was.PropertyChanged -= Changed;
        if (now is not null && VisualRoot is not null)
            now.PropertyChanged += Changed;
        Forget();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (Row is not { } row)
            return;
        row.PropertyChanged -= Changed;
        row.PropertyChanged += Changed;
        Forget();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (Row is { } row)
            row.PropertyChanged -= Changed;
        words?.Free();
        words = null;
    }

    private void Changed(object? sender, PropertyChangedEventArgs e) => Forget();

    private void Forget()
    {
        words?.Free();
        words = null;
        InvalidateMeasure();
        InvalidateVisual();
    }

    private Words? Lay(double width)
    {
        if (words is { } kept && Math.Abs(kept.Width - width) < 0.5)
            return kept;
        words?.Free();
        words = null;
        if (Row is not { } row || width <= Left + Right)
            return null;
        var font = GetValue(TextElement.FontFamilyProperty);
        var (plain, strong) = (new Typeface(font), new Typeface(font, weight: FontWeight.SemiBold));
        var room = width - Left - Right;
        TextLayout Text(string text, Typeface face, double size, IBrush? ink, double wide) =>
            new(text, face, size, ink, textWrapping: TextWrapping.NoWrap,
                textTrimming: TextTrimming.CharacterEllipsis, maxWidth: Math.Max(1, wide), maxLines: 1);
        var when = Text(row.When, plain, Small, Muted, room);
        var beside = when.WidthIncludingTrailingWhitespace + 6 + (row.HasAttachments ? ClipSize + 8 : 0) + (row.Flagged ? ClipSize + 8 : 0);
        var count = row.IsConversation ? Text(row.Count, plain, Small, Muted, room) : null;
        if (count is not null)
            beside += count.WidthIncludingTrailingWhitespace + 6;
        AutomationProperties.SetName(this, string.Join(", ", new[] { row.IsPicked ? "Picked" : null, row.Unread ? "Unread" : null, row.Flagged ? "Flagged" : null, row.From, row.IsConversation ? row.Count + " mails" : null, row.Subject, row.When, row.Preview }.OfType<string>()));
        return words = new Words
        {
            Width = width,
            Count = count,
            When = when,
            Letters = Text(Monogram.Initials(row.From), strong, Normal, Initials, Circle),
            Colour = Monogram.Colour(row.From),
            From = Text(row.From, row.Unread ? strong : plain, Big, Ink, room - beside),
            Subject = Text(row.Subject, row.Unread ? strong : plain, Normal, Ink, row.Unread ? room - DotSize - 10 : room),
            Folder = row.FolderName is { } folder ? Text(folder, strong, Small, Muted, room) : null,
            Preview = row.Preview.Length > 0 ? Text(Start(row.Preview), plain, Small, Muted, room) : null,
        };
    }

    // A line holds far less than this; laying out words nobody sees is most of what a long preview costs.
    private static string Start(string preview) => preview.Length <= 120 ? preview : preview[..120] + "…";

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsFinite(availableSize.Width) ? availableSize.Width : 400;
        return new Size(width, Lay(width)?.Height ?? 0);
    }

    public override void Render(DrawingContext context)
    {
        var bounds = new Rect(Bounds.Size);
        var picked = Row?.IsPicked == true;
        if ((picked ? PickedFill : IsPressed ? PressedFill : Fill) is { } fill)
            context.FillRectangle(fill, bounds);
        if (Line is { } line)
            context.FillRectangle(line, new Rect(Left, bounds.Height - 1, Math.Max(0, bounds.Width - Left), 1));
        if (Lay(bounds.Width) is not { } laid || Row is not { } row)
            return;
        var middle = new Point(Edge + Circle / 2, Above + Circle / 2);
        var badge = laid.Colour switch { "blue" => Blue, "purple" => Purple, "orange" => Orange, "teal" => Teal, "pink" => Pink, _ => Grey };
        context.DrawEllipse(picked ? PickedCircle : badge, null, middle, Circle / 2, Circle / 2);
        if (!picked)
            laid.Letters.Draw(context, new Point(middle.X - laid.Letters.WidthIncludingTrailingWhitespace / 2, middle.Y - laid.Letters.Height / 2));
        else if (TickIcon is { } tick)
            using (context.PushTransform(Matrix.CreateTranslation(middle.X - 12, middle.Y - 12)))
                context.DrawGeometry(null, new Pen(Initials, 2.2, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), tick);
        var y = Above;
        var first = Math.Max(laid.From.Height, laid.When.Height);
        laid.From.Draw(context, new Point(Left, y));
        laid.Count?.Draw(context, new Point(Left + laid.From.WidthIncludingTrailingWhitespace + 6, y + laid.From.Baseline - laid.Count.Baseline));
        var x = bounds.Width - Right - laid.When.WidthIncludingTrailingWhitespace;
        laid.When.Draw(context, new Point(x, y + (first - laid.When.Height) / 2));
        void Mark(Geometry? mark, IBrush? ink)
        {
            if (mark is null)
                return;
            x -= ClipSize + 6;
            using (context.PushTransform(Matrix.CreateScale(0.6, 0.6) * Matrix.CreateTranslation(x, y + (first - ClipSize) / 2)))
                context.DrawGeometry(null, new Pen(ink, 2, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), mark);
        }
        if (row.HasAttachments)
            Mark(ClipIcon, Muted);
        if (row.Flagged)
            Mark(FlagIcon, Orange);
        y += first + Gap;
        laid.Subject.Draw(context, new Point(Left, y));
        if (row.Unread && Dot is { } dot)
            context.DrawEllipse(dot, null, new Point(bounds.Width - Right - DotSize / 2, y + laid.Subject.Height / 2), DotSize / 2, DotSize / 2);
        y += laid.Subject.Height;
        if (laid.Folder is { } folder)
        {
            folder.Draw(context, new Point(Left, y + Gap));
            y += Gap + folder.Height;
        }
        laid.Preview?.Draw(context, new Point(Left, y + Gap));
    }
}
