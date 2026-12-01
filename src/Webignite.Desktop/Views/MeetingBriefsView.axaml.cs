using Avalonia.Controls;
using Avalonia.Interactivity;
using Webignite.Desktop.Files;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Views;

/// <summary>Meeting briefs: the day's meetings, the brief for the one picked, its mail and its PDF.</summary>
public partial class MeetingBriefsView : UserControl
{
    public MeetingBriefsView() => InitializeComponent();

    private void SavePdf(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MeetingBriefsViewModel briefs)
            Save(briefs).Forget("Saving a meeting brief", tell: true);
    }

    private async Task Save(MeetingBriefsViewModel briefs)
    {
        if (await Picker.Save(this, "Save the brief", briefs.PdfName, ["*.pdf"]) is { } path && briefs.MakePdf() is { } pdf)
        {
            await File.WriteAllBytesAsync(path, pdf);
            briefs.Message = $"Saved {Path.GetFileName(path)}.";
        }
    }
}
