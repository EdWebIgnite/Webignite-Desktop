using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Webignite.Core.Clients;
using Webignite.Core.Writing;
using Webignite.Desktop.Files;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Views;

/// <summary>Letters on the business's letterhead: the kept ones, the open one, and its pages beside it.</summary>
public partial class LettersView : UserControl
{
    // Narrower than this, the pages make way for the writing.
    private const double RoomForPages = 980;

    private bool showingFormat;

    public LettersView()
    {
        InitializeComponent();
        Editor.SelectionChanged += (_, _) => ShowFormat();
        ShowFormat();
    }

    private LettersToolViewModel? Letters => DataContext as LettersToolViewModel;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Editor.Spelling = App.Services?.Spelling;
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        var room = e.NewSize.Width >= RoomForPages;
        Columns.ColumnDefinitions[3].Width = new GridLength(room ? 16 : 0);
        Columns.ColumnDefinitions[4].Width = new GridLength(room ? 380 : 0);
        Columns.ColumnDefinitions[0].Width = new GridLength(e.NewSize.Width >= 640 ? 220 : 150);
    }

    private void StartPicked(object? sender, RoutedEventArgs e) => NewButton.Flyout?.Hide();

    private void LetterPicked(object? sender, SelectionChangedEventArgs e)
    {
        if (LetterList.SelectedItem is LetterRow row)
            Letters?.PickRow(row);
    }

    // One-way, as a list being taken down clears its pick.
    private void ClientChosen(object? sender, SelectionChangedEventArgs e)
    {
        if (ClientBox.SelectedItem is Client client)
            Letters?.ClientPicked(client);
    }

    private void ForgetClient(object? sender, RoutedEventArgs e) => Letters?.ClientPicked(null);

    private void SavePdf(object? sender, RoutedEventArgs e) => SavePdfAsync().Forget("Saving a letter as a PDF", tell: true);

    private async Task SavePdfAsync()
    {
        if (Letters is not { HasOpen: true } letters)
            return;
        var (name, folder) = letters.SaveAs();
        if (await Picker.Save(this, "Save the letter", name, ["*.pdf"], "PDF", folder) is { } path)
            await letters.SavePdfAsync(path);
    }

    private void PickPaper(object? sender, RoutedEventArgs e) => PickPaperAsync().Forget("Picking a letterhead", tell: true);

    private async Task PickPaperAsync()
    {
        if ((await Picker.Files(this, "Your letterhead", ["*.pdf", "*.png", "*.jpg", "*.jpeg"], kindName: "Pictures and PDFs")).FirstOrDefault() is { } path && Letters is { } letters)
            await letters.UsePaperAsync(path);
    }

    /// <summary>The bar shows what is on at the caret.</summary>
    private void ShowFormat()
    {
        showingFormat = true;
        var format = Editor.CurrentFormat;
        var paragraph = Editor.CurrentParagraph;
        BoldButton.Classes.Set("on", format.Bold);
        ItalicButton.Classes.Set("on", format.Italic);
        UnderlineButton.Classes.Set("on", format.Underline);
        BulletsButton.Classes.Set("on", paragraph?.List == ListKind.Bullet);
        NumbersButton.Classes.Set("on", paragraph?.List == ListKind.Number);
        StyleBox.SelectedIndex = paragraph?.Style is { } style and not BlockStyle.Code ? (int)style : 0;
        showingFormat = false;
    }

    private void Format(object? sender, RoutedEventArgs e)
    {
        switch ((sender as Control)?.Tag)
        {
            case "bold": Editor.ToggleBold(); break;
            case "italic": Editor.ToggleItalic(); break;
            case "underline": Editor.ToggleUnderline(); break;
            case "clear": Editor.ClearFormatting(); break;
            case "bullets": Editor.ToggleList(ListKind.Bullet); break;
            case "numbers": Editor.ToggleList(ListKind.Number); break;
            case "indent": Editor.Indent(1); break;
            case "outdent": Editor.Indent(-1); break;
        }
        ShowFormat();
    }

    private void StyleChosen(object? sender, SelectionChangedEventArgs e)
    {
        if (!showingFormat && StyleBox.SelectedItem is ComboBoxItem { Tag: string style } && Enum.TryParse<BlockStyle>(style, out var chosen))
            Editor.SetStyle(chosen);
    }

    private void InsertRule(object? sender, RoutedEventArgs e) => Editor.InsertRule();

    private void InsertTable(object? sender, RoutedEventArgs e)
    {
        switch ((sender as MenuItem)?.Tag)
        {
            case "row": Editor.AddTableRow(); break;
            case "column": Editor.AddTableColumn(); break;
            case string size when size.Split('x') is [var rows, var columns]:
                Editor.InsertTable(int.Parse(rows, CultureInfo.InvariantCulture), int.Parse(columns, CultureInfo.InvariantCulture));
                break;
        }
    }

    private void InsertPicture(object? sender, RoutedEventArgs e) => InsertPictureAsync().Forget("Putting a picture in the letter", tell: true);

    private async Task InsertPictureAsync()
    {
        if ((await Picker.Files(this, "Put a picture in the letter", ["*.png", "*.jpg", "*.jpeg", "*.gif"], kindName: "Pictures")).FirstOrDefault() is not { } path)
            return;
        var bytes = await File.ReadAllBytesAsync(path);
        if (ImageSize.Of(bytes) is { } size)
            Editor.InsertPicture(bytes, size.ContentType, size.Width, size.Height);
    }
}
