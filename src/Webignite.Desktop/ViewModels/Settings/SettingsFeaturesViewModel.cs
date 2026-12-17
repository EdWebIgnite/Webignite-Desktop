using CommunityToolkit.Mvvm.ComponentModel;
using Webignite.Core.Layout;

namespace Webignite.Desktop.ViewModels;

// Settings, Features: a switch for each part of Ignis a business may not use. A switch is the same for everyone in the
// workspace, so turning one off here turns it off on the other PC after the next sync. Off, the feature is hidden
// everywhere and its data is kept.
public sealed partial class SettingsFeaturesViewModel(AppServices services) : ViewModelBase
{
    public IReadOnlyList<FeatureRow> Rows { get; } = [.. FeatureCatalogue.All.Select(f => new FeatureRow(f, services))];

    /// <summary>Reads the switches again, as when the other PC's arrive while Settings is open.</summary>
    public void Refresh()
    {
        foreach (var row in Rows)
            row.Refresh();
    }
}

/// <summary>One feature's switch, with the line under it on what it is.</summary>
public sealed partial class FeatureRow(FeatureInfo info, AppServices services) : ObservableObject
{
    public string Title => info.Title;
    public string Line => info.Line;

    public bool IsOn
    {
        get => services.Settings.Features.Has(info.Feature);
        set
        {
            if (value == IsOn)
                return;
            services.Settings.Features = services.Settings.Features.With(info.Feature, value);
            OnPropertyChanged();
        }
    }

    internal void Refresh() => OnPropertyChanged(nameof(IsOn));
}
