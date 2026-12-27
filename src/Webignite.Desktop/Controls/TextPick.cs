using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.VisualTree;
using Webignite.Core.Writing;
using TextBlock = Avalonia.Controls.TextBlock;

namespace Webignite.Desktop.Controls;

/// <summary>
/// Picking and copying the words on a page with the mouse, everywhere in the app: drag over them, double-click a word
/// or click three times for all of it, then Ctrl+C or a right-click. Pages ask for nothing: any TextBlock can be
/// picked, except the words of menus, buttons, tabs, tick boxes and lists to choose from.
///
/// In a row that opens something when clicked (the clients, the quotes, a figure) a click still opens it; only a drag
/// over its words picks them. Where a drag already moves the row itself (mail in the list, tasks, files), it still
/// does: such a place says so with <see cref="OffProperty"/>.
///
/// The words are marked by one see-through control laid over the text while something is picked, so the thousands of
/// texts in the app stay plain TextBlocks and cost nothing extra.
/// </summary>
public static class TextPick
{
    private const double Threshold = 4;

    // Buttons that are a line of a list or a figure with words of its own, not an option with a caption.
    private static readonly string[] RowButtons = ["row", "trow", "sharerow", "figurecard", "tile", "foldhead", "meeting", "minday"];

    // Lists that show results to read. In all others the lines are a menu, or things that can be dragged.
    private static readonly string[] ReadingLists = ["rows", "crawl"];

    /// <summary>Set on a place whose words can't be picked: one where a drag moves something, or part of a menu.</summary>
    public static readonly AttachedProperty<bool> OffProperty = AvaloniaProperty.RegisterAttached<Control, bool>("Off", typeof(TextPick));

    public static bool GetOff(Control control) => control.GetValue(OffProperty);
    public static void SetOff(Control control, bool value) => control.SetValue(OffProperty, value);

    private static bool watching;
    private static TextBlock? pressed;
    private static Point pressedAt;
    private static PickedText? current;
    private static readonly ClickRun Clicks = new();

    /// <summary>The words picked now, or empty.</summary>
    public static string Picked => current?.Words ?? "";

    /// <summary>Starts watching the mouse and the copy keys. Called once, when the app starts.</summary>
    public static void Watch()
    {
        if (watching)
            return;
        watching = true;
        InputElement.PointerPressedEvent.AddClassHandler<TopLevel>(Pressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        InputElement.PointerMovedEvent.AddClassHandler<TextBlock>(Moved, RoutingStrategies.Bubble, handledEventsToo: true);
        InputElement.PointerReleasedEvent.AddClassHandler<TopLevel>((_, _) => pressed = null, RoutingStrategies.Tunnel, handledEventsToo: true);
        InputElement.PointerEnteredEvent.AddClassHandler<TextBlock>(Entered, RoutingStrategies.Direct);
        InputElement.KeyDownEvent.AddClassHandler<TopLevel>(KeyDown, RoutingStrategies.Tunnel);
        Control.ContextRequestedEvent.AddClassHandler<TextBlock>(MenuOnPicked, RoutingStrategies.Bubble);
        Control.ContextRequestedEvent.AddClassHandler<TopLevel>(MenuOnText, RoutingStrategies.Bubble);
    }

    /// <summary>Whether a text's words can be picked, and whether it is in a row that a click opens.</summary>
    public static (bool Can, bool InRow) Look(TextBlock text)
    {
        if (text is SelectableTextBlock or AccessText)
            return (false, false);
        var inRow = false;
        foreach (var part in text.GetSelfAndVisualAncestors())
        {
            if (part is Control control && GetOff(control))
                return (false, false);
            switch (part)
            {
                case Button button when RowButtons.Any(button.Classes.Contains):
                    inRow = true;
                    break;
                case Button or SplitButton or MenuItem or TabItem or ComboBox or ComboBoxItem or TextBox or ToolTip or Thumb or RichTextEditor:
                    return (false, false);
                case ListBoxItem item:
                    if (item.FindAncestorOfType<ListBox>() is not { } list || !ReadingLists.Any(list.Classes.Contains))
                        return (false, false);
                    inRow = true;
                    break;
            }
        }
        return (true, inRow);
    }

    /// <summary>All of a text as it reads, also when it is made of parts or cut short with dots.</summary>
    public static string WordsOf(TextBlock text) => (text.Inlines is { Count: > 0 } parts ? parts.Text : text.Text) ?? "";

    private static void Pressed(TopLevel window, PointerPressedEventArgs e)
    {
        pressed = null;
        var point = e.GetCurrentPoint(window);
        var text = (e.Source as Visual)?.FindAncestorOfType<TextBlock>(includeSelf: true);
        // A right-click on what is picked is for its menu; any other press lets it go.
        if (point.Properties.IsRightButtonPressed && text is not null && ReferenceEquals(text, current?.Text))
            return;
        Clear();
        // Touch scrolls the page.
        if (!point.Properties.IsLeftButtonPressed || e.Pointer.Type == PointerType.Touch || text is null || WordsOf(text).Length == 0)
            return;
        var (can, inRow) = Look(text);
        if (!can)
            return;
        pressed = text;
        pressedAt = e.GetPosition(text);
        var clicks = Clicks.Count(text, e);
        if (inRow || clicks < 2)
            return;
        // Whoever listens for a double click on the page still gets it; nothing is held back here.
        if (Begin(text, pressedAt, clicks == 2 ? Step.Words : Step.All) is { } picked)
            e.Pointer.Capture(picked);
    }

    private static void Moved(TextBlock text, PointerEventArgs e)
    {
        if (!ReferenceEquals(text, pressed))
            return;
        // Something else took the mouse: a window's heading being moved, a card being sized.
        if (!ReferenceEquals(e.Pointer.Captured, text) || !e.GetCurrentPoint(text).Properties.IsLeftButtonPressed)
        {
            pressed = null;
            return;
        }
        var at = e.GetPosition(text);
        if (Math.Abs(at.X - pressedAt.X) < Threshold && Math.Abs(at.Y - pressedAt.Y) < Threshold)
            return;
        pressed = null;
        if (Begin(text, pressedAt, Step.Letters) is not { } picked)
            return;
        // Taking the mouse tells the row underneath to let go of its press, so it doesn't open.
        e.Pointer.Capture(picked);
        picked.Reach(at);
        e.Handled = true;
    }

    private static PickedText? Begin(TextBlock text, Point at, Step step)
    {
        Clear();
        if (AdornerLayer.GetAdornerLayer(text) is not { } layer)
            return null;
        // Words picked in a box made for it are let go, so there is one picked text at a time.
        if (TopLevel.GetTopLevel(text)?.FocusManager?.GetFocusedElement() is SelectableTextBlock other)
            other.ClearSelection();
        current = new PickedText(text, layer, at, step);
        return current;
    }

    /// <summary>Picks all of a text's words, as three clicks do.</summary>
    public static void PickAll(TextBlock text) => Begin(text, default, Step.All);

    /// <summary>Lets go of what is picked.</summary>
    public static void Clear()
    {
        var was = current;
        current = null;
        was?.Dispose();
    }

    private static void KeyDown(TopLevel window, KeyEventArgs e)
    {
        if (current is not { } picked || !ReferenceEquals(TopLevel.GetTopLevel(picked.Text), window))
            return;
        if ((e.Key == Key.C && e.KeyModifiers == Here.MainKey) || (e.Key == Key.Insert && e.KeyModifiers == KeyModifiers.Control))
        {
            if (picked.Words.Length == 0)
                return;
            e.Handled = true;
            CopyAsync(picked.Text, picked.Words).Forget("Copying text", tell: true);
        }
        // Any other key is the person going on with something else.
        else if (e.Key is not (Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin))
            Clear();
    }

    private static void MenuOnPicked(TextBlock text, ContextRequestedEventArgs e)
    {
        if (e.Handled || !ReferenceEquals(text, current?.Text) || Picked is not { Length: > 0 } words)
            return;
        e.Handled = Menus.Show(text, [CopyLine("Copy", text, words)]);
    }

    // Nothing on the way up had a menu of its own for the text.
    private static void MenuOnText(TopLevel window, ContextRequestedEventArgs e)
    {
        if (e.Handled || (e.Source as Visual)?.FindAncestorOfType<TextBlock>(includeSelf: true) is not { } text || !Look(text).Can)
            return;
        var words = WordsOf(text);
        if (words.Trim().Length > 0)
            e.Handled = Menus.Show(text, [CopyLine("Copy this text", text, words)]);
    }

    private static MenuLine CopyLine(string header, TextBlock text, string words) =>
        new(header, () => CopyAsync(text, words).Forget("Copying text", tell: true)) { Shortcut = header == "Copy" ? "Ctrl+C" : null };

    private static async Task CopyAsync(TextBlock text, string words)
    {
        if (TopLevel.GetTopLevel(text)?.Clipboard is { } clipboard && !await ClipboardText.SetTextAsync(clipboard, words))
            App.Services?.ShowNote?.Invoke("Not copied", "Windows' clipboard is being used by another program. Try again in a moment.", null);
    }

    // The mouse shows the bar for picking text, where nothing around it shows a hand or another sign of its own.
    private static void Entered(TextBlock text, PointerEventArgs e)
    {
        if (e.Pointer.Type == PointerType.Touch || text.IsSet(InputElement.CursorProperty) || Look(text) is not (true, false)
            || text.GetVisualAncestors().OfType<InputElement>().Any(a => a.Cursor is not null && a is not TopLevel))
            return;
        text.SetCurrentValue(InputElement.CursorProperty, Bar);
        text.PointerExited += Left;
    }

    private static void Left(object? sender, PointerEventArgs e)
    {
        if (sender is not TextBlock text)
            return;
        text.PointerExited -= Left;
        text.ClearValue(InputElement.CursorProperty);
    }

    internal static Cursor Bar { get; } = new(StandardCursorType.Ibeam);

    internal enum Step
    {
        Letters,
        Words,
        All,
    }

    /// <summary>
    /// The picked words of one text: which they are, and the mark over them. It lies over the text in the window's
    /// adorner layer, takes the mouse while the person drags, and goes when the text does.
    /// </summary>
    private sealed class PickedText : Control, IDisposable
    {
        private readonly AdornerLayer layer;
        private readonly string all;
        private readonly Step step;
        private readonly (int Start, int End) from;
        private int start;
        private int end;

        public PickedText(TextBlock text, AdornerLayer layer, Point at, Step step)
        {
            Text = text;
            this.layer = layer;
            this.step = step;
            all = WordsOf(text);
            Cursor = Bar;
            // Only the mouse it has taken reaches it; everything else goes to what is underneath.
            IsHitTestVisible = false;
            from = step switch
            {
                Step.All => (0, all.Length),
                Step.Words => WordPick.At(all, PlaceAt(at)),
                _ => (PlaceAt(at), PlaceAt(at)),
            };
            (start, end) = from;
            AdornerLayer.SetAdornedElement(this, text);
            AdornerLayer.SetIsClipEnabled(this, true);
            layer.Children.Add(this);
            text.PropertyChanged += TextChanged;
            text.DetachedFromVisualTree += TextGone;
        }

        public TextBlock Text { get; }

        public string Words => all[Math.Clamp(start, 0, all.Length)..Math.Clamp(end, 0, all.Length)].Replace("\uFFFC", "", StringComparison.Ordinal);

        /// <summary>Picks from where it began to a point in the text.</summary>
        public void Reach(Point at)
        {
            if (step == Step.All)
                return;
            var place = PlaceAt(at);
            var to = step == Step.Words ? WordPick.At(all, place) : (Start: place, End: place);
            (start, end) = (Math.Min(from.Start, to.Start), Math.Max(from.End, to.End));
            InvalidateVisual();
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            if (ReferenceEquals(e.Pointer.Captured, this))
                Reach(e.GetPosition(Text));
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            base.OnPointerReleased(e);
            e.Pointer.Capture(null);
            if (Words.Length == 0)
                Clear();
        }

        private void TextChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
        {
            // Other words now, or not on screen any more: what was picked is gone.
            if (e.Property == TextBlock.TextProperty || e.Property == TextBlock.InlinesProperty || (e.Property == IsVisibleProperty && !Text.IsVisible))
                Gone();
            else
                InvalidateVisual();
        }

        private void TextGone(object? sender, VisualTreeAttachmentEventArgs e) => Gone();

        private void Gone()
        {
            if (ReferenceEquals(current, this))
                Clear();
        }

        public void Dispose()
        {
            Text.PropertyChanged -= TextChanged;
            Text.DetachedFromVisualTree -= TextGone;
            layer.Children.Remove(this);
        }

        // Where the text is drawn inside its box, worked out as TextBlock does it.
        private Point Origin()
        {
            var layout = Text.TextLayout;
            var top = Text.Padding.Top;
            if (Text.Bounds.Height < layout.Height)
                top += Text.VerticalAlignment switch
                {
                    Avalonia.Layout.VerticalAlignment.Center => (Text.Bounds.Height - layout.Height) / 2,
                    Avalonia.Layout.VerticalAlignment.Bottom => Text.Bounds.Height - layout.Height,
                    _ => 0,
                };
            return new Point(Text.Padding.Left, top);
        }

        private int PlaceAt(Point at)
        {
            var layout = Text.TextLayout;
            var point = at - Origin();
            // On the dots of a text cut short, or past them: the words that didn't fit count as reached.
            var y = 0.0;
            foreach (var line in layout.TextLines)
            {
                y += line.Height;
                if (point.Y >= y && !ReferenceEquals(line, layout.TextLines[^1]))
                    continue;
                if (line.HasCollapsed && point.X >= line.Start + line.WidthIncludingTrailingWhitespace - Dots(line) / 2)
                    return all.Length;
                break;
            }
            return Math.Clamp(layout.HitTestPoint(point).TextPosition, 0, all.Length);
        }

        private static double Dots(TextLine line) => line.TextRuns.Count > 0 && line.TextRuns[^1] is DrawableTextRun last ? last.Size.Width : 0;

        // The mark, and the picked words drawn again on it in the colour that reads on it.
        public override void Render(DrawingContext context)
        {
            if (end <= start || this.FindResource("Selection") is not IBrush mark || this.FindResource("OnSelection") is not IBrush ink)
                return;
            var layout = Text.TextLayout;
            using var moved = context.PushTransform(Matrix.CreateTranslation(Origin()));
            var y = 0.0;
            foreach (var line in layout.TextLines)
            {
                var first = line.FirstTextSourceIndex;
                var last = first + line.Length;
                if (end > first && start < last)
                {
                    var left = start <= first ? line.Start : line.GetDistanceFromCharacterHit(new CharacterHit(start));
                    var right = end >= last || (line.HasCollapsed && end >= all.Length) ? line.Start + line.WidthIncludingTrailingWhitespace
                        : line.GetDistanceFromCharacterHit(new CharacterHit(end));
                    var box = new Rect(new Point(Math.Min(left, right), y), new Point(Math.Max(left, right), y + line.Height));
                    if (box.Width > 0)
                    {
                        context.FillRectangle(mark, box);
                        using (context.PushClip(box))
                            Draw(context, line, new Point(line.Start, y), ink);
                    }
                }
                y += line.Height;
            }
        }

        private static void Draw(DrawingContext context, TextLine line, Point at, IBrush ink)
        {
            var x = at.X;
            foreach (var run in line.TextRuns)
            {
                if (run is not DrawableTextRun drawn)
                    continue;
                var place = new Point(x, at.Y + line.Baseline - drawn.Baseline);
                if (drawn is ShapedTextRun { GlyphRun: { } glyphs })
                {
                    using (context.PushTransform(Matrix.CreateTranslation(place)))
                        context.DrawGlyphRun(ink, glyphs);
                }
                x += drawn.Size.Width;
            }
        }
    }
}
