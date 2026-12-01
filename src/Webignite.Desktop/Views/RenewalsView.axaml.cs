using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Webignite.Desktop.Files;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Views;

/// <summary>Renewals: the reminders due, everything further off, and the form to add or change one.</summary>
public partial class RenewalsView : UserControl
{
    public RenewalsView() => InitializeComponent();

    // A renewal's right-click menu: Renewed, a task, the diary, Change, its files, Remove.
    private void RowMenu(object? sender, ContextRequestedEventArgs e)
    {
        if ((sender as Control)?.DataContext is RenewalRow row)
            e.Handled = Menus.Show(sender as Control, row.Menu());
    }

    private void AddFile(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is RenewalRow row)
            Pick(row).Forget("Keeping a file with a renewal", tell: true);
    }

    private async Task Pick(RenewalRow row)
    {
        foreach (var path in await Picker.Files(this, "Pick the policy or certificate", null, kindName: "Files"))
            row.AddFile(path);
    }
}
