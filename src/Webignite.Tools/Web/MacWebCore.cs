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

    public MacWebCore()
    {
        ObjC.Load("WebKit");
        var settings = ObjC.New("WKWebViewConfiguration");
        view = ObjC.Send(ObjC.Alloc("WKWebView"), "initWithFrame:configuration:", new ObjC.Rect(0, 0, 100, 100), settings);
        ObjC.Release(settings);
        if (view == IntPtr.Zero)
            throw new WebEngineException("The Mac's web viewer didn't start.");
        listener = ObjC.Send(ListenerClass(), "new");
        Listening[listener] = this;
        WatchKeys();
        ObjC.Send(view, "setNavigationDelegate:", listener);
        ObjC.Send(view, "setUIDelegate:", listener);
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
        // 1 is "show it", 0 "leave it": a file the viewer can't draw is left, as this browser saves nothing.
        ((delegate* unmanaged[Cdecl]<IntPtr, long, void>)MacBlock.Function(decide))(decide, ObjC.Ask(answer, "canShowMIMEType") ? 1 : 0);
    }

    // A link that wants a new window opens here instead: there is only this one.
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static IntPtr OnNewWindow(IntPtr self, IntPtr selector, IntPtr view, IntPtr settings, IntPtr action, IntPtr features)
    {
        Tell(self, core => ObjC.Send(core.view, "loadRequest:", ObjC.Send(action, "request")));
        return IntPtr.Zero;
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
        ObjC.Send(going, "removeFromSuperview");
        // Not in Apple's published list, so asked for first: without them the page still closes, only its process stays a while.
        foreach (var end in new[] { "_killWebContentProcess", "_close" })
        {
            if (ObjC.Ask(going, "respondsToSelector:", ObjC.Selector(end)))
                ObjC.Send(going, end);
        }
        ObjC.Release(going);
        ObjC.Release(listener);
    }
}
