using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Webignite.Desktop.ViewModels;

// Two folders side by side, as the Files app's dual pane: the second pane is a whole explorer of its own (its own
// tabs, Back and Forward, view and selection), opened beside the first on the folder the first is in. Files dragged
// from one to the other copy or move as any drop does. The second goes when it is closed or the page is let go.
public sealed partial class FilesViewModel
{
    /// <summary>This is the second pane, beside the page's own: it has no second pane of its own.</summary>
    public bool IsSecondPane { get; }

    /// <summary>The pane on the right while two folders show side by side, or null.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDualPane))]
    public partial FilesViewModel? OtherPane { get; private set; }

    public bool IsDualPane => OtherPane is not null;

    /// <summary>The Files page's own explorer, which can open a second pane; not the second pane, nor a box picking a file.</summary>
    public bool CanSplit { get; }

    /// <summary>Opens or closes the second pane; it opens on the folder this one is in, and stays open next time.</summary>
    [RelayCommand]
    private void ToggleDualPane()
    {
        if (!CanSplit)
            return;
        if (OtherPane is { } other)
        {
            OtherPane = null;
            other.Dispose();
        }
        else
            OtherPane = new FilesViewModel(services, Folder, secondPane: true);
        services.Settings.Files = services.Settings.Files with { DualPane = OtherPane is not null };
    }
}
