using Android.Animation;
using Android.App;
using Android.Content;
using Android.OS;
using Android.Views;
using Android.Views.Animations;
using Android.Webkit;
using Android.Widget;
using Avalonia.Android;
using Avalonia.Controls;
using Avalonia.Platform;
using Webignite.Phone.Controls;

namespace Webignite.Phone.Android;

/// <summary>
/// A mail shown in Android System WebView, the viewer Gmail and Outlook use on Android, so it adds nothing to the app.
/// Scripts are off and links open in the phone's browser. Starting one takes the phone a while, so one is always made
/// ahead (<see cref="Ready"/>): once Ignis has settled, and again after a mail is closed. Each mail has one of its own,
/// so nothing of the mail before is ever in it. The spare is freed when the app closes, and when the phone wants
/// the memory while Ignis is out of sight (<see cref="LetGo"/>).
/// </summary>
internal sealed class AndroidMailViewer(Context context, Action<Uri> openLink) : IMailViewer
{
    // The one made ahead, with the screen it was made for: Android ties it to that.
    private static (Context For, WebView Web)? kept;

    private readonly Host host = new(context, openLink);

    public Control View => host;

    public void Show(string html, bool pictures) => host.Show(html, pictures);

    public void Arrive(double fromX, TimeSpan takes) => host.Move(new ScreenMove(true, fromX, takes));

    public void Leave(double toX, TimeSpan takes) => host.Move(new ScreenMove(false, toX, takes));

    public void Rest() => host.Move(null);

    public void Dispose() => host.Free();

    /// <summary>Starts the viewer ahead of the first mail, when the screen has nothing else to do.</summary>
    public static void Ready(Context context)
    {
        if (kept is null)
            kept = (context, Make(context));
    }

    // After the screen has moved back to the list and has nothing else to do, so it isn't felt.
    private static void ReadySoon(Context context) => new Handler(Looper.MainLooper!).PostDelayed(() => Looper.MyQueue().AddIdleHandler(new WhenIdle(() =>
    {
        if (MainActivity.Showing is { IsFinishing: false } showing && showing == context)
            Ready(context);
    })), 600);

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

    private static void End(WebView web)
    {
        (web.Parent as ViewGroup)?.RemoveView(web);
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
        web.SetWebViewClient(new Spare());
        return web;
    }

    /// <summary>
    /// Android stops the viewers' own process when it's short of memory. Not answered for, that ends Ignis with it; the
    /// spare is let go of instead, and the next mail starts a new one.
    /// </summary>
    private sealed class Spare : WebViewClient
    {
        public override bool OnRenderProcessGone(WebView? view, RenderProcessGoneDetail? detail)
        {
            if (kept is { } spare && spare.Web == view)
                LetGo();
            return true;
        }
    }

    private sealed class Host(Context context, Action<Uri> openLink) : NativeControlHost, IDisposable
    {
        private WebView? web;
        private FrameLayout? frame;
        private string? html;
        private bool pictures;
        // How its screen is moving, kept for a viewer that is only made a moment later.
        private ScreenMove? move;
        private Animator? moving;

        /// <summary>
        /// Does what the screen around it does (<see cref="ScreenChange"/>), with Android's own animation as Ignis can't
        /// paint this view: out of sight while the screen before fades out and then fading in, or fading out with its own.
        /// </summary>
        public void Move(ScreenMove? how)
        {
            move = how;
            moving?.Cancel();
            moving = null;
            if (web is not { } view)
                return;
            if (how is null)
            {
                (view.Alpha, view.TranslationX) = (1, 0);
                return;
            }
            var x = (float)(how.X * (context.Resources?.DisplayMetrics?.Density ?? 1));
            var all = (long)how.Takes.TotalMilliseconds;
            var through = (long)(all * ScreenChange.Through);
            if (how.Arriving)
                (view.Alpha, view.TranslationX) = (0, x);
            var fade = ObjectAnimator.OfFloat(view, "alpha", view.Alpha, how.Arriving ? 1 : 0)!;
            fade.StartDelay = how.Arriving ? through : 0;
            fade.SetDuration(how.Arriving ? all - through : through);
            fade.SetInterpolator(how.Arriving ? new DecelerateInterpolator(1.5f) : new AccelerateInterpolator());
            var slide = ObjectAnimator.OfFloat(view, "translationX", view.TranslationX, how.Arriving ? 0 : x)!;
            slide.SetDuration(all);
            slide.SetInterpolator(new PathInterpolator(0.2f, 0, 0, 1));
            var both = new AnimatorSet();
            both.PlayTogether(fade, slide);
            both.Start();
            moving = both;
        }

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
            moving?.Cancel();
            moving = null;
            web = null;
            frame = null;
            End(used);
            ReadySoon(context);
        }

        // Android stopped the viewer's process with this mail open: a new one shows it again.
        private void Renew()
        {
            if (web is not { } gone || frame is null)
                return;
            End(gone);
            Fill(frame);
        }

        private void Fill(FrameLayout into)
        {
            web = Take(context);
            web.SetWebViewClient(new Links(openLink, Renew));
            // One used before comes back as it was left.
            (web.Alpha, web.TranslationX) = (1, 0);
            into.AddView(web, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
            Load();
            Move(move);
        }

        public void Dispose() => Free();

        protected override IPlatformHandle CreateNativeControlCore(IPlatformHandle parent)
        {
            // Avalonia ends the view it is given once this leaves the screen, so it gets a frame, and the viewer inside
            // is taken out and ended first.
            frame = new FrameLayout(context);
            Fill(frame);
            return new AndroidViewControlHandle(frame);
        }

        // Before the frame goes, as what is still inside would go with it.
        protected override void DestroyNativeControlCore(IPlatformHandle control) => Free();
    }

    /// <summary>A tapped link goes to the phone's browser, never inside the mail.</summary>
    private sealed class Links(Action<Uri> openLink, Action renew) : WebViewClient
    {
        public override bool OnRenderProcessGone(WebView? view, RenderProcessGoneDetail? detail)
        {
            renew();
            return true;
        }

        public override bool ShouldOverrideUrlLoading(WebView? view, IWebResourceRequest? request)
        {
            if (request?.Url?.ToString() is { } link && Uri.TryCreate(link, UriKind.Absolute, out var uri))
                openLink(uri);
            return true;
        }
    }
}
