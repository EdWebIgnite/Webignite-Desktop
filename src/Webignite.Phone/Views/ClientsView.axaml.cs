using Avalonia.Controls;

namespace Webignite.Phone.Views;

public partial class ClientsView : UserControl
{
    public ClientsView()
    {
        InitializeComponent();
        BusinessPull.Wire(Pull, () => DataContext);
    }
}
