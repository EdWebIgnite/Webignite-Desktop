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
            Block.GiveBack(block);
        }
    }

    private static unsafe IntPtr AnswerBlock() => Block.Take(&Answered);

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
        var ok = core.status < 400;
        core.Opened?.Invoke(new PageOpened(here, ok, core.status, core.Title, ok ? "" : PageCapture.Problem(core.status, "")));
    });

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
        ((delegate* unmanaged[Cdecl]<IntPtr, long, void>)Block.Function(decide))(decide, ObjC.Ask(answer, "canShowMIMEType") ? 1 : 0);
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

    private void SayTitle()
    {
        if (Title is { Length: > 0 } title)
            Titled?.Invoke(title);
    }

    /// <summary>Closes the page. WebKit's processes for it exit by themselves a moment later.</summary>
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
        ObjC.Release(going);
        ObjC.Release(listener);
    }

    /// <summary>A "block", the Mac's way of handing over a function to call later: a small piece of memory with the function in it.</summary>
    private static unsafe class Block
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct Layout
        {
            public IntPtr Type;
            public int Flags;
            public int Reserved;
            public IntPtr Function;
            public IntPtr About;
            public nuint AboutReserved;
            public nuint AboutSize;
        }

        private const int IsGlobal = 1 << 28; // Never copied or freed by the Mac: it stays ours.

        // Kept for the next question rather than freed: the Mac may still look at one just after calling it.
        private static readonly ConcurrentBag<IntPtr> Spare = [];

        public static void GiveBack(IntPtr block) => Spare.Add(block);

        public static IntPtr Take(delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, void> function)
        {
            if (Spare.TryTake(out var spare))
            {
                ((Layout*)spare)->Function = (IntPtr)function;
                return spare;
            }
            var made = (Layout*)NativeMemory.AllocZeroed((nuint)sizeof(Layout));
            made->Type = NativeLibrary.GetExport(NativeLibrary.Load("/usr/lib/libSystem.B.dylib"), "_NSConcreteGlobalBlock");
            made->Flags = IsGlobal;
            made->Function = (IntPtr)function;
            made->AboutSize = 32;
            made->About = (IntPtr)(&made->AboutReserved);
            return (IntPtr)made;
        }

        public static IntPtr Function(IntPtr block) => ((Layout*)block)->Function;
    }
}
