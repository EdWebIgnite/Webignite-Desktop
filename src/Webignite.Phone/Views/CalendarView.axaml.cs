using Avalonia.Controls;

namespace Webignite.Phone.Views;

public partial class CalendarView : UserControl
{
    public CalendarView()
    {
        InitializeComponent();
        BusinessPull.Wire(Pull, () => DataContext);
    }
}
