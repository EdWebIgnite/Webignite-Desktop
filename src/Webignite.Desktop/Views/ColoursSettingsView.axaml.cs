using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Webignite.Desktop.Views;

/// <summary>Settings, Colours (<see cref="ViewModels.SettingsColoursViewModel"/>).</summary>
public partial class ColoursSettingsView : UserControl
{
    public ColoursSettingsView() => InitializeComponent();

    // A colour's new name keeps on leaving its box, as on Enter.
    private void NameLost(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: ViewModels.MyColourRow row })
            row.KeepCommand.Execute(null);
    }
}
