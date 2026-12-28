using Android.App;
using Android.Content;
using Android.Views;
using Android.Webkit;
using Android.Widget;
using Avalonia.Android;
using Avalonia.Controls;
using Avalonia.Platform;

namespace Webignite.Phone.Android;

/// <summary>
/// A mail shown in Android System WebView, the viewer Gmail and Outlook use on Android, so it adds nothing to the app.
/// Scripts are off and links open in the phone's browser. Starting one takes the phone a while, so it is started once
/// Ignis has settled (<see cref="Ready"/>), and the next mail uses the same one again, emptied in between. It is freed
/// when the app closes, and when the phone wants the memory while Ignis is out of sight (<see cref="LetGo"/>).
/// </summary>
internal sealed class AndroidMailViewer(Context context, Action<Uri> openLink) : IMailViewer
{
    // The one not in use now, with the screen it was made for: Android ties it to that.
    private static (Context For, WebView Web)? kept;

    private readonly Host host = new(context, openLink);

    public Control View => host;

    public void Show(string html, bool pictures) => host.Show(html, pictures);

    public void Dispose() => host.Free();

    /// <summary>Starts the viewer ahead of the first mail, when the screen has nothing else to do.</summary>
    public static void Ready(Context context)
    {
        if (kept is null)
            kept = (context, Make(context));
    }

    public static void LetGo()
    {
        if (kept is not { } spare)
            return;
        kept = null;
        End(spare.Web);
    }

    private static WebView Take(Context context)
    {
        if (kept is not { } spare || spare.For != context)
        {
            LetGo();
            return Make(context);
        }
        kept = null;
        return spare.Web;
    }

    private static void GiveBack(Context context, WebView web)
    {
        (web.Parent as ViewGroup)?.RemoveView(web);
        web.StopLoading();
        web.SetWebViewClient(new WebViewClient());
        if (kept is not null || context is Activity { IsDestroyed: true } or Activity { IsFinishing: true })
        {
            End(web);
            return;
        }
        // Emptied, so the next mail never starts with a glimpse of this one, and nothing of it is kept.
        web.Settings.BlockNetworkLoads = true;
        web.LoadUrl("about:blank");
        web.ClearHistory();
        web.ClearCache(false);
        kept = (context, web);
    }

    private static void End(WebView web)
    {
        web.StopLoading();
        web.Destroy();
        web.Dispose();
    }

    private static WebView Make(Context context)
    {
        var web = new WebView(context);
        var settings = web.Settings;
        settings.JavaScriptEnabled = false;
        settings.AllowFileAccess = false;
        settings.AllowContentAccess = false;
        settings.LoadWithOverviewMode = true;
        settings.UseWideViewPort = true;
        settings.BuiltInZoomControls = true;
        settings.DisplayZoomControls = false;
        settings.BlockNetworkLoads = true;
        return web;
    }

    private sealed class Host(Context context, Action<Uri> openLink) : NativeControlHost, IDisposable
    {
        private WebView? web;
        private string? html;
        private bool pictures;

        public void Show(string shown, bool allowPictures)
        {
            html = shown;
            pictures = allowPictures;
            Load();
        }

        // Whatever the mail holds, nothing is fetched for it until its pictures are asked for. Links still open: they
        // go to the phone's browser.
        private void Load()
        {
            if (web is null || html is null)
                return;
            web.Settings.BlockNetworkLoads = !pictures;
            web.LoadDataWithBaseURL(null, html, "text/html", "utf-8", null);
        }

        public void Free()
        {
            if (web is not { } used)
                return;
            web = null;
            GiveBack(context, used);
        }

        public void Dispose() => Free();

        protected override IPlatformHandle CreateNativeControlCore(IPlatformHandle parent)
        {
            web = Take(context);
            web.SetWebViewClient(new Links(openLink));
            Load();
            // Avalonia ends the view it is given once this leaves the screen, so it gets a frame of its own each time
            // and the viewer inside is taken out first, for the next mail.
            var frame = new FrameLayout(context);
            frame.AddView(web, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
            return new AndroidViewControlHandle(frame);
        }

        // Before the frame goes, as what is still inside would go with it.
        protected override void DestroyNativeControlCore(IPlatformHandle control) => Free();
    }

    /// <summary>A tapped link goes to the phone's browser, never inside the mail.</summary>
    private sealed class Links(Action<Uri> openLink) : WebViewClient
    {
        public override bool ShouldOverrideUrlLoading(WebView? view, IWebResourceRequest? request)
        {
            if (request?.Url?.ToString() is { } link && Uri.TryCreate(link, UriKind.Absolute, out var uri))
                openLink(uri);
            return true;
        }
    }
}
