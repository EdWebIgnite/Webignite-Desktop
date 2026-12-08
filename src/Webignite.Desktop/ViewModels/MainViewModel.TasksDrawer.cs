using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Webignite.Desktop.ViewModels;

/// <summary>
/// The tasks drawer from the floating button on the right edge (<see cref="TasksDrawerPart"/>), over every page and
/// with every menu layout. Made when it opens and let go when it closes, so it holds nothing while shut.
/// </summary>
public partial class MainViewModel
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowTasksButton))]
    public partial TasksDrawerPart? TasksDrawer { get; private set; }

    /// <summary>The floating button shows while the drawer is shut.</summary>
    public bool ShowTasksButton => TasksDrawer is null;

    [RelayCommand]
    internal void OpenTasksDrawer() => TasksDrawer ??= new TasksDrawerPart(services, CloseTasksDrawer);

    internal void CloseTasksDrawer()
    {
        var open = TasksDrawer;
        TasksDrawer = null;
        open?.Dispose();
    }
}
