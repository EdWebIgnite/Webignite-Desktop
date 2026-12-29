using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Webignite.Phone.ViewModels;

/// <summary>Over a screen with money on it: the fingerprint, face or the phone's own PIN shows it.</summary>
public sealed partial class LockViewModel(PhoneShell shell) : ObservableObject
{
    [ObservableProperty] public partial bool Asking { get; private set; }
    [ObservableProperty] public partial string Note { get; private set; } = "";

    [RelayCommand]
    public async Task Unlock()
    {
        if (Asking)
            return;
        Asking = true;
        try
        {
            if (!await shell.UnlockMoneyAsync())
                Note = "Still locked. Tap Unlock to try again.";
        }
        finally
        {
            Asking = false;
        }
    }
}
