using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Webignite.Core.Mac;
using Webignite.Core.Web;

namespace Webignite.Tools.Web;

/// <summary>
/// One page of the browser every Mac already has (WebKit, Safari's engine), drawn inside a window of ours, as
/// <see cref="WebView2Core"/> is on Windows. The pages run in WebKit's own processes, which go a moment after
/// <see cref="Dispose"/>. Everything here must be called on the screen's thread.
/// </summary>
[SupportedOSPlatform("macos")]
public sealed class MacWebCore : IDisposable
{
    private static readonly ConcurrentDictionary<IntPtr, MacWebCore> Listening = new();
    private static readonly ConcurrentDictionary<IntPtr, TaskCompletionSource<string?>> Waiting = new();
    private static IntPtr listenerClass;

    private readonly IntPtr listener;
    private IntPtr view;
    private int status;

    // A window a page asked for runs in that page's process, so the process ends only with the last of them.
    private readonly Sharing sharing;

    private sealed class Sharing
    {
        public int Open { get; set; }
    }

    public MacWebCore() : this(IntPtr.Zero, new Sharing())
    {
    }

    // For a window a page asked for, WebKit hands over the settings it must be made with, which tie it to that page.
    private MacWebCore(IntPtr given, Sharing with)
    {
        sharing = with;
        ObjC.Load("WebKit");
        var settings = given == IntPtr.Zero ? ObjC.New("WKWebViewConfiguration") : given;
        view = ObjC.Send(ObjC.Alloc("WKWebView"), "initWithFrame:configuration:", new ObjC.Rect(0, 0, 100, 100), settings);
        if (given == IntPtr.Zero)
            ObjC.Release(settings);
        if (view == IntPtr.Zero)
            throw new WebEngineException("The Mac's web viewer didn't start.");
        sharing.Open++;
        listener = ObjC.Send(ListenerClass(), "new");
        Listening[listener] = this;
        WatchKeys();
        ObjC.Send(view, "setNavigationDelegate:", listener);
        ObjC.Send(view, "setUIDelegate:", listener);
        ObjC.Send(view, "addObserver:forKeyPath:options:context:", listener, ObjC.Text("URL"), IntPtr.Zero, IntPtr.Zero);
        ObjC.Send(view, "setAllowsBackForwardNavigationGestures:", true);
        // A right-click offers Inspect Element, as Safari does for developers. Macs from 13.3 on have it.
        if (ObjC.Knows(view, "setInspectable:"))
            ObjC.Send(view, "setInspectable:", true);
    }

    /// <summary>The Mac's own view the page is drawn in, for the window to hold.</summary>
    public IntPtr View => view;

    public event Action<Uri>? Loading;

    public event Action<PageOpened>? Opened;

    public event Action<string>? Titled;

    /// <summary>The page went to another address without loading, as sites that are one long script do.</summary>
    public event Action<Uri>? Moved;

    /// <summary>A page wants a window of its own. With nobody listening the link opens here instead.</summary>
    public event Action<WantedWindow>? WindowWanted;

    /// <summary>The page is done with its window, as a sign-in is once it worked.</summary>
    public event Action? CloseWanted;

    /// <summary>A file started downloading, with its name and the page that stays on screen meanwhile.</summary>
    public event Action<string, Uri?>? Downloading;

    /// <summary>A download ended, with where the file is, or null when it didn't work.</summary>
    public event Action<string?>? Downloaded;

    /// <summary>The page stopped working.</summary>
    public event Action<PageTrouble>? Trouble;

    /// <summary>
    /// A shortcut for the window round the page ("Ctrl+W", "Ctrl+Tab"), pressed while the page had the keyboard, as
    /// <see cref="WebView2Core.Shortcut"/> says it, though on a Mac the key held is Command.
    /// </summary>
    public event Action<string>? Shortcut;

    public void Open(Uri address)
    {
        if (view != IntPtr.Zero && ObjC.Address(address.AbsoluteUri) is var url && url != IntPtr.Zero)
            ObjC.Send(view, "loadRequest:", ObjC.Send(ObjC.Class("NSURLRequest"), "requestWithURL:", url));
    }

    /// <summary>
    /// What sites are told this browser is; empty puts its own name back. A page already open has to be loaded again.
    /// </summary>
    public void CallItself(string userAgent) =>
        ObjC.Send(view, "setCustomUserAgent:", userAgent.Length == 0 ? IntPtr.Zero : ObjC.Text(userAgent));

    /// <summary>
    /// How big the page is drawn: at 0.5, a view 500 wide lays the page out as if it were 1000 wide.
    /// </summary>
    public void Scale(double fit) => ObjC.Send(view, "setPageZoom:", fit);

    /// <summary>A step back (-1) or forward (1) through the pages this tab has been on. False at either end.</summary>
    public bool Step(int by)
    {
        if (view == IntPtr.Zero || !ObjC.Ask(view, by < 0 ? "canGoBack" : "canGoForward"))
            return false;
        ObjC.Send(view, by < 0 ? "goBack" : "goForward");
        return true;
    }

    public void Reload() => ObjC.Send(view, "reload");

    /// <summary>Runs a line of script in the page and gives its answer as text, or null when it failed or gave nothing.</summary>
    public async Task<string?> AskPageAsync(string script)
    {
        if (view == IntPtr.Zero)
            return null;
        var answer = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        // WebKit always answers, with an error when the page closes first, so the block goes back to be used again.
        var block = AnswerBlock();
        Waiting[block] = answer;
        ObjC.Send(view, "evaluateJavaScript:completionHandler:", ObjC.Text(script), block);
        try
        {
            return await answer.Task;
        }
        finally
        {
            Waiting.TryRemove(block, out _);
            MacBlock.GiveBack(block);
        }
    }

    private static unsafe IntPtr AnswerBlock() => MacBlock.Take((IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, void>)&Answered);

    private Uri? Here() => Uri.TryCreate(ObjC.Words(ObjC.Send(ObjC.Send(view, "URL"), "absoluteString")), UriKind.Absolute, out var here) ? here : null;

    private string Title => ObjC.Words(ObjC.Send(view, "title")) ?? "";

    // Our own small Mac class, which WebKit tells what the page is doing.
    private static unsafe IntPtr ListenerClass()
    {
        if (listenerClass != IntPtr.Zero)
            return listenerClass;
        var made = ObjC.NewClass("IgnisWebListener");
        void Add(string selector, IntPtr function, string types) => ObjC.AddMethod(made, selector, function, types);
        Add("webView:didStartProvisionalNavigation:", (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, IntPtr, void>)&OnStarted, "v@:@@");
        Add("webView:didCommitNavigation:", (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, IntPtr, void>)&OnArriving, "v@:@@");
        Add("webView:didFinishNavigation:", (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, IntPtr, void>)&OnFinished, "v@:@@");
        Add("webView:didFailNavigation:withError:", (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, IntPtr, IntPtr, void>)&OnFailed, "v@:@@@");
        Add("webView:didFailProvisionalNavigation:withError:", (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, IntPtr, IntPtr, void>)&OnFailed, "v@:@@@");
        Add("webView:decidePolicyForNavigationResponse:decisionHandler:", (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, IntPtr, IntPtr, void>)&OnAnswer, "v@:@@@?");
        Add("webView:decidePolicyForNavigationAction:decisionHandler:", (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, IntPtr, IntPtr, void>)&OnGoing, "v@:@@@?");
        Add("webView:navigationAction:didBecomeDownload:", (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, IntPtr, IntPtr, void>)&OnDownload, "v@:@@@");
        Add("webView:navigationResponse:didBecomeDownload:", (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, IntPtr, IntPtr, void>)&OnDownload, "v@:@@@");
        Add("download:decideDestinationUsingResponse:suggestedFilename:completionHandler:", (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, IntPtr, IntPtr, IntPtr, void>)&OnDownloadName, "v@:@@@@?");
        Add("downloadDidFinish:", (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, void>)&OnDownloadDone, "v@:@");
        Add("download:didFailWithError:resumeData:", (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, IntPtr, IntPtr, void>)&OnDownloadFailed, "v@:@@@");
        Add("webView:runJavaScriptAlertPanelWithMessage:initiatedByFrame:completionHandler:", (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, IntPtr, IntPtr, IntPtr, void>)&OnAlert, "v@:@@@@?");
        Add("webView:runJavaScriptConfirmPanelWithMessage:initiatedByFrame:completionHandler:", (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, IntPtr, IntPtr, IntPtr, void>)&OnConfirm, "v@:@@@@?");
        Add("webView:runJavaScriptTextInputPanelWithPrompt:defaultText:initiatedByFrame:completionHandler:", (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, IntPtr, IntPtr, IntPtr, IntPtr, void>)&OnPrompt, "v@:@@@@@?");
        Add("webView:runOpenPanelWithParameters:initiatedByFrame:completionHandler:", (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, IntPtr, IntPtr, IntPtr, void>)&OnChooseFiles, "v@:@@@@?");
        Add("webViewDidClose:", (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, void>)&OnClosed, "v@:@");
        Add("webViewWebContentProcessDidTerminate:", (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, void>)&OnEnded, "v@:@");
        Add("observeValueForKeyPath:ofObject:change:context:", (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, IntPtr, IntPtr, IntPtr, void>)&OnAddress, "v@:@@@^v");
        Add("webView:createWebViewWithConfiguration:forNavigationAction:windowFeatures:", (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, IntPtr, IntPtr, IntPtr, IntPtr>)&OnNewWindow, "@@:@@@@");
        ObjC.FinishClass(made);
        return listenerClass = made;
    }

    // Nothing may be thrown back into the Mac's own code, which would end the app.
    private static void Tell(IntPtr listener, Action<MacWebCore> what)
    {
        if (!Listening.TryGetValue(listener, out var core) || core.view == IntPtr.Zero)
            return;
        try
        {
            what(core);
        }
#pragma warning disable CA1031 // See above.
        catch (Exception e)
#pragma warning restore CA1031
        {
            System.Diagnostics.Trace.WriteLine(e);
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnStarted(IntPtr self, IntPtr selector, IntPtr view, IntPtr navigation) => Tell(self, core =>
    {
        core.status = 0;
        if (core.Here() is { } here)
            core.Loading?.Invoke(here);
    });

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnArriving(IntPtr self, IntPtr selector, IntPtr view, IntPtr navigation) => Tell(self, core => core.SayTitle());

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnFinished(IntPtr self, IntPtr selector, IntPtr view, IntPtr navigation) => Tell(self, core =>
    {
        core.SayTitle();
        if (core.Here() is not { } here)
            return;
        core.FinishAsync(here, core.status).ContinueWith(t => System.Diagnostics.Trace.WriteLine(t.Exception), CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
    });

    // The view hears of a page's title a moment after the page has finished, so the page itself is asked.
    private async Task FinishAsync(Uri here, int answered)
    {
        var title = await AskPageAsync("document.title") ?? Title;
        if (view == IntPtr.Zero)
            return;
        if (title.Length > 0)
            Titled?.Invoke(title);
        var ok = answered < 400;
        Opened?.Invoke(new PageOpened(here, ok, answered, title, ok ? "" : PageCapture.Problem(answered, "")));
    }

    private const long Cancelled = -999;       // NSURLErrorCancelled: another page was asked for first.
    private const long BecameDownload = 102;   // WebKit's "frame load interrupted".

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnFailed(IntPtr self, IntPtr selector, IntPtr view, IntPtr navigation, IntPtr error) => Tell(self, core =>
    {
        if ((long)ObjC.Send(error, "code") is Cancelled or BecameDownload)
            return;
        var asked = ObjC.Words(ObjC.Send(ObjC.Send(error, "userInfo"), "objectForKey:", ObjC.Text("NSErrorFailingURLStringKey")));
        var where = Uri.TryCreate(asked, UriKind.Absolute, out var address) ? address : core.Here() ?? new Uri("about:blank");
        core.Opened?.Invoke(new PageOpened(where, false, 0, "", ObjC.Words(ObjC.Send(error, "localizedDescription")) ?? "The page didn't open."));
    });

    // The site answered: keep its status (404 and the like), which the Mac tells nobody later, and carry on.
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static unsafe void OnAnswer(IntPtr self, IntPtr selector, IntPtr view, IntPtr answer, IntPtr decide)
    {
        Tell(self, core =>
        {
            var response = ObjC.Send(answer, "response");
            if (ObjC.Ask(answer, "isForMainFrame") && ObjC.Knows(response, "statusCode"))
                core.status = (int)ObjC.Send(response, "statusCode");
        });
        // A file the viewer can't draw is downloaded.
        Decide(decide, ObjC.Ask(answer, "canShowMIMEType") ? Allow : Download);
    }

    private const long Leave = 0, Allow = 1, Download = 2;   // WKNavigationActionPolicy and WKNavigationResponsePolicy, which agree.

    private static unsafe void Decide(IntPtr block, long policy) => ((delegate* unmanaged[Cdecl]<IntPtr, long, void>)MacBlock.Function(block))(block, policy);

    // A link marked as a download is one, and an address that isn't a web page's (mail, a phone number) goes to the
    // program it is for, as WebKit does by itself when it isn't asked.
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnGoing(IntPtr self, IntPtr selector, IntPtr view, IntPtr action, IntPtr decide)
    {
        var policy = Allow;
        Tell(self, core =>
        {
            var url = ObjC.Send(ObjC.Send(action, "request"), "URL");
            var scheme = ObjC.Send(url, "scheme");
            if (ObjC.Knows(action, "shouldPerformDownload") && ObjC.Ask(action, "shouldPerformDownload"))
                policy = Download;
            else if (scheme != IntPtr.Zero && !ObjC.Ask(ObjC.Class("WKWebView"), "handlesURLScheme:", scheme)
                && (ObjC.Words(scheme) ?? "").ToLowerInvariant() is not ("http" or "https" or "about" or "blob" or "data" or "file" or "javascript"))
            {
                policy = Leave;
                const int clicked = 0; // WKNavigationTypeLinkActivated
                if (ObjC.Send(action, "navigationType") == clicked)
                    ObjC.Ask(ObjC.Send(ObjC.Class("NSWorkspace"), "sharedWorkspace"), "openURL:", url);
            }
        });
        Decide(decide, policy);
    }

    // The new window has to be given while WebKit waits, and made with the settings it hands over.
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static IntPtr OnNewWindow(IntPtr self, IntPtr selector, IntPtr view, IntPtr settings, IntPtr action, IntPtr features)
    {
        var given = IntPtr.Zero;
        Tell(self, core =>
        {
            var request = ObjC.Send(action, "request");
            if (core.WindowWanted is not { } wanted)
            {
                ObjC.Send(core.view, "loadRequest:", request);
                return;
            }
            var address = Uri.TryCreate(ObjC.Words(ObjC.Send(ObjC.Send(request, "URL"), "absoluteString")), UriKind.Absolute, out var where) ? where : null;
            var window = new MacWebWindow(address, new MacWebCore(settings, core.sharing));
            wanted(window);
            given = window.View;
        });
        return given;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnClosed(IntPtr self, IntPtr selector, IntPtr view) => Tell(self, core => core.CloseWanted?.Invoke());

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnEnded(IntPtr self, IntPtr selector, IntPtr view) => Tell(self, core => core.Trouble?.Invoke(PageTrouble.Stopped));

    // The address changed. While a page loads, that is said by the page starting and finishing.
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnAddress(IntPtr self, IntPtr selector, IntPtr key, IntPtr view, IntPtr change, IntPtr context) => Tell(self, core =>
    {
        if (!ObjC.Ask(core.view, "isLoading") && core.Here() is { } here)
            core.Moved?.Invoke(here);
    });

    // Downloads: they go to the Downloads folder, under a name not used there yet.

    private static readonly ConcurrentDictionary<IntPtr, string> Saving = new();

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnDownload(IntPtr self, IntPtr selector, IntPtr view, IntPtr from, IntPtr download) => Tell(self, core => ObjC.Send(download, "setDelegate:", self));

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static unsafe void OnDownloadName(IntPtr self, IntPtr selector, IntPtr download, IntPtr response, IntPtr suggested, IntPtr answer)
    {
        // Nothing for the place to save it cancels the download.
        var where = IntPtr.Zero;
        Tell(self, core =>
        {
            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
            Directory.CreateDirectory(folder);
            var name = Path.GetFileName(ObjC.Words(suggested) ?? "").TrimStart('.');
            var path = Path.Combine(folder, PageCapture.Free(name.Length == 0 ? "download" : name, n => File.Exists(Path.Combine(folder, n))));
            Saving[download] = path;
            where = ObjC.Send(ObjC.Class("NSURL"), "fileURLWithPath:", ObjC.Text(path));
            core.Downloading?.Invoke(Path.GetFileName(path), core.Here());
        });
        ((delegate* unmanaged[Cdecl]<IntPtr, IntPtr, void>)MacBlock.Function(answer))(answer, where);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnDownloadDone(IntPtr self, IntPtr selector, IntPtr download)
    {
        Saving.TryRemove(download, out var path);
        Tell(self, core => core.Downloaded?.Invoke(path));
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnDownloadFailed(IntPtr self, IntPtr selector, IntPtr download, IntPtr error, IntPtr rest)
    {
        Saving.TryRemove(download, out _);
        Tell(self, core => core.Downloaded?.Invoke(null));
    }

    // What a page asks the person: WebKit shows nothing by itself, and the page waits for the answer.

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static unsafe void OnAlert(IntPtr self, IntPtr selector, IntPtr view, IntPtr message, IntPtr frame, IntPtr answer)
    {
        Tell(self, core => core.Ask(message, cancel: false));
        ((delegate* unmanaged[Cdecl]<IntPtr, void>)MacBlock.Function(answer))(answer);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static unsafe void OnConfirm(IntPtr self, IntPtr selector, IntPtr view, IntPtr message, IntPtr frame, IntPtr answer)
    {
        var yes = false;
        Tell(self, core => yes = core.Ask(message, cancel: true));
        ((delegate* unmanaged[Cdecl]<IntPtr, byte, void>)MacBlock.Function(answer))(answer, yes ? (byte)1 : (byte)0);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static unsafe void OnPrompt(IntPtr self, IntPtr selector, IntPtr view, IntPtr message, IntPtr already, IntPtr frame, IntPtr answer)
    {
        var typed = IntPtr.Zero;
        Tell(self, core =>
        {
            var box = ObjC.Send(ObjC.Alloc("NSTextField"), "initWithFrame:", new ObjC.Rect(0, 0, 280, 24), IntPtr.Zero);
            ObjC.Send(box, "setStringValue:", already == IntPtr.Zero ? ObjC.Text("") : already);
            if (core.Ask(message, cancel: true, box))
                typed = ObjC.Text(ObjC.Words(ObjC.Send(box, "stringValue")) ?? "");
            ObjC.Release(box);
        });
        ((delegate* unmanaged[Cdecl]<IntPtr, IntPtr, void>)MacBlock.Function(answer))(answer, typed);
    }

    private bool Ask(IntPtr message, bool cancel, IntPtr box = default)
    {
        const int firstButton = 1000; // NSAlertFirstButtonReturn
        var alert = ObjC.New("NSAlert");
        ObjC.Send(alert, "setMessageText:", ObjC.Text($"{Here()?.Host} says"));
        ObjC.Send(alert, "setInformativeText:", message);
        ObjC.Send(alert, "addButtonWithTitle:", ObjC.Text("OK"));
        if (cancel)
            ObjC.Send(alert, "addButtonWithTitle:", ObjC.Text("Cancel"));
        if (box != IntPtr.Zero)
            ObjC.Send(alert, "setAccessoryView:", box);
        var picked = ObjC.Send(alert, "runModal");
        ObjC.Release(alert);
        return picked == firstButton;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static unsafe void OnChooseFiles(IntPtr self, IntPtr selector, IntPtr view, IntPtr wanted, IntPtr frame, IntPtr answer)
    {
        var files = IntPtr.Zero;
        Tell(self, core =>
        {
            const int ok = 1; // NSModalResponseOK
            var panel = ObjC.Send(ObjC.Class("NSOpenPanel"), "openPanel");
            ObjC.Send(panel, "setAllowsMultipleSelection:", ObjC.Ask(wanted, "allowsMultipleSelection"));
            ObjC.Send(panel, "setCanChooseDirectories:", ObjC.Ask(wanted, "allowsDirectories"));
            ObjC.Send(panel, "setCanChooseFiles:", true);
            if (ObjC.Send(panel, "runModal") == ok)
                files = ObjC.Send(panel, "URLs");
        });
        ((delegate* unmanaged[Cdecl]<IntPtr, IntPtr, void>)MacBlock.Function(answer))(answer, files);
    }

    /// <summary>Clears what sites kept in this browser: cookies (so every sign-in), their own stores and the cache.</summary>
    public static async Task ForgetAsync()
    {
        ObjC.Load("WebKit");
        var done = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var block = ClearedBlock();
        Waiting[block] = done;
        var store = ObjC.Class("WKWebsiteDataStore");
        ObjC.Send(ObjC.Send(store, "defaultDataStore"), "removeDataOfTypes:modifiedSince:completionHandler:", ObjC.Send(store, "allWebsiteDataTypes"),
            ObjC.Send(ObjC.Class("NSDate"), "distantPast"), block);
        try
        {
            await done.Task;
        }
        finally
        {
            Waiting.TryRemove(block, out _);
            MacBlock.GiveBack(block);
        }
    }

    private static unsafe IntPtr ClearedBlock() => MacBlock.Take((IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, void>)&Cleared);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Cleared(IntPtr block)
    {
        if (Waiting.TryGetValue(block, out var done))
            done.TrySetResult(null);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Answered(IntPtr block, IntPtr result, IntPtr error)
    {
        if (Waiting.TryGetValue(block, out var answer))
            answer.TrySetResult(error != IntPtr.Zero || result == IntPtr.Zero ? null : ObjC.Words(ObjC.Send(result, "description")));
    }

    private const ulong KeyDown = 1 << 10;     // NSEventMaskKeyDown
    private const ulong Shift = 1 << 17, Control = 1 << 18, Option = 1 << 19, Command = 1 << 20;
    private const int TabKey = 48;
    private static bool watchingKeys;

    // A page with the keyboard gets every key itself, so the shortcuts of the window round it, and copy and paste,
    // which a Mac expects from an Edit menu, are looked for on the way in. One watch serves every page.
    private static unsafe void WatchKeys()
    {
        if (watchingKeys)
            return;
        watchingKeys = true;
        ObjC.Send(ObjC.Class("NSEvent"), "addLocalMonitorForEventsMatchingMask:handler:", (IntPtr)KeyDown,
            MacBlock.Take((IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr>)&OnKey));
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static IntPtr OnKey(IntPtr block, IntPtr key)
    {
        var taken = false;
        try
        {
            var focus = ObjC.Send(ObjC.Send(key, "window"), "firstResponder");
            if (ObjC.Knows(focus, "isDescendantOf:"))
                foreach (var core in Listening.Values)
                    if (core.view != IntPtr.Zero && ObjC.Ask(focus, "isDescendantOf:", core.view))
                    {
                        taken = core.Pressed(key);
                        break;
                    }
        }
#pragma warning disable CA1031 // Nothing may be thrown back into the Mac's own code.
        catch (Exception e)
#pragma warning restore CA1031
        {
            System.Diagnostics.Trace.WriteLine(e);
        }
        return taken ? IntPtr.Zero : key;
    }

    private bool Pressed(IntPtr key)
    {
        var held = (ulong)ObjC.Send(key, "modifierFlags") & (Shift | Control | Option | Command);
        var letter = (int)(ObjC.Send(key, "keyCode") & 0xFFFF) == TabKey ? "Tab" : (ObjC.Words(ObjC.Send(key, "charactersIgnoringModifiers")) ?? "").ToUpperInvariant();
        if (MacKeys.Edit(letter, held == Command, held == (Command | Shift)) is { } edit)
        {
            ObjC.Send(ObjC.Send(ObjC.Class("NSApplication"), "sharedApplication"), "sendAction:to:from:", ObjC.Selector(edit), IntPtr.Zero, IntPtr.Zero);
            return true;
        }
        if (MacKeys.Window(letter, held == Command, held == (Command | Shift), held == Control, held == (Control | Shift)) is not { } shortcut || Shortcut is not { } told)
            return false;
        told(shortcut);
        return true;
    }

    private void SayTitle()
    {
        if (Title is { Length: > 0 } title)
            Titled?.Invoke(title);
    }

    /// <summary>
    /// Closes the page and ends its process. Left alone, WebKit keeps the process for up to half an hour in case the
    /// site is opened again. Its two shared ones (network and drawing) are small and end with the app.
    /// </summary>
    public void Dispose()
    {
        if (view == IntPtr.Zero)
            return;
        var going = view;
        view = IntPtr.Zero;
        Listening.TryRemove(listener, out _);
        ObjC.Send(going, "stopLoading");
        ObjC.Send(going, "setNavigationDelegate:", IntPtr.Zero);
        ObjC.Send(going, "setUIDelegate:", IntPtr.Zero);
        ObjC.Send(going, "removeObserver:forKeyPath:", listener, ObjC.Text("URL"));
        ObjC.Send(going, "removeFromSuperview");
        // Not in Apple's published list, so asked for first: without them the page still closes, only its process stays a while.
        sharing.Open--;
        foreach (var end in sharing.Open == 0 ? new[] { "_killWebContentProcess", "_close" } : ["_close"])
        {
            if (ObjC.Ask(going, "respondsToSelector:", ObjC.Selector(end)))
                ObjC.Send(going, end);
        }
        ObjC.Release(going);
        ObjC.Release(listener);
    }
}

/// <summary>A window a page in WebKit asked for: already made, as WebKit wants it at once, and waiting for a tab to show it.</summary>
[SupportedOSPlatform("macos")]
public sealed class MacWebWindow : WantedWindow
{
    private MacWebCore? core;
    private bool taken;

    internal MacWebWindow(Uri? address, MacWebCore core) : base(address) => this.core = core;

    /// <summary>The Mac's own view of it, or zero once refused.</summary>
    internal IntPtr View => core?.View ?? IntPtr.Zero;

    /// <summary>The page, for whoever shows it to hold and close. Null when it was refused.</summary>
    public MacWebCore? Take()
    {
        taken = true;
        return core;
    }

    public override void Refuse()
    {
        if (taken)
            return;
        core?.Dispose();
        core = null;
    }
}
