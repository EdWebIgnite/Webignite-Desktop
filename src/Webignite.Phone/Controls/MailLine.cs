using System.ComponentModel;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Webignite.Phone.ViewModels;

namespace Webignite.Phone.Controls;

/// <summary>
/// One mail in the list, drawn as a single piece: a blue dot when unread, who it's from, a paperclip, when, the
/// subject, the mailbox or folder, and two lines of the mail. Built from text blocks and panels each row was some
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
    public static readonly StyledProperty<Geometry?> ClipIconProperty = AvaloniaProperty.Register<MailLine, Geometry?>(nameof(ClipIcon));
    public static readonly StyledProperty<bool> IsPressedProperty = AvaloniaProperty.Register<MailLine, bool>(nameof(IsPressed));
    public static readonly StyledProperty<double> BigProperty = AvaloniaProperty.Register<MailLine, double>(nameof(Big), 17);
    public static readonly StyledProperty<double> NormalProperty = AvaloniaProperty.Register<MailLine, double>(nameof(Normal), 15);
    public static readonly StyledProperty<double> SmallProperty = AvaloniaProperty.Register<MailLine, double>(nameof(Small), 13);

    private const double Left = 22, Right = 16, Above = 12, Gap = 2, ClipSize = 14.4;

    private Words? words;

    static MailLine()
    {
        AffectsRender<MailLine>(FillProperty, PressedFillProperty, DotProperty, LineProperty, ClipIconProperty, IsPressedProperty);
        AffectsMeasure<MailLine>(BigProperty, NormalProperty, SmallProperty);
        // The words carry their own ink, so another look lays them out again.
        foreach (var property in (AvaloniaProperty[])[InkProperty, MutedProperty, BigProperty, NormalProperty, SmallProperty])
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
        public required TextLayout When { get; init; }
        public required TextLayout Subject { get; init; }
        public TextLayout? Folder { get; init; }
        public TextLayout? Preview { get; init; }

        public double Height => Above + Math.Max(From.Height, When.Height) + Gap + Subject.Height
            + (Folder is { } folder ? Gap + folder.Height : 0) + (Preview is { } preview ? Gap + preview.Height : 0) + Above + 1;

        public void Free()
        {
            From.Dispose();
            When.Dispose();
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
        TextLayout Text(string text, Typeface face, double size, IBrush? ink, double wide, int lines = 1) =>
            new(text, face, size, ink, textWrapping: lines > 1 ? TextWrapping.Wrap : TextWrapping.NoWrap,
                textTrimming: TextTrimming.CharacterEllipsis, maxWidth: Math.Max(1, wide), maxLines: lines);
        var when = Text(row.When, plain, Small, Muted, room);
        var beside = when.WidthIncludingTrailingWhitespace + 6 + (row.HasAttachments ? ClipSize + 8 : 0);
        AutomationProperties.SetName(this, string.Join(", ", new[] { row.Unread ? "Unread" : null, row.From, row.Subject, row.When, row.Preview }.OfType<string>()));
        return words = new Words
        {
            Width = width,
            When = when,
            From = Text(row.From, row.Unread ? strong : plain, Big, Ink, room - beside),
            Subject = Text(row.Subject, row.Unread ? strong : plain, Normal, Ink, room),
            Folder = row.FolderName is { } folder ? Text(folder, strong, Small, Muted, room) : null,
            Preview = row.Preview.Length > 0 ? Text(Start(row.Preview), plain, Small, Muted, room, lines: 2) : null,
        };
    }

    // Two lines hold far less than this; laying out words nobody sees is most of what a long preview costs.
    private static string Start(string preview) => preview.Length <= 200 ? preview : preview[..200] + "…";

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsFinite(availableSize.Width) ? availableSize.Width : 400;
        return new Size(width, Lay(width)?.Height ?? 0);
    }

    public override void Render(DrawingContext context)
    {
        var bounds = new Rect(Bounds.Size);
        if ((IsPressed ? PressedFill : Fill) is { } fill)
            context.FillRectangle(fill, bounds);
        if (Line is { } line)
            context.FillRectangle(line, new Rect(0, bounds.Height - 1, bounds.Width, 1));
        if (Lay(bounds.Width) is not { } laid || Row is not { } row)
            return;
        var y = Above;
        var first = Math.Max(laid.From.Height, laid.When.Height);
        laid.From.Draw(context, new Point(Left, y));
        var x = bounds.Width - Right - laid.When.WidthIncludingTrailingWhitespace;
        laid.When.Draw(context, new Point(x, y + (first - laid.When.Height) / 2));
        if (row.HasAttachments && ClipIcon is { } clip)
            using (context.PushTransform(Matrix.CreateScale(0.6, 0.6) * Matrix.CreateTranslation(x - ClipSize - 6, y + (first - ClipSize) / 2)))
                context.DrawGeometry(null, new Pen(Muted, 1.5, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), clip);
        if (row.Unread && Dot is { } dot)
            context.DrawEllipse(dot, null, new Point(Left / 2, y + first / 2), 4, 4);
        y += first + Gap;
        laid.Subject.Draw(context, new Point(Left, y));
        y += laid.Subject.Height;
        if (laid.Folder is { } folder)
        {
            folder.Draw(context, new Point(Left, y + Gap));
            y += Gap + folder.Height;
        }
        laid.Preview?.Draw(context, new Point(Left, y + Gap));
    }
}
