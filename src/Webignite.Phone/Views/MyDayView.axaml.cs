using Avalonia.Controls;

namespace Webignite.Phone.Views;

public partial class MyDayView : UserControl
{
    public MyDayView()
    {
        InitializeComponent();
        BusinessPull.Wire(Pull, () => DataContext);
    }
}
