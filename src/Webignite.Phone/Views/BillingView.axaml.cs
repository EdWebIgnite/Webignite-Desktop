using Avalonia.Controls;

namespace Webignite.Phone.Views;

public partial class BillingView : UserControl
{
    public BillingView()
    {
        InitializeComponent();
        BusinessPull.Wire(Pull, () => DataContext);
    }
}
