using Avalonia.Controls;

namespace Webignite.Phone.Views;

public partial class DocumentEditView : UserControl
{
    public DocumentEditView()
    {
        InitializeComponent();
        // A new one starts with the keyboard up, on who it's for.
        AttachedToVisualTree += (_, _) =>
        {
            if (string.IsNullOrEmpty(ClientBox.Text))
                ClientBox.Focus();
        };
    }
}
