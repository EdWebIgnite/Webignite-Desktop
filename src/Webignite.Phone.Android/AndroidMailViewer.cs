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
/// Scripts are off and links open in the phone's browser. Starting one takes the phone a while, so one is made ahead
/// once Ignis has settled (<see cref="Ready"/>) and used again for each mail: emptied when a mail closes, and out of sight
/// until the next mail's own words are in it, so nothing of the mail before is ever seen. It is freed when the app
/// closes, and when the phone wants the memory while Ignis is out of sight (<see cref="LetGo"/>).
/// </summary>
internal sealed class AndroidMailViewer(Context context, Action<Uri> openLink) : IMailViewer
{
    // The one kept between mails, with the screen it was made for: Android ties it to that.
    private static (Context For, bool Dark, WebView Web)? kept;

    // Ignis's own light or dark, which needn't be the phone's.
    private static bool IsDark => Avalonia.Application.Current?.ActualThemeVariant == Avalonia.Styling.ThemeVariant.Dark;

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
            kept = (context, IsDark, Make(context));
    }

    // A mail was closed: its viewer is emptied and kept for the next one, unless one is kept already (two mails were
    // open, one over the other) or the screen it belongs to has gone.
    private static void GiveBack(Context context, WebView web)
    {
        (web.Parent as ViewGroup)?.RemoveView(web);
        if (kept is not null || MainActivity.Showing is not { IsFinishing: false } showing || showing != context)
        {
            End(web);
            return;
        }
        web.Animate()?.Cancel();
        web.StopLoading();
        web.SetWebViewClient(new Spare());
        web.LoadUrl("about:blank");
        web.ClearHistory();
        (web.Alpha, web.TranslationX) = (1, 0);
        kept = (context, IsDark, web);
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
        // Made for another screen, or before Ignis was switched between light and dark.
        if (kept is not { } spare || spare.For != context || spare.Dark != IsDark)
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
        // In the dark look a mail is darkened as Gmail does it: the viewer does that itself for a mail that brings no dark
        // colours of its own, when it is made under a dark theme and allowed to (Android 13 and newer).
        var dark = IsDark;
        var web = new WebView(new ContextThemeWrapper(context, dark ? global::Android.Resource.Style.ThemeDeviceDefault : global::Android.Resource.Style.ThemeDeviceDefaultLight));
        // What is behind shows until the mail is in: the page's own colour, not a flash of white.
        web.SetBackgroundColor(global::Android.Graphics.Color.Transparent);
        var settings = web.Settings;
        if (OperatingSystem.IsAndroidVersionAtLeast(33))
            settings.AlgorithmicDarkeningAllowed = dark;
        else
        {
            // Android 10 to 12 darken a page only when told to; left alone, a mail with no colours of its own would be
            // black writing on the dark look's page.
#pragma warning disable CA1422, CS0618
            settings.ForceDark = dark ? global::Android.Webkit.ForceDarkMode.On : global::Android.Webkit.ForceDarkMode.Off;
#pragma warning restore CA1422, CS0618
        }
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
        private FrameLayout? holder;
        // Whether this mail's words have been in the viewer yet, and a count that tells a late answer from a current one.
        private bool shownOnce;
        private int showing;
#if TRYOUT
        private readonly System.Diagnostics.Stopwatch asked = new();
#endif

        /// <summary>
        /// Does what the screen around it does (<see cref="ScreenChange"/>), with Android's own animation as Ignis can't
        /// paint this view: out of sight while the screen before fades out and then fading in, or fading out with its own.
        /// </summary>
        public void Move(ScreenMove? how)
        {
            move = how;
            moving?.Cancel();
            moving = null;
            if (holder is not { } view)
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
#if TRYOUT
            if (!shownOnce)
                asked.Restart();
#endif
            if (!shownOnce)
            {
                // Used for the mail before: out of sight until this one's words are in it, or after a moment whatever
                // the viewer says, so a mail is never left blank.
                web.Alpha = 0;
                var mine = ++showing;
                new Handler(Looper.MainLooper!).PostDelayed(() =>
                {
                    if (mine == showing)
                        Shown();
                }, 700);
            }
            web.LoadDataWithBaseURL(null, PhoneMailPage.For(html), "text/html", "utf-8", null);
        }

        public void Free()
        {
            if (web is not { } used)
                return;
            moving?.Cancel();
            moving = null;
            showing++;
            web = null;
            holder = null;
            frame = null;
            GiveBack(context, used);
        }

        // Android stopped the viewer's process with this mail open: a new one shows it again.
        private void Renew()
        {
            if (web is not { } gone || frame is null)
                return;
            End(gone);
            Fill(frame);
        }

        // The frame is Avalonia's to place; the holder moves and fades with the screen; the viewer in it stays out of
        // sight until this mail's own words are in it.
        private void Fill(FrameLayout into)
        {
            var all = new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent);
            web = Take(context);
            web.SetWebViewClient(new Links(openLink, Renew, Shown));
            (web.Alpha, web.TranslationX) = (1, 0);
            holder = new FrameLayout(context);
            into.RemoveAllViews();
            into.AddView(holder, all);
            holder.AddView(web, all);
            shownOnce = false;
            Load();
            Move(move);
        }

        // The viewer says the page just loaded is the one it draws from now on: whatever was in it before is gone.
        private void Shown()
        {
#if TRYOUT
            // For the emulated phone's check: how long a mail's words take, which a picture of the screen can't time.
            if (!shownOnce)
                global::Android.Util.Log.Info("IgnisTryOut", $"Words after {asked.ElapsedMilliseconds} ms");
#endif
            showing++;
            shownOnce = true;
            web?.Animate()?.Alpha(1)?.SetDuration(90)?.Start();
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
    private sealed class Links(Action<Uri> openLink, Action renew, Action shown) : WebViewClient
    {
        public override void OnPageCommitVisible(WebView? view, string? url)
        {
            base.OnPageCommitVisible(view, url);
            shown();
        }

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
