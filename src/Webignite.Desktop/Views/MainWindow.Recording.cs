using Avalonia;
using Avalonia.Controls;
using Webignite.Core.Tools;
using Webignite.Desktop.Files;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Views;

/// <summary>
/// Screen recording: the shortcut (or Mark-up's button) freezes the screen to pick the part to record, a bar
/// shows the time with Stop, and the same shortcut stops it. The recording then opens in Mark-up to trim and
/// save. Windows only.
/// </summary>
public partial class MainWindow
{
    private RecordingSession? recording;

    private sealed record RecordingSession(Webignite.Tools.Recording.ScreenRecorder Recorder, RecordingBar Bar, string Path);

    private void WireRecording(MainViewModel main, AppServices services)
    {
        services.Go.RecordAction = hideApp =>
        {
            if (OperatingSystem.IsWindows())
                (recording is null ? StartRecording(main, services, hideApp) : StopRecording(main, services)).Forget("Recording the screen", tell: true);
        };
        OnShortcut(Webignite.Core.Tools.GlobalShortcut.Recording, () => services.Go.Record(hideApp: false));
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private async Task StartRecording(MainViewModel main, AppServices services, bool hideApp)
    {
        if (ScreenIsFrozen)
            return;
        grabbing = true;
        var before = WindowState;
        var started = false;
        try
        {
            if (hideApp && WindowState != WindowState.Minimized)
            {
                WindowState = WindowState.Minimized;
                await Task.Delay(350);
            }
            var (x, y) = ScreenCapture.Cursor();
            if ((Screens.ScreenFromPoint(new PixelPoint(x, y)) ?? Screens.Primary) is not { } screen)
                return;
            var bounds = screen.Bounds;
            ScreenGrab.Area? picked;
            using (var frozen = ScreenCapture.Grab(new ScreenGrab.Area(bounds.X, bounds.Y, bounds.Width, bounds.Height)))
            {
                var windows = ScreenCapture.Windows(TryGetPlatformHandle()?.Handle ?? IntPtr.Zero)
                    .Select(w => w with { X = w.X - bounds.X, Y = w.Y - bounds.Y })
                    .ToList();
                var picker = new ScreenGrabWindow(frozen, bounds, screen.Scaling, windows, recording: true);
                picker.Show();
                picked = await picker.Picked;
            }
            if (picked is not { } chosen)
                return;
            if (Recordings.VideoArea(chosen with { X = chosen.X + bounds.X, Y = chosen.Y + bounds.Y }) is not { } area)
            {
                ShowNote("Too small to record", "Drag over a bigger part of the screen.", null);
                return;
            }
            var folder = Path.Combine(Path.GetTempPath(), Webignite.Services.TemporaryFiles.Recordings);
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".mp4");
            var microphone = services.Settings.Screenshots.Microphone;
            var recorder = Webignite.Tools.Recording.ScreenRecorder.Start(area, path, microphone);
            var bar = new RecordingBar(() => recorder.Elapsed, () => services.Go.Record(), microphone);
            bar.ShowBeside(new PixelRect(area.X, area.Y, area.Width, area.Height), bounds, screen.Scaling);
            recording = new RecordingSession(recorder, bar, path);
            services.Recording = true;
            started = true;
            // The little bar closed with Alt+F4 stops the recording, as its Stop does.
            bar.Closed += (_, _) =>
            {
                if (recording?.Bar == bar)
                    services.Go.Record();
            };
            StopWhenItEnds(main, services, recording).Forget("Recording the screen", tell: true);
        }
        finally
        {
            // Nothing started, whatever the reason: Ignis comes back as it was.
            if (!started && hideApp)
                WindowState = before;
            grabbing = false;
        }
    }

    // A recording that ends by itself (a full disk, say) says so then, not when Stop is pressed.
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private async Task StopWhenItEnds(MainViewModel main, AppServices services, RecordingSession session)
    {
        await Task.WhenAny(session.Recorder.Finished);
        if (recording == session)
            await StopRecording(main, services);
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private async Task StopRecording(MainViewModel main, AppServices services)
    {
        if (recording is not { } session)
            return;
        recording = null;
        services.Recording = false;
        session.Bar.Close();
        try
        {
            await session.Recorder.Stop();
        }
        finally
        {
            Front.Bring(this);
        }
        var video = new WindowsVideo();
        var length = await Task.Run(() => video.Length(session.Path));
        main.Selected = main[Page.Markup];
        main.Markup.ShowRecording(session.Path, length, video, session.Recorder.SoundProblem);
    }

    /// <summary>
    /// Closing the app while recording: the recording is finished first and shown in Mark-up, which then says it isn't
    /// saved, so closing asks rather than leaving it in the temporary folder. Returns what went wrong, for that note.
    /// </summary>
    private async Task<string?> FinishRecordingBeforeClose(MainViewModel main)
    {
        if (!OperatingSystem.IsWindows() || recording is not { } session || App.Services is not { } services)
            return null;
        try
        {
            await StopRecording(main, services);
            return null;
        }
        catch (Exception e)
        {
            // Whatever went wrong with the sound or the picture, the app can still be closed.
            Webignite.Data.AppLog.Write("Finishing a recording before closing", e);
            return "The screen recording couldn't be finished." + (File.Exists(session.Path) ? $" What there is of it is in {session.Path}." : "");
        }
    }
}
