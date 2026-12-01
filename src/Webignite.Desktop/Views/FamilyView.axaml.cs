using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Webignite.Desktop.Files;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Views;

/// <summary>Family: reminders, the next eight weeks, and adding dates.</summary>
public partial class FamilyView : UserControl
{
    public FamilyView() => InitializeComponent();

    // A reminder's or a date's right-click menu: the family diary, the gift, Remove.
    private void RowMenu(object? sender, ContextRequestedEventArgs e)
    {
        var lines = (sender as Control)?.DataContext switch
        {
            FamilyOccasionRow row => row.Menu(),
            FamilyReminderRow row => row.Menu(),
            _ => null,
        };
        if (lines is not null)
            e.Handled = Menus.Show(sender as Control, lines);
    }

    private void ImportFile(object? sender, RoutedEventArgs e)
    {
        if (DataContext is FamilyViewModel family)
            Pick(family).Forget("Importing term dates", tell: true);
    }

    private async Task Pick(FamilyViewModel family)
    {
        foreach (var path in await Picker.Files(this, "Pick the school's calendar (.ics)", ["*.ics"], kindName: "Calendars"))
            family.ImportFile(path);
    }
}
