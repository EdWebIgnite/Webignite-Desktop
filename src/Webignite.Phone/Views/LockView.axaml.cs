using Avalonia.Controls;
using Avalonia.Interactivity;
using Webignite.Phone.ViewModels;

namespace Webignite.Phone.Views;

public partial class LockView : UserControl
{
    public LockView() => InitializeComponent();

    /// <summary>Asks for the fingerprint straight away, so the person needn't tap Unlock first.</summary>
    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        if (DataContext is LockViewModel locked)
            locked.Unlock().Forget("Asking to unlock");
    }
}
