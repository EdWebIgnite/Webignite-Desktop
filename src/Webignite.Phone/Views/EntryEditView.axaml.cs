using Avalonia.Controls;

namespace Webignite.Phone.Views;

public partial class EntryEditView : UserControl
{
    public EntryEditView()
    {
        InitializeComponent();
        // A new one starts with the keyboard up, in its name.
        AttachedToVisualTree += (_, _) =>
        {
            if (string.IsNullOrEmpty(NameBox.Text))
                NameBox.Focus();
        };
    }
}
