using Avalonia.Controls;

namespace Webignite.Desktop.Views;

public partial class DomainFreeView : UserControl
{
    public DomainFreeView()
    {
        InitializeComponent();
        // Ready to type as the window opens.
        AttachedToVisualTree += (_, _) => Wanted.Focus();
    }
}
