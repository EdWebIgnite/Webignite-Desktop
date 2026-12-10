using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Layout;

namespace Webignite.Desktop.ViewModels;

/// <summary>
/// The tasks drawer from the floating button (on the right edge until it's dragged elsewhere) (<see cref="TasksDrawerPart"/>), over every page and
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

    private const string TasksPlaceName = "tasks-button-place";

    /// <summary>Where the person dragged the floating button to (this PC); on the right edge halfway down until then.</summary>
    public FloatPlace TasksPlace => services.Store.GetSetting<FloatPlace>(TasksPlaceName) ?? FloatPlace.Start;

    /// <summary>Keeps the floating button where it was dropped.</summary>
    public void MoveTasksButton(FloatPlace place) => services.Store.SetSetting(TasksPlaceName, place);

    internal void CloseTasksDrawer()
    {
        var open = TasksDrawer;
        TasksDrawer = null;
        open?.Dispose();
    }
}
