namespace Webignite.Desktop.ViewModels;

public partial class SettingsViewModel
{
    public bool ShowShops => Current.Key == "shops";

    /// <summary>The Shops section, made the first time it shows and read again each time it does.</summary>
    public SettingsShopsViewModel Shops => field ??= new SettingsShopsViewModel(services);

    public bool ShowColours => Current.Key == "colours";

    /// <summary>The Colours section, made the first time it shows and read again each time it does.</summary>
    public SettingsColoursViewModel Colours => field ??= new SettingsColoursViewModel(services);

    /// <summary>The Colours section while it shows, null otherwise, so its rows are only built when looked at.</summary>
    public SettingsColoursViewModel? ShownColours => ShowColours ? Colours : null;

    partial void OnCurrentChanged(Section oldValue, Section newValue)
    {
        OnPropertyChanged(nameof(ShowShops));
        OnPropertyChanged(nameof(ShowColours));
        if (newValue.Key == "shops")
            Shops.Refresh();
        // Read afresh each time it shows, then put on screen.
        if (newValue.Key == "colours")
            Colours.Load();
        OnPropertyChanged(nameof(ShownColours));
    }
}
