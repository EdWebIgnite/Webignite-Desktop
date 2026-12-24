using Android.Content;
using Android.Webkit;
using Avalonia.Android;
using Avalonia.Controls;
using Avalonia.Platform;

namespace Webignite.Phone.Android;

/// <summary>
/// A mail shown in Android System WebView, the viewer Gmail and Outlook use on Android, so it adds nothing to the app.
/// Scripts are off and links open in the phone's browser. Freed when the reader closes.
/// </summary>
internal sealed class AndroidMailViewer(Context context, Action<Uri> openLink) : IMailViewer
{
    private readonly Host host = new(context, openLink);

    public Control View => host;

    public void Show(string html, bool pictures) => host.Show(html, pictures);

    public void Dispose() => host.Free();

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
            web?.StopLoading();
            web?.Destroy();
            web?.Dispose();
            web = null;
        }

        public void Dispose() => Free();

        protected override IPlatformHandle CreateNativeControlCore(IPlatformHandle parent)
        {
            web = new WebView(context);
            var settings = web.Settings;
            settings.JavaScriptEnabled = false;
            settings.AllowFileAccess = false;
            settings.AllowContentAccess = false;
            settings.LoadWithOverviewMode = true;
            settings.UseWideViewPort = true;
            settings.BuiltInZoomControls = true;
            settings.DisplayZoomControls = false;
            web.SetWebViewClient(new Links(openLink));
            Load();
            return new AndroidViewControlHandle(web);
        }

        protected override void DestroyNativeControlCore(IPlatformHandle control)
        {
            Free();
            base.DestroyNativeControlCore(control);
        }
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
