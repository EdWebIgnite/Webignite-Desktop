using System.Drawing;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Web.WebView2.Core;
using Webignite.Core.Web;

namespace Webignite.Tools.Web;

/// <summary>
/// One WebView2: the browser Windows already has, drawn inside a window of ours. It runs in its own
/// msedgewebview2.exe processes, which start in <see cref="StartAsync"/> and are gone a moment after
/// <see cref="Dispose"/>. Everything here must be called on the thread that owns the window.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WebView2Core : IDisposable
{
    private readonly CoreWebView2Environment environment;
    private readonly CoreWebView2Controller controller;
    private bool closed;

    private WebView2Core(CoreWebView2Environment environment, CoreWebView2Controller controller)
    {
        this.environment = environment;
        this.controller = controller;
        BrowserProcessId = (int)controller.CoreWebView2.BrowserProcessId;
        environment.BrowserProcessExited += OnBrowserExited;
        controller.CoreWebView2.NavigationStarting += OnStarting;
        controller.CoreWebView2.NavigationCompleted += OnCompleted;
        controller.CoreWebView2.NewWindowRequested += OnNewWindow;
        controller.CoreWebView2.DocumentTitleChanged += OnTitleChanged;
        controller.CoreWebView2.SourceChanged += OnSource;
        controller.CoreWebView2.DownloadStarting += OnDownload;
        controller.CoreWebView2.WindowCloseRequested += OnCloseWanted;
        controller.CoreWebView2.ProcessFailed += OnFailed;
        controller.AcceleratorKeyPressed += OnKey;
        // As in Edge: it offers to keep a password typed into a site, fills it in next time, and fills forms in.
        // They are kept, encrypted for this Windows user, in the browser's own folder, apart from Edge's.
        controller.CoreWebView2.Settings.IsPasswordAutosaveEnabled = true;
        controller.CoreWebView2.Settings.IsGeneralAutofillEnabled = true;
    }

    /// <summary>The page's title changed: usually as soon as it starts coming in, well before it has all loaded.</summary>
    public event Action<string>? Titled;

    private void OnTitleChanged(object? sender, object e)
    {
        if (!closed && controller.CoreWebView2.DocumentTitle is { Length: > 0 } title)
            Titled?.Invoke(title);
    }

    /// <summary>
    /// A browser shortcut pressed while the page has the keyboard, which it keeps from the window: "Ctrl+T",
    /// "Ctrl+W", "Ctrl+Tab", "Ctrl+Shift+Tab", "Ctrl+Shift+T", "Ctrl+D" or "Ctrl+L". Only taken from the page
    /// when someone listens.
    /// </summary>
    public event Action<string>? Shortcut;

    private void OnKey(object? sender, CoreWebView2AcceleratorKeyPressedEventArgs e)
    {
        // AltGr, which types letters on many keyboards, is Ctrl and Alt held together, so with Alt down it is no shortcut.
        if (closed || Shortcut is null || e.KeyEventKind != CoreWebView2KeyEventKind.KeyDown || !Down(ControlKey) || Down(AltKey))
            return;
        var shift = Down(ShiftKey);
        var name = e.VirtualKey switch
        {
            0x54 => shift ? "Ctrl+Shift+T" : "Ctrl+T",
            0x57 when !shift => "Ctrl+W",
            0x09 => shift ? "Ctrl+Shift+Tab" : "Ctrl+Tab",
            0x44 when !shift => "Ctrl+D",
            0x4C when !shift => "Ctrl+L",
            _ => null,
        };
        if (name is null)
            return;
        e.Handled = true;
        Shortcut(name);
    }

    private const int ControlKey = 0x11;
    private const int ShiftKey = 0x10;
    private const int AltKey = 0x12;

    private static bool Down(int key) => (GetKeyState(key) & 0x8000) != 0;

    [DllImport("user32.dll")]
    private static extern short GetKeyState(int key);

    /// <summary>A step back (-1) or forward (1) through the pages this tab has been on. False at either end.</summary>
    public bool Step(int by)
    {
        if (closed)
            return false;
        var web = controller.CoreWebView2;
        if (by < 0 && web.CanGoBack)
            web.GoBack();
        else if (by > 0 && web.CanGoForward)
            web.GoForward();
        else
            return false;
        return true;
    }

    /// <summary>Loads the page again.</summary>
    public void Reload()
    {
        if (!closed)
            controller.CoreWebView2.Reload();
    }

    /// <summary>The version of WebView2 on this PC, or null when there is none.</summary>
    public static string? InstalledVersion()
    {
        try
        {
            return CoreWebView2Environment.GetAvailableBrowserVersionString() is { Length: > 0 } version ? version : null;
        }
#pragma warning disable CA1031 // Whatever goes wrong (no runtime, no loader), the answer is the same: it can't be used.
        catch (Exception)
#pragma warning restore CA1031
        {
            return null;
        }
    }

    /// <summary>Starts a browser inside the window with this handle, keeping its cache and cookies in the folder.</summary>
    /// <param name="wanted">The window a page asked for that this one is to be, to <see cref="WebView2Window.Give"/> it afterwards.</param>
    public static async Task<WebView2Core> StartAsync(IntPtr window, string dataFolder, WebView2Window? wanted = null)
    {
        if (InstalledVersion() is null)
            throw new WebEngineException("This PC doesn't have Microsoft Edge WebView2, which this tool draws pages with.") { Missing = true };
        try
        {
            Directory.CreateDirectory(dataFolder);
            // A window for a page has to come from the same browser the page is in.
            var environment = wanted?.Environment ?? await CoreWebView2Environment.CreateAsync(null, dataFolder);
            var controller = await environment.CreateCoreWebView2ControllerAsync(window);
            controller.IsVisible = true;
            return new WebView2Core(environment, controller);
        }
        catch (Exception e) when (e is not WebEngineException)
        {
            throw new WebEngineException("The browser didn't start: " + e.Message, e);
        }
    }

    /// <summary>
    /// Passed as the window to <see cref="StartAsync"/> for a browser nobody sees (Windows' own "message only"
    /// window): it loads pages and runs their scripts, but draws nothing.
    /// </summary>
    public static IntPtr NoWindow { get; } = new(-3);

    /// <summary>
    /// Opens a page, lets its scripts build it, and gives the HTML as it then stands. Null when the page didn't
    /// open or gave nothing. One page at a time.
    /// </summary>
    public async Task<string?> ReadRenderedAsync(Uri address, CancellationToken cancel)
    {
        ObjectDisposedException.ThrowIf(closed, this);
        var opened = new TaskCompletionSource<PageOpened>(TaskCreationOptions.RunContinuationsAsynchronously);
        // The page before this one, if it was given up on, may only say now that it ended.
        var before = navigating;
        void Done(PageOpened page)
        {
            if (navigating != before)
                opened.TrySetResult(page);
        }
        Opened += Done;
        reading = true;
        try
        {
            Open(address);
            using var tooLong = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            tooLong.CancelAfter(TimeSpan.FromSeconds(30));
            await using var stop = tooLong.Token.Register(() => opened.TrySetCanceled(tooLong.Token));
            PageOpened page;
            try
            {
                page = await opened.Task;
            }
            catch (OperationCanceledException)
            {
                if (!closed)
                    controller.CoreWebView2.Stop();
                cancel.ThrowIfCancellationRequested();
                return null;
            }
            if (!page.Ok || closed)
                return null;
            return RenderedHtml.Read(await controller.CoreWebView2.CallDevToolsProtocolMethodAsync("Runtime.evaluate", RenderedHtml.Message));
        }
        finally
        {
            reading = false;
            Opened -= Done;
        }
    }

    // Reading pages for the crawler: nothing is downloaded meanwhile.
    private bool reading;

    /// <summary>The main browser process, so a check can see that it has gone after closing.</summary>
    public int BrowserProcessId { get; }

    /// <summary>Completes when the browser's processes have exited after <see cref="Dispose"/>.</summary>
    public Task Exited => exited.Task;

    private readonly TaskCompletionSource exited = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public event Action<Uri>? Loading;

    public event Action<PageOpened>? Opened;

    /// <summary>The page went to another address without loading, as sites that are one long script do.</summary>
    public event Action<Uri>? Moved;

    /// <summary>
    /// A page wants a window of its own. With nobody listening the link opens here instead. A window nobody clicked
    /// for is a pop-up, and is never opened.
    /// </summary>
    public event Action<WantedWindow>? WindowWanted;

    /// <summary>The page is done with its window, as a sign-in is once it worked.</summary>
    public event Action? CloseWanted;

    /// <summary>A file started downloading, with its name and the page that stays on screen meanwhile.</summary>
    public event Action<string, Uri?>? Downloading;

    /// <summary>The page or the whole browser stopped working.</summary>
    public event Action<PageTrouble>? Trouble;

    /// <summary>
    /// Clears what sites kept in this browser: cookies (so every sign-in), their own stores, the cache and the history.
    /// With <paramref name="passwords"/>, the passwords and forms it fills in too.
    /// </summary>
    public async Task ForgetAsync(bool passwords)
    {
        ObjectDisposedException.ThrowIf(closed, this);
        var kinds = CoreWebView2BrowsingDataKinds.AllSite | CoreWebView2BrowsingDataKinds.DiskCache | CoreWebView2BrowsingDataKinds.BrowsingHistory | CoreWebView2BrowsingDataKinds.DownloadHistory;
        if (passwords)
            kinds |= CoreWebView2BrowsingDataKinds.PasswordAutosave | CoreWebView2BrowsingDataKinds.GeneralAutofill;
        await controller.CoreWebView2.Profile.ClearBrowsingDataAsync(kinds);
    }

    /// <summary>Downloads go into this folder, in place of the person's own Downloads.</summary>
    public void SaveDownloadsIn(string folder) => controller.CoreWebView2.Profile.DefaultDownloadFolderPath = folder;

    internal CoreWebView2 Web => controller.CoreWebView2;

    /// <summary>Fits the page to its window, in real pixels.</summary>
    public void Resize(int width, int height)
    {
        if (!closed)
            controller.Bounds = new Rectangle(0, 0, Math.Max(1, width), Math.Max(1, height));
    }

    public void Show(bool visible)
    {
        if (!closed)
            controller.IsVisible = visible;
    }

    public void Open(Uri address)
    {
        if (!closed)
            controller.CoreWebView2.Navigate(address.AbsoluteUri);
    }

    public async Task<string> DevToolsAsync(string method, string parametersJson)
    {
        ObjectDisposedException.ThrowIf(closed, this);
        return await controller.CoreWebView2.CallDevToolsProtocolMethodAsync(method, parametersJson);
    }

    public async Task<bool> SavePdfAsync(string path, PdfChoices choices)
    {
        ObjectDisposedException.ThrowIf(closed, this);
        var settings = environment.CreatePrintSettings();
        (settings.PageWidth, settings.PageHeight) = choices.Inches;
        settings.Orientation = choices.Sideways ? CoreWebView2PrintOrientation.Landscape : CoreWebView2PrintOrientation.Portrait;
        settings.ShouldPrintBackgrounds = choices.Backgrounds;
        settings.ShouldPrintHeaderAndFooter = false;
        return await controller.CoreWebView2.PrintToPdfAsync(path, settings);
    }

    /// <summary>A PNG of what the browser is showing in its window right now, as the person sees it.</summary>
    public async Task<byte[]> PreviewAsync()
    {
        ObjectDisposedException.ThrowIf(closed, this);
        using var png = new MemoryStream();
        await controller.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, png);
        return png.ToArray();
    }

    // The page being opened, by the browser's own number for it, and the one that turned out to be a file.
    private ulong navigating;
    private ulong? became;

    private void OnStarting(object? sender, CoreWebView2NavigationStartingEventArgs e)
    {
        navigating = e.NavigationId;
        if (Uri.TryCreate(e.Uri, UriKind.Absolute, out var address))
            Loading?.Invoke(address);
    }

    private void OnCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        // One given up for another says so after the other started, and one that is a file is a download.
        if (closed || e.NavigationId != navigating || (became == e.NavigationId && !e.IsSuccess))
            return;
        var web = controller.CoreWebView2;
        if (!Uri.TryCreate(web.Source, UriKind.Absolute, out var address))
            return;
        var ok = e.IsSuccess && e.HttpStatusCode < 400;
        var problem = ok ? "" : PageCapture.Problem(e.HttpStatusCode, e.IsSuccess ? "" : e.WebErrorStatus.ToString());
        Opened?.Invoke(new PageOpened(address, ok, e.HttpStatusCode, web.DocumentTitle ?? "", problem));
    }

    private void OnNewWindow(object? sender, CoreWebView2NewWindowRequestedEventArgs e)
    {
        e.Handled = true;
        var address = Uri.TryCreate(e.Uri, UriKind.Absolute, out var where) ? where : null;
        if (WindowWanted is { } wanted)
        {
            if (e.IsUserInitiated)
                wanted(new WebView2Window(address, environment, e));
        }
        else if (address?.Scheme is "http" or "https")
            Open(address);
    }

    private void OnSource(object? sender, CoreWebView2SourceChangedEventArgs e)
    {
        if (!closed && !e.IsNewDocument && Uri.TryCreate(controller.CoreWebView2.Source, UriKind.Absolute, out var address))
            Moved?.Invoke(address);
    }

    private void OnDownload(object? sender, CoreWebView2DownloadStartingEventArgs e)
    {
        if (closed || reading)
        {
            e.Cancel = true;
            return;
        }
        became = navigating;
        Downloading?.Invoke(Path.GetFileName(e.ResultFilePath), Uri.TryCreate(controller.CoreWebView2.Source, UriKind.Absolute, out var still) ? still : null);
    }

    private void OnCloseWanted(object? sender, object e)
    {
        if (!closed)
            CloseWanted?.Invoke();
    }

    private void OnFailed(object? sender, CoreWebView2ProcessFailedEventArgs e)
    {
        // The other kinds (drawing, sound, a frame in the page) start again by themselves.
        PageTrouble? trouble = e.ProcessFailedKind switch
        {
            CoreWebView2ProcessFailedKind.BrowserProcessExited => PageTrouble.BrowserGone,
            CoreWebView2ProcessFailedKind.RenderProcessExited => PageTrouble.Stopped,
            CoreWebView2ProcessFailedKind.RenderProcessUnresponsive => PageTrouble.NotAnswering,
            _ => null,
        };
        if (closed || trouble is not { } what)
            return;
        // There is nothing left to close or to ask.
        if (what == PageTrouble.BrowserGone)
            closed = true;
        Trouble?.Invoke(what);
    }

    private void OnBrowserExited(object? sender, CoreWebView2BrowserProcessExitedEventArgs e) => exited.TrySetResult();

    /// <summary>Closes the browser. Its processes exit by themselves a moment later, as nothing else uses them.</summary>
    public void Dispose()
    {
        if (closed)
            return;
        closed = true;
        controller.CoreWebView2.NavigationStarting -= OnStarting;
        controller.CoreWebView2.NavigationCompleted -= OnCompleted;
        controller.CoreWebView2.NewWindowRequested -= OnNewWindow;
        controller.CoreWebView2.SourceChanged -= OnSource;
        controller.CoreWebView2.DownloadStarting -= OnDownload;
        controller.CoreWebView2.WindowCloseRequested -= OnCloseWanted;
        controller.CoreWebView2.ProcessFailed -= OnFailed;
        controller.Close();
    }
}

/// <summary>A window a page in WebView2 asked for. The page waits until it is given one or refused.</summary>
[SupportedOSPlatform("windows")]
public sealed class WebView2Window : WantedWindow
{
    private readonly CoreWebView2NewWindowRequestedEventArgs asked;
    private readonly CoreWebView2Deferral waiting;
    private bool done;

    internal WebView2Window(Uri? address, CoreWebView2Environment environment, CoreWebView2NewWindowRequestedEventArgs asked) : base(address)
    {
        Environment = environment;
        this.asked = asked;
        waiting = asked.GetDeferral();
    }

    internal CoreWebView2Environment Environment { get; }

    /// <summary>Hands the page its window, which then opens what was asked for. It must not have opened anything yet.</summary>
    public void Give(WebView2Core core)
    {
        if (done)
            return;
        done = true;
        asked.NewWindow = core.Web;
        waiting.Complete();
    }

    public override void Refuse()
    {
        if (done)
            return;
        done = true;
        waiting.Complete();
    }
}
