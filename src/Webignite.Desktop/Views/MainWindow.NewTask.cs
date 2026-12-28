using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Views;

/// <summary>
/// The New task panel (<see cref="NewTaskPart"/>): a small box over whichever of the app's windows is in front, so a
/// mail or client in a window of its own gets it over that window. One at a time; asking again brings it forward.
/// </summary>
public partial class MainWindow
{
    private NewTaskWindow? newTask;

    /// <summary>The New task box while it is open, for screenshots and checks; null when it isn't.</summary>
    public NewTaskWindow? NewTaskBox => newTask;

    private void WireNewTask(AppServices services) =>
        services.Go.NewTaskAction = (start, saved, undone) =>
        {
            if (newTask is { } open)
            {
                Front.Bring(open);
                return;
            }
            var box = new NewTaskWindow(new NewTaskPart(services, start, undone));
            box.Closed += (_, _) =>
            {
                newTask = null;
                if (box.Part?.Saved is { } done)
                {
                    (DataContext as MainViewModel)?.RefreshPlanning();
                    saved?.Invoke(done);
                }
            };
            newTask = box;
            var front = (Avalonia.Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Windows
                .FirstOrDefault(w => w.IsActive && w != box) ?? this;
            box.ShowDialog(front).Forget("Showing the New task box");
        };
}
