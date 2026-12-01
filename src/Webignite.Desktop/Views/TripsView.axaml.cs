using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Webignite.Desktop.Files;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Views;

/// <summary>The travel planner: trips, their days and legs, gaps, and the travel document.</summary>
public partial class TripsView : UserControl
{
    public TripsView() => InitializeComponent();

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is TripsViewModel trips)
            trips.Copy = async (text, secret) =>
            {
                if (TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard)
                    return;
                if (secret)
                    await SecretClipboard.CopyAsync(clipboard, text);
                else
                    await Avalonia.Input.Platform.ClipboardExtensions.SetTextAsync(clipboard, text);
            };
    }

    // Copy to booking: a menu of the traveller's details, made as it opens.
    private void CopyToBooking(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is TravellerRow row)
            Menus.Show(sender as Control, row.CopyMenu());
    }

    // A trip's right-click menu in the list: Open, Remove the trip.
    private void TripMenu(object? sender, ContextRequestedEventArgs e)
    {
        if ((sender as Control)?.DataContext is TripRow row)
            e.Handled = Menus.Show(sender as Control, row.Menu());
    }

    // A leg's right-click menu: into the diary, its booking file, Remove.
    private void LegMenu(object? sender, ContextRequestedEventArgs e)
    {
        if ((sender as Control)?.DataContext is LegRow leg && DataContext is TripsViewModel trips)
            e.Handled = Menus.Show(sender as Control, trips.LegMenu(leg.Leg));
    }

    private void SaveDocument(object? sender, RoutedEventArgs e)
    {
        if (DataContext is TripsViewModel trips)
            Save(trips).Forget("Making the travel document", tell: true);
    }

    private async Task Save(TripsViewModel trips)
    {
        if (await Picker.Save(this, "Save the travel document", trips.DocumentName, ["*.pdf"]) is { } path && trips.MakeDocument() is { } pdf)
        {
            await File.WriteAllBytesAsync(path, pdf);
            trips.Message = $"Saved {Path.GetFileName(path)}.";
        }
    }

    private void AddFile(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is LegRow leg && DataContext is TripsViewModel trips)
            Pick(trips, leg).Forget("Keeping a file with the trip", tell: true);
    }

    private async Task Pick(TripsViewModel trips, LegRow leg)
    {
        var picked = await Picker.Files(this, "Pick the e-ticket or confirmation", null, kindName: "Files");
        foreach (var path in picked)
            trips.AddFile(leg.Leg, path);
    }
}
