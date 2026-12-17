using Webignite.Core.Layout;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Views;

/// <summary>
/// Mail being written opens in a window of its own when that is switched on (Settings, Mail; on to start with).
/// One window per mail being written; it closes when the mail is sent, saved or discarded, and with the app.
/// </summary>
public partial class MainWindow
{
    private readonly List<ComposeWindow> composing = [];

    /// <summary>The mails being written in windows of their own, for the screenshot tool to find.</summary>
    public IReadOnlyList<ComposeWindow> ComposeWindows => composing;

    private void WireCompose(AppServices services)
    {
        services.ShowComposer = composer =>
        {
            if (!services.Settings.ComposeInWindow)
                return false;
            if (composing.FirstOrDefault(w => w.Composer == composer) is { } open)
            {
                open.Activate();
                return true;
            }
            // A window of its own, not owned by this one: on Windows an owned window didn't lay itself out again when
            // maximised or dragged bigger (the new area showed what was behind it), and a mail written on its own
            // should be able to go full screen and have its own place on the taskbar, as a popped-out page does.
            var window = new ComposeWindow(composer) { Icon = Icon };
            Place(window, services);
            composing.Add(window);
            window.Closing += (_, _) => Remember(window, services);
            window.Closed += (_, _) => composing.Remove(window);
            window.Show();
            window.Activate();
            return true;
        };
        services.BringComposerForward = composer =>
        {
            if (composing.FirstOrDefault(w => w.Composer == composer) is not { } open)
                return false;
            if (open.WindowState == Avalonia.Controls.WindowState.Minimized)
                open.WindowState = Avalonia.Controls.WindowState.Normal;
            open.Activate();
            return true;
        };
        services.HideComposer = composer => composing.FirstOrDefault(w => w.Composer == composer)?.Leave();
        Closed += (_, _) =>
        {
            foreach (var window in composing.ToList())
                window.Leave();
        };
    }

    /// <summary>
    /// On the screen this window is on, wholly inside its working area and no bigger than it, where and as big as a mail
    /// window was last left when that still fits (<see cref="WindowFit"/>).
    /// </summary>
    private void Place(ComposeWindow window, AppServices services)
    {
        var screen = Screens.ScreenFromWindow(this) ?? Screens.ScreenFromPoint(Position) ?? Screens.Primary;
        if (screen is null)
            return;
        var area = screen.WorkingArea;
        var main = new ScreenBox(Position.X, Position.Y, (int)(Bounds.Width * screen.Scaling), (int)(Bounds.Height * screen.Scaling));
        var (x, y, width, height) = WindowFit.Place(new ScreenBox(area.X, area.Y, area.Width, area.Height), main, screen.Scaling, services.Settings.ComposePlace);
        window.Width = width;
        window.Height = height;
        window.Position = new Avalonia.PixelPoint(x, y);
    }

    /// <summary>How the mail window was left, kept for the next one; not when maximised or minimised.</summary>
    private static void Remember(ComposeWindow window, AppServices services)
    {
        if (window.WindowState == Avalonia.Controls.WindowState.Normal)
            services.Settings.ComposePlace = new ComposePlace(window.Position.X, window.Position.Y, window.Width, window.Height);
    }
}
