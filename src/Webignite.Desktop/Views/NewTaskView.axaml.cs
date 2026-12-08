using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Views;

/// <summary>The New task panel (<see cref="NewTaskPart"/>). Ctrl+Enter, or Enter in the title, adds it; Esc closes it.</summary>
public partial class NewTaskView : UserControl
{
    public NewTaskView()
    {
        InitializeComponent();
        AddHandler(KeyDownEvent, Keys, RoutingStrategies.Tunnel);
        AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            TitleBox.Focus();
            TitleBox.CaretIndex = TitleBox.Text?.Length ?? 0;
        });
    }

    private void Keys(object? sender, KeyEventArgs e)
    {
        if (DataContext is not NewTaskPart part)
            return;
        if (e.Key == Key.Escape && !PlaceBox.IsDropDownOpen)
        {
            part.Cancel();
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && (e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.Source == TitleBox))
        {
            part.Save();
            e.Handled = true;
        }
    }
}
