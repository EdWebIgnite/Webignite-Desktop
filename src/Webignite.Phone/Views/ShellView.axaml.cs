using Avalonia.Controls;
using Avalonia.Interactivity;
using Webignite.Phone.ViewModels;

namespace Webignite.Phone.Views;

public partial class ShellView : UserControl
{
    private TopLevel? top;

    public ShellView() => InitializeComponent();

    /// <summary>Android's back button and back gesture step back through the screens; at the first one the phone closes the app.</summary>
    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        top = TopLevel.GetTopLevel(this);
        if (top is not null)
            top.BackRequested += OnBack;
    }

    protected override void OnUnloaded(RoutedEventArgs e)
    {
        base.OnUnloaded(e);
        if (top is not null)
            top.BackRequested -= OnBack;
        top = null;
    }

    private void OnBack(object? sender, RoutedEventArgs e) => e.Handled = DataContext is PhoneShell shell && shell.Back();
}
