using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Webignite.Desktop.ViewModels;

using Webignite.Desktop.Files;

namespace Webignite.Desktop.Views;

public partial class MarkupView : UserControl
{
    // The window the Ctrl+V and Ctrl+Z handler went on. Asking for the window again when the page is taken
    // off screen finds nothing, which left the handler, and the whole page, held by the window for good.
    private TopLevel? keysOn;

    public MarkupView()
    {
        InitializeComponent();
        SnipButton.IsVisible = OperatingSystem.IsWindows();
        RecordButton.IsVisible = OperatingSystem.IsWindows();
        Canvas.MarkDrawn = mark => Markup?.Add(mark);
        Canvas.TextAsked = AskForText;
        DragDrop.SetAllowDrop(Canvas, true);
        Canvas.AddHandler(DragDrop.DragOverEvent, (_, e) => e.DragEffects = e.DataTransfer.Contains(DataFormat.File) ? DragDropEffects.Copy : DragDropEffects.None);
        Canvas.AddHandler(DragDrop.DropEvent, Dropped);
    }

    private MarkupViewModel? Markup => DataContext as MarkupViewModel;

    // The colour picker for any colour, made each time it opens: drag on it to try a colour, let go to keep it; a
    // code typed in; Pastel for the soft versions; and the recent colours to pick again.
    private void OpenPicker(object? sender, RoutedEventArgs e)
    {
        if (Markup is not { } markup || sender is not Control button)
            return;
        var picker = PenPicker(markup);
        var flyout = new Flyout { Placement = PlacementMode.BottomEdgeAlignedRight, Content = picker };
        flyout.Closed += (_, _) =>
        {
            flyout.Content = null;
            if (pickerOpen == flyout)
                pickerOpen = null;
        };
        pickerOpen = flyout;
        flyout.ShowAt(button);
    }

    /// <summary>The colour picker for the pen, as it opens. Public for the screenshot tool, which can't draw pop-ups.</summary>
    public static Controls.SimpleColourPicker PenPicker(MarkupViewModel markup)
    {
        static IReadOnlyList<Avalonia.Media.Color> Recent(MarkupViewModel markup) => [.. markup.Recent.Select(r => Controls.MarkupCanvas.ColourOf(r.Colour))];
        var picker = new Controls.SimpleColourPicker
        {
            ShowAlpha = false, ShowPastel = true, Pastel = markup.Pastel, Colour = Controls.MarkupCanvas.ColourOf(markup.Pen), Recent = Recent(markup),
        };
        picker.Picked += (colour, keep) =>
        {
            markup.UsePen(new Webignite.Core.Tools.Rgb(colour.R, colour.G, colour.B), keep);
            if (keep)
                picker.Recent = Recent(markup);
        };
        picker.PropertyChanged += (_, change) =>
        {
            if (change.Property == Controls.SimpleColourPicker.PastelProperty)
                markup.Pastel = picker.Pastel;
        };
        return picker;
    }

    private Flyout? pickerOpen;

    /// <summary>Closes the colour picker if it is open: for the screenshot tool.</summary>
    public void ClosePicker() => pickerOpen?.Hide();

    protected override void OnAttachedToVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Markup?.LoadClients();
        keysOn = TopLevel.GetTopLevel(this);
        keysOn?.AddHandler(KeyDownEvent, Keys, RoutingStrategies.Tunnel);
    }

    protected override void OnDetachedFromVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
    {
        keysOn?.RemoveHandler(KeyDownEvent, Keys);
        keysOn = null;
        base.OnDetachedFromVisualTree(e);
    }

    // Ctrl+V pastes a screenshot, unless the cursor is in a text box. Ctrl+Z undoes the last mark.
    private void Keys(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers != Here.MainKey || TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is { } focused && KeysAreFor(focused))
            return;
        if (e.Key == Key.V)
        {
            PasteImage(null, new RoutedEventArgs());
            e.Handled = true;
        }
        else if (e.Key == Key.Z && Markup?.UndoCommand.CanExecute(null) == true)
        {
            Markup.UndoCommand.Execute(null);
            e.Handled = true;
        }
    }

    // Somebody else's keys: a box being typed in, or a page beside this one (a mail being written, Files).
    private bool KeysAreFor(IInputElement focused)
    {
        if (focused is TextBox)
            return true;
        if (focused is not Avalonia.Visual at || this.IsVisualAncestorOf(at))
            return false;
        return at.FindAncestorOfType<Controls.RichTextEditor>(includeSelf: true) is not null
            || at.GetSelfAndVisualAncestors().TakeWhile(v => !v.IsVisualAncestorOf(this))
                .Any(v => v is UserControl { DataContext: IHoldsWork or IRefreshable or IHasPanes });
    }

    private void PasteImage(object? sender, RoutedEventArgs e) => PasteImageAsync(sender, e).Forget("Pasting the picture", tell: true);

    private async Task PasteImageAsync(object? sender, RoutedEventArgs e)
    {
        if (Markup is not { } markup || TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard)
            return;
        if (await clipboard.TryGetBitmapAsync() is { } bitmap)
            markup.Show(bitmap);
        else
            markup.Say("There's no picture to paste. Press Win+Shift+S, drag over the site, then Paste.", problem: true);
    }

    // Windows: the screen freezes; drag over the part wanted, click a window, or press Enter for all of it.
    private void TakeScreenshot(object? sender, RoutedEventArgs e) => App.Services?.Go.Screenshot(hideApp: true);

    // A client picked from either list. One-way, as a list being taken down clears its pick, which would
    // otherwise wipe the client chosen.
    private void ClientPicked(object? sender, SelectionChangedEventArgs e)
    {
        if (Markup is { } markup && (sender as ComboBox)?.SelectedItem is Webignite.Core.Clients.Client client)
            markup.Client = client;
    }

    private void RecordScreen(object? sender, RoutedEventArgs e) => App.Services?.Go.Record(hideApp: true);

    private void SaveRecordingAs(object? sender, RoutedEventArgs e) => SaveRecordingAsAsync().Forget("Saving the recording", tell: true);

    private async Task SaveRecordingAsAsync()
    {
        if (Markup?.Recording is not { } recording)
            return;
        if (await Picker.Save(this, "Save the recording", Webignite.Core.Tools.Recordings.FileName(Markup.Client?.Name, DateTime.Now), ["*.mp4"], "MP4 video", Markup.SaveFolder()) is { } path)
            await recording.SaveTo(path);
    }

    private void OpenImage(object? sender, RoutedEventArgs e) => OpenImageAsync(sender, e).Forget("Opening the picture", tell: true);

    private async Task OpenImageAsync(object? sender, RoutedEventArgs e)
    {
        if (Markup is null)
            return;
        if ((await Picker.Files(this, "Open a screenshot", ["*.png", "*.jpg", "*.jpeg", "*.webp", "*.bmp", "*.gif"], kindName: "Images")).FirstOrDefault() is { } path)
            Load(path);
    }

    private void Dropped(object? sender, DragEventArgs e)
    {
        if (e.DataTransfer.TryGetFiles()?.FirstOrDefault()?.TryGetLocalPath() is { } path)
            Load(path);
    }

    private void Load(string path)
    {
        try
        {
            Markup?.Show(UprightPicture.Read(path));
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or InvalidOperationException or UnauthorizedAccessException)
        {
            Markup?.Say("Couldn't open that as a picture.", problem: true);
        }
    }

    private void SavePng(object? sender, RoutedEventArgs e) => SavePngAsync(sender, e).Forget("Saving the picture", tell: true);

    private async Task SavePngAsync(object? sender, RoutedEventArgs e)
    {
        if (Markup is not { } markup || markup.Png() is not { } png)
            return;
        if (await Picker.Save(this, "Save the marked-up picture", markup.FileName, ["*.png"], "PNG image", markup.SaveFolder()) is not { } path)
            return;
        await File.WriteAllBytesAsync(path, png);
        markup.SavedAs(path);
    }

    // The Text tool: a box where the picture was clicked; the words go on the picture at that spot.
    private Webignite.Core.Tools.MarkPoint textAt;

    private void AskForText(Webignite.Core.Tools.MarkPoint at, Avalonia.Point onCanvas)
    {
        // Words typed at the last spot and not finished with Enter go on the picture first.
        KeepText();
        textAt = at;
        TextEntry.Text = "";
        Avalonia.Controls.Canvas.SetLeft(TextEntry, Math.Min(onCanvas.X, Math.Max(0, Canvas.Bounds.Width - 220)));
        Avalonia.Controls.Canvas.SetTop(TextEntry, Math.Min(onCanvas.Y, Math.Max(0, Canvas.Bounds.Height - 40)));
        TextEntry.IsVisible = true;
        Dispatcher.UIThread.Post(() => TextEntry.Focus(), DispatcherPriority.Input);
    }

    private void TextEntryKeys(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            KeepText();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            TextEntry.IsVisible = false;
            e.Handled = true;
        }
    }

    private void TextEntryLost(object? sender, RoutedEventArgs e) => KeepText();

    private void KeepText()
    {
        if (!TextEntry.IsVisible)
            return;
        TextEntry.IsVisible = false;
        if (!string.IsNullOrWhiteSpace(TextEntry.Text))
            Markup?.AddText(textAt, TextEntry.Text);
    }
}
