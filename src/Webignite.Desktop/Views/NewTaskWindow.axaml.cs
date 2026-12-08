using Avalonia.Controls;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Views;

/// <summary>The New task panel in a small box over the window it was asked from, closed once it's added or cancelled.</summary>
public partial class NewTaskWindow : Window
{
    /// <summary>For the designer only.</summary>
    public NewTaskWindow() => InitializeComponent();

    public NewTaskWindow(NewTaskPart part)
    {
        InitializeComponent();
        Part = part;
        Panel.DataContext = part;
        part.Finished += Close;
    }

    public NewTaskPart? Part { get; }
}
