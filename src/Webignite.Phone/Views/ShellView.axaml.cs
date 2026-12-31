using Avalonia.Controls;
using Avalonia.Interactivity;
using Webignite.Phone.ViewModels;

namespace Webignite.Phone.Views;

public partial class ShellView : UserControl
{
    private TopLevel? top;

    public ShellView()
    {
        InitializeComponent();
        PhoneLooks.Follow(this);
    }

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

    private PhoneShell? watched;
    private int changes;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (watched is not null)
            watched.PropertyChanged -= ScreenChanged;
        watched = DataContext as PhoneShell;
        if (watched is not null)
            watched.PropertyChanged += ScreenChanged;
    }

    // Back and Mailboxes share the bar's corner, so the second tap of a double tap would land on the other one: the
    // corner takes no tap for a moment after the screen changes.
    private void ScreenChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(PhoneShell.Current))
            return;
        var mine = ++changes;
        Corner.IsHitTestVisible = false;
        Avalonia.Threading.DispatcherTimer.RunOnce(() =>
        {
            if (mine == changes)
                Corner.IsHitTestVisible = true;
        }, TimeSpan.FromMilliseconds(350));
    }

    private void OnBack(object? sender, RoutedEventArgs e) => e.Handled = DataContext is PhoneShell shell && shell.Back();
}
