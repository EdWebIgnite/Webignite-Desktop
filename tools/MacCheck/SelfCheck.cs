using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text;
using Webignite.Core.Web;

namespace MacCheck;

/// <summary>
/// Tries the browser without a person: a page of our own says how wide it was laid out and what it was told the
/// browser is, for a few devices. Writes report.txt and a picture of the screen for each, and gives 0 when all is well.
/// </summary>
internal static class SelfCheck
{
    public static async Task<int> RunAsync(TrialWindow window, string folder)
    {
        Directory.CreateDirectory(folder);
        var report = new StringBuilder();
        var failed = 0;
        void Say(bool ok, string what)
        {
            report.AppendLine((ok ? "ok    " : "FAIL  ") + what);
            Console.WriteLine((ok ? "ok    " : "FAIL  ") + what);
            if (!ok)
                failed++;
        }
        try
        {
            await ComputerCheck.RunAsync(Say);

            using var site = new HttpListener();
            var home = "http://localhost:18765/";
            site.Prefixes.Add(home);
            site.Start();
            _ = Serve(site);
            var core = window.Page.Core;

            foreach (var (name, turned) in new[] { ("iPhone 16", false), ("iPhone 16", true), ("Samsung Galaxy S24", false), ("iPad Air", false), ("Desktop", false), (null, false) })
            {
                window.Pick(name, turned);
                await Task.Delay(400);
                var page = await OpenAsync(window, new Uri(home));
                var label = (name ?? "Fit the window") + (turned ? " sideways" : "");
                Say(page is { Ok: true, Status: 200, Title: "Trial page" }, $"{label}: page opened ({page?.Status}, \"{page?.Title}\", {page?.Problem})");
                var width = await core.AskPageAsync("window.innerWidth");
                var agent = await core.AskPageAsync("navigator.userAgent") ?? "";
                var sent = await core.AskPageAsync("document.getElementById('sent').textContent") ?? "";
                var points = await core.AskPageAsync("navigator.maxTouchPoints + ' touch, density ' + window.devicePixelRatio + ', layout ' + getComputedStyle(document.getElementById('which'), '::after').content");
                if (Devices.All.FirstOrDefault(d => d.Name == name) is { } device)
                {
                    var wanted = device.Screen(turned).Width;
                    Say(int.TryParse(width, NumberStyles.Integer, CultureInfo.InvariantCulture, out var got) && Math.Abs(got - wanted) <= 12, $"{label}: laid out {width} wide, wanted {wanted} ({window.SizeNow})");
                    if (device.UserAgent.Length > 0)
                        Say(agent == device.UserAgent && sent == device.UserAgent, $"{label}: the site is told \"{sent}\"");
                }
                report.AppendLine($"      {label}: {points}; {agent}");
                await PictureAsync(folder, label);
            }

            window.Pick(null, false);
            var gone = await OpenAsync(window, new Uri(home + "missing"));
            Say(gone is { Ok: false, Status: 404 }, $"a missing page is a 404 ({gone?.Status}, {gone?.Problem})");
            var nowhere = await OpenAsync(window, new Uri("http://nothing-here.invalid/"));
            Say(nowhere is { Ok: false }, $"an address that isn't there fails ({nowhere?.Problem})");
            await OpenAsync(window, new Uri(home));
            var next = Next(window);
            await core.AskPageAsync("document.getElementById('new').click()");
            var second = await next;
            Say(second?.Address.AbsolutePath == "/second", $"a link for a new window opens here ({second?.Address})");
            next = Next(window);
            Say(core.Step(-1), "Back can be pressed");
            Say((await next)?.Address.AbsolutePath == "/", "Back goes to the first page");

            Uri? moved = null;
            void Moved(Uri address) => moved = address;
            core.Moved += Moved;
            await core.AskPageAsync("history.pushState({}, '', '/menu')");
            await UntilAsync(() => moved is not null);
            core.Moved -= Moved;
            Say(moved?.AbsolutePath == "/menu", $"an address that changes without loading is told ({moved})");

            // A window a page asks for: kept by whoever listens, with its way back to the page that asked.
            Webignite.Tools.Web.MacWebCore? child = null;
            void Wanted(WantedWindow asked) => child = (asked as Webignite.Tools.Web.MacWebWindow)?.Take();
            core.WindowWanted += Wanted;
            await core.AskPageAsync("document.getElementById('open').click()");
            await UntilAsync(() => child is not null);
            core.WindowWanted -= Wanted;
            string? opener = null;
            var closed = false;
            if (child is not null)
            {
                child.CloseWanted += () => closed = true;
                for (var i = 0; i < 20 && opener is not "true"; i++)
                {
                    await Task.Delay(250);
                    opener = await child.AskPageAsync("String(location.pathname === '/second' && window.opener !== null)");
                }
                await child.AskPageAsync("window.close()");
                await UntilAsync(() => closed);
                child.Dispose();
            }
            Say(opener == "true", $"a window a page asked for keeps its way back to the page ({opener ?? "no window"})");
            Say(closed, "that window can say it is done");
            var still = await core.AskPageAsync("document.title");
            Say(still == "Trial page", $"the page that asked for it carries on once it is closed ({still ?? "no answer"})");

            // A file: it goes to Downloads and the page stays.
            string? naming = null, saved = null;
            var ended = false;
            PageOpened? wrong = null;
            void Named(string name, Uri? still) => naming = name;
            void Ended(string? path) => (saved, ended) = (path, true);
            void Opened(PageOpened page) => wrong = page;
            core.Downloading += Named;
            core.Downloaded += Ended;
            core.Opened += Opened;
            await core.AskPageAsync("document.getElementById('file').click()");
            await UntilAsync(() => ended);
            core.Downloading -= Named;
            core.Downloaded -= Ended;
            core.Opened -= Opened;
            Say(naming?.StartsWith("ignis-check", StringComparison.Ordinal) == true && File.Exists(saved) && wrong is null, $"a file is downloaded and is no failed page ({naming ?? "never started"}, {saved ?? (ended ? "failed" : "never ended")}, {wrong?.Problem})");
            if (saved is not null)
                File.Delete(saved);

            await Webignite.Tools.Web.MacWebCore.ForgetAsync();
            Say(true, "what sites keep can be cleared");

            foreach (var address in new[] { "https://www.webignite.co.za/", "https://en.wikipedia.org/wiki/Cape_Town" })
            {
                window.Pick("iPhone 16", false);
                var page = await OpenAsync(window, new Uri(address));
                await Task.Delay(2500);
                // Other people's sites may be down or turn robots away, so this only goes in the report.
                report.AppendLine($"      {address} as a phone: {page?.Status}, {page?.Address}, {page?.Problem}, {await core.AskPageAsync("window.innerWidth + ' wide, page ' + document.documentElement.scrollWidth")}");
                await PictureAsync(folder, new Uri(address).Host);
            }

            var before = Processes();
            window.Page.Core.Dispose();
            await Task.Delay(TimeSpan.FromSeconds(10));
            var after = Processes();
            // The list is of the whole Mac, and its own programs start page processes when they like, so only the ones
            // that were there before count: how many of those are left.
            var were = Pages(before);
            var left = were.Intersect(Pages(after)).Count();
            Say(left < were.Count, $"closing the page ends its process ({were.Count} page processes before, {left} of them left after)");
            report.AppendLine($"      WebKit's processes before closing the page:\n{before}\n      and 10 s after:\n{after}");
        }
#pragma warning disable CA1031 // Whatever went wrong belongs in the report.
        catch (Exception e)
#pragma warning restore CA1031
        {
            Say(false, e.ToString());
        }
        await File.WriteAllTextAsync(Path.Combine(folder, "report.txt"), report.ToString());
        return failed == 0 ? 0 : 1;
    }

    private static async Task UntilAsync(Func<bool> done)
    {
        for (var i = 0; i < 100 && !done(); i++)
            await Task.Delay(100);
    }

    private static Task<PageOpened?> Next(TrialWindow window)
    {
        var opened = new TaskCompletionSource<PageOpened?>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Done(PageOpened page)
        {
            window.Page.Core.Opened -= Done;
            opened.TrySetResult(page);
        }
        window.Page.Core.Opened += Done;
        return Task.WhenAny(opened.Task, Task.Delay(TimeSpan.FromSeconds(30))).ContinueWith(_ => opened.Task.IsCompleted ? opened.Task.Result : null, TaskScheduler.Default);
    }

    private static Task<PageOpened?> OpenAsync(TrialWindow window, Uri address)
    {
        var next = Next(window);
        window.Page.Core.Open(address);
        return next;
    }

    // The numbers of the processes that draw a page.
    private static HashSet<string> Pages(string processes) => [.. processes.Split('\n')
        .Where(l => l.Contains("WebKit.WebContent", StringComparison.Ordinal)).Select(l => l.Trim().Split(' ')[0])];

    private static string Processes()
    {
        using var ps = Process.Start(new ProcessStartInfo("/bin/ps", ["-axo", "pid,rss,time,comm"]) { RedirectStandardOutput = true })!;
        return string.Join('\n', ps.StandardOutput.ReadToEnd().Split('\n').Where(l => l.Contains("WebKit", StringComparison.Ordinal))
            .Select(l => "        " + l[..Math.Min(l.Length, 28)].Trim() + " " + l.Split('/')[^1]));
    }

    private static async Task PictureAsync(string folder, string name)
    {
        using var camera = Process.Start("screencapture", ["-x", Path.Combine(folder, name + ".png")]);
        await camera.WaitForExitAsync();
    }

    private static async Task Serve(HttpListener site)
    {
        while (site.IsListening)
        {
            HttpListenerContext asked;
            try
            {
                asked = await site.GetContextAsync();
            }
            catch (Exception e) when (e is HttpListenerException or ObjectDisposedException)
            {
                return;
            }
            var path = asked.Request.Url?.AbsolutePath;
            if (path == "/ignis-check.zip")
            {
                asked.Response.ContentType = "application/zip";
                asked.Response.AddHeader("Content-Disposition", "attachment; filename=\"ignis-check.zip\"");
                await asked.Response.OutputStream.WriteAsync(new byte[] { 0x50, 0x4B, 5, 6, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 });
                asked.Response.Close();
                continue;
            }
            asked.Response.StatusCode = path is "/" or "/second" ? 200 : 404;
            asked.Response.ContentType = "text/html; charset=utf-8";
            var body = Encoding.UTF8.GetBytes($$$"""
                <!doctype html><html><head><title>Trial page</title><meta name="viewport" content="width=device-width, initial-scale=1">
                <style>body{font:16px sans-serif;margin:0;padding:16px} #which::after{content:"desktop"} @media(max-width:1100px){#which::after{content:"tablet"} body{background:#e8f0ff}}
                @media(max-width:600px){#which::after{content:"phone"} body{background:#e8ffe8}}</style></head>
                <body><h1>This is the <span id="which"></span> layout</h1><p id="sent">{{{WebUtility.HtmlEncode(asked.Request.UserAgent ?? "")}}}</p>
                <p><a id="new" target="_blank" href="/second">A link for a new window</a></p>
                <p><a id="open" href="#" onclick="window.open('/second'); return false">A window</a> <a id="file" href="/ignis-check.zip">A file</a></p></body></html>
                """);
            await asked.Response.OutputStream.WriteAsync(body);
            asked.Response.Close();
        }
    }
}
