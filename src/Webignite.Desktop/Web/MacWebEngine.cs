using System.Runtime.Versioning;
using Avalonia.Controls;
using Avalonia.Platform;
using Webignite.Core.Web;
using Webignite.Tools.Web;

namespace Webignite.Desktop.Web;

/// <summary>
/// The browser on a Mac: a <see cref="MacWebCore"/> (WebKit, Safari's engine, which the Mac already has) drawn in a
/// pane of the tool's window. It shows pages, at a device's size and under its name, and saves nothing. Nothing of
/// WebKit is touched until the pane is on screen, and closing the window (or disposing this) shuts it down.
/// </summary>
[SupportedOSPlatform("macos")]
public sealed class MacWebEngine : IWebEngine
{
    private readonly Pane pane;
    private MacWebCore? core;
    private bool disposed;

    public MacWebEngine() => pane = new Pane(this);

    public Control View => pane;

    public bool OnlyShows => true;

    public event Action<Uri>? Loading;

    public event Action<PageOpened>? Opened;

    public event Action<string>? Titled;

    public event Action<string>? Shortcut;

    public event Action<Uri>? Moved;

    public event Action<WantedWindow>? WindowWanted;

    public event Action? CloseWanted;

    public event Action<string, Uri?>? Downloading;

    public event Action<string?>? Downloaded;

    public event Action<PageTrouble>? Trouble;

    private WantedWindow? wanted;

    public void BeFor(WantedWindow wanted) => this.wanted = wanted;

    // WebKit keeps no passwords of its own here: those are the Mac's.
    public async Task<bool> ForgetAsync(bool passwords)
    {
        await MacWebCore.ForgetAsync();
        return true;
    }

    public Task StartAsync() => pane.Shown.Task;

    public void Open(Uri address) => core?.Open(address);

    public bool Step(int by)
    {
        core?.Step(by);
        // Always answered here: there is no other way to go back on a Mac.
        return true;
    }

    public bool Reload()
    {
        core?.Reload();
        return true;
    }

    /// <summary>The pane is sized to the device by the window, and the page drawn smaller by the same amount, so it is laid out at the device's width.</summary>
    public bool ShowAs(Device? device, bool sideways, double fit)
    {
        core?.CallItself(device?.UserAgent ?? "");
        core?.Scale(device is null ? 1 : fit);
        return true;
    }

    public Task<string> DevToolsAsync(string method, string parametersJson) =>
        throw new WebEngineException("The Mac's browser can't do that.");

    public Task<bool> SavePdfAsync(string path, PdfChoices choices) => Task.FromResult(false);

    public void Dispose()
    {
        disposed = true;
        wanted?.Refuse();
        core?.Dispose();
        core = null;
        pane.Shown.TrySetCanceled();
    }

    private IntPtr Start()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        core = (wanted as MacWebWindow)?.Take() ?? new MacWebCore();
        core.Loading += address => Loading?.Invoke(address);
        core.Opened += page => Opened?.Invoke(page);
        core.Titled += title => Titled?.Invoke(title);
        core.Shortcut += keys => Shortcut?.Invoke(keys);
        core.Moved += address => Moved?.Invoke(address);
        core.CloseWanted += () => CloseWanted?.Invoke();
        core.Downloading += (name, still) => Downloading?.Invoke(name, still);
        core.Downloaded += path => Downloaded?.Invoke(path);
        core.Trouble += what => Trouble?.Invoke(what);
        // With nobody to give it a tab, a link for a new window opens in the page itself.
        if (WindowWanted is not null)
            core.WindowWanted += window => WindowWanted?.Invoke(window);
        return core.View;
    }

    private sealed class Pane(MacWebEngine owner) : NativeControlHost
    {
        public TaskCompletionSource Shown { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override IPlatformHandle CreateNativeControlCore(IPlatformHandle parent)
        {
            var view = owner.Start();
            Shown.TrySetResult();
            return new PlatformHandle(view, "NSView");
        }

        protected override void DestroyNativeControlCore(IPlatformHandle control) => owner.Dispose();
    }
}
