using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Webignite.Core.Tools;
using Webignite.Core.Web;
using Webignite.Desktop.ViewModels;
using Webignite.Desktop.Views;
using Webignite.Desktop.Web;

namespace Webignite.Desktop.Tests;

/// <summary>The Tools finds of the second pass in docs/bug-review.md, as the person meets them in the tools' windows.</summary>
public sealed class ToolsSecondPassPageTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("webignite-tools2p-").FullName;

    public void Dispose() => Directory.Delete(root, recursive: true);

    private string PutPicture(string name, int width = 40, int height = 30)
    {
        var path = Path.Combine(root, name);
        using var picture = PictureViewModel.ToBitmap(new byte[width * height * 4], width, height);
        picture.Save(path, new PngBitmapEncoderOptions());
        return path;
    }

    // Stands in for WebView2 and WebKit: opens what it is told and says what a test makes it say.
    private sealed class Browser : IWebEngine
    {
        public Control View { get; } = new Border();
        public List<Uri> Went { get; } = [];
        public WantedWindow? For { get; private set; }
        public bool Gone { get; private set; }
        public bool? Forgot { get; private set; }
        public int Reloads { get; private set; }

        public event Action<Uri>? Loading;
        public event Action<PageOpened>? Opened;
        public event Action<Uri>? Moved;
        public event Action<WantedWindow>? WindowWanted;
        public event Action? CloseWanted;
        public event Action<string, Uri?>? Downloading;
        public event Action<PageTrouble>? Trouble;

        public Task StartAsync() => Task.CompletedTask;

        public void Open(Uri address)
        {
            Went.Add(address);
            Loading?.Invoke(address);
            var there = !address.Host.StartsWith("gone.", StringComparison.Ordinal);
            Opened?.Invoke(new PageOpened(address, there, there ? 200 : 0, there ? "Page" : "", there ? "" : "The site couldn't be reached."));
        }

        public Task<string> DevToolsAsync(string method, string parametersJson) => Task.FromResult("{}");
        public Task<bool> SavePdfAsync(string path, PdfChoices choices) => Task.FromResult(true);
        public void BeFor(WantedWindow wanted) => For = wanted;

        public Task<bool> ForgetAsync(bool passwords)
        {
            Forgot = passwords;
            return Task.FromResult(true);
        }

        public bool Reload()
        {
            Reloads++;
            return true;
        }

        public void SayMoved(string address) => Moved?.Invoke(new Uri(address));
        public void Want(WantedWindow window) => WindowWanted?.Invoke(window);
        public void WantClosed() => CloseWanted?.Invoke();
        public void Download(string name, string still) => Downloading?.Invoke(name, new Uri(still));
        public void Break(PageTrouble trouble) => Trouble?.Invoke(trouble);
        public void Dispose() => Gone = true;
    }

    private sealed class Wanted(string address) : WantedWindow(new Uri(address))
    {
        public bool Refused { get; private set; }
        public override void Refuse() => Refused = true;
    }

    private static List<Browser> Browsers(out Func<IWebEngine?> make)
    {
        var made = new List<Browser>();
        make = () =>
        {
            made.Add(new Browser());
            return made[^1];
        };
        return made;
    }

    private static async Task GoAsync(PageCaptureToolViewModel page, string address)
    {
        await page.StartCaptureAsync();
        page.CaptureAddress = address;
        page.BrowseCommand.Execute(null);
    }

    [Fact]
    public Task The_address_follows_the_page_and_the_star_keeps_the_page_on_screen() => Ui.Run(async () =>
    {
        var made = Browsers(out var make);
        using var app = new TestApp(browser: make);
        using var browser = new BrowserToolViewModel(app.Services);
        await GoAsync(browser.Page, "karoo.co.za");
        made[0].SayMoved("https://karoo.co.za/menu");
        Assert.Equal("https://karoo.co.za/menu", browser.Page.CaptureAddress);

        // Something else half typed: it stays in the box, and the star is about the page.
        browser.Page.CaptureAddress = "other.co";
        made[0].SayMoved("https://karoo.co.za/tea");
        Assert.Equal("other.co", browser.Page.CaptureAddress);
        browser.ToggleBookmarkCommand.Execute(null);
        Assert.Equal("https://karoo.co.za/tea", app.Services.Settings.Browser.Bookmarks.Single().Address);
        Assert.True(browser.IsBookmarked);

        browser.Page.PutAddressBack();
        Assert.Equal("https://karoo.co.za/tea", browser.Page.CaptureAddress);
    });

    [Fact]
    public Task Reload_asks_again_for_a_page_that_didnt_open_and_a_file_is_no_failure() => Ui.Run(async () =>
    {
        var made = Browsers(out var make);
        using var app = new TestApp(browser: make);
        using var browser = new BrowserToolViewModel(app.Services);
        await GoAsync(browser.Page, "https://karoo.co.za/");
        await browser.Page.ReloadCommand.ExecuteAsync(null);
        Assert.Equal(1, made[0].Reloads);

        browser.Page.CaptureAddress = "https://gone.co.za/x";
        browser.Page.BrowseCommand.Execute(null);
        Assert.True(browser.Page.CaptureProblem);
        await browser.Page.ReloadCommand.ExecuteAsync(null);
        Assert.Equal(["https://karoo.co.za/", "https://gone.co.za/x", "https://gone.co.za/x"], made[0].Went.Select(u => u.ToString()));

        await GoAsync(browser.Page, "https://karoo.co.za/");
        made[0].Download("menu.pdf", "https://karoo.co.za/");
        Assert.False(browser.Page.CaptureProblem);
        Assert.Equal("Downloading menu.pdf.", browser.Page.CaptureNote);
        Assert.Equal("https://karoo.co.za/", browser.Page.PageAddress);
    });

    [Fact]
    public Task A_link_for_a_new_tab_gets_one_beside_its_page_and_can_close_it() => Ui.Run(async () =>
    {
        var made = Browsers(out var make);
        using var app = new TestApp(browser: make);
        using var browser = new BrowserToolViewModel(app.Services);
        await GoAsync(browser.Page, "https://karoo.co.za/");
        var first = browser.Current;
        browser.NewTabCommand.Execute(null);
        browser.SelectCommand.Execute(first);

        var asked = new Wanted("https://signin.example/");
        made[0].Want(asked);
        Assert.Equal(3, browser.Tabs.Count);
        Assert.Equal(1, browser.Tabs.IndexOf(browser.Current));
        Assert.Equal("https://signin.example/", browser.Page.CaptureAddress);
        await browser.Page.StartCaptureAsync();
        Assert.Same(asked, made[1].For);
        Assert.Empty(made[1].Went);
        Assert.False(asked.Refused);

        // The sign-in worked, and its window goes back to the page that asked. That page can't close itself.
        made[1].WantClosed();
        Assert.Equal(2, browser.Tabs.Count);
        Assert.Same(first, browser.Current);
        Assert.True(made[1].Gone);
        made[0].WantClosed();
        Assert.Equal(2, browser.Tabs.Count);

        // A tab closed before its page could be given: the page is told not to wait.
        var never = new Wanted("https://other.example/");
        made[0].Want(never);
        browser.CloseCurrentCommand.Execute(null);
        Assert.True(never.Refused);
    });

    [Fact]
    public Task With_no_room_for_a_tab_the_link_opens_in_its_page() => Ui.Run(async () =>
    {
        var made = Browsers(out var make);
        using var app = new TestApp(browser: make);
        using var browser = new BrowserToolViewModel(app.Services);
        await GoAsync(browser.Page, "https://karoo.co.za/");
        while (browser.CanAddTab)
            browser.NewTabCommand.Execute(null);
        var asked = new Wanted("https://karoo.co.za/more");
        made[0].Want(asked);
        Assert.True(asked.Refused);
        Assert.Equal("https://karoo.co.za/more", made[0].Went[^1].ToString());
    });

    [Fact]
    public Task A_browser_that_stopped_says_so_and_starts_again() => Ui.Run(async () =>
    {
        var made = Browsers(out var make);
        using var app = new TestApp(browser: make);
        using var browser = new BrowserToolViewModel(app.Services);
        await GoAsync(browser.Page, "https://karoo.co.za/menu");
        made[0].Break(PageTrouble.Stopped);
        Assert.True(browser.Page.CaptureProblem);
        Assert.StartsWith("This page stopped working", browser.Page.CaptureNote, StringComparison.Ordinal);

        made[0].Break(PageTrouble.BrowserGone);
        Assert.True(made[0].Gone);
        Assert.StartsWith("The browser stopped working", browser.Page.CaptureWithout, StringComparison.Ordinal);
        await browser.Page.ReloadCommand.ExecuteAsync(null);
        Assert.Equal(2, made.Count);
        Assert.Equal("https://karoo.co.za/menu", made[1].Went.Single().ToString());
        Assert.Equal("", browser.Page.CaptureWithout);
    });

    [Fact]
    public Task Sign_ins_can_be_cleared_and_a_full_row_of_bookmarks_says_so() => Ui.Run(async () =>
    {
        var made = Browsers(out var make);
        using var app = new TestApp(browser: make);
        var full = new BrowserSettings();
        for (var i = 0; !full.IsFull; i++)
            full = full.Keep($"Site {i}", $"https://site{i}.co.za/");
        app.Services.Settings.Browser = full;
        using var browser = new BrowserToolViewModel(app.Services);
        await GoAsync(browser.Page, "https://karoo.co.za/");
        browser.ToggleBookmarkCommand.Execute(null);
        Assert.False(browser.IsBookmarked);
        Assert.StartsWith("There is room for 200 bookmarks", browser.Page.CaptureNote, StringComparison.Ordinal);

        // Undo puts one back where it was, not at the end.
        browser.Bookmarks[3].RemoveCommand.Execute(null);
        Assert.True(app.Services.UndoLast());
        Assert.Equal("Site 3", app.Services.Settings.Browser.Bookmarks[3].Title);

        await browser.Page.ForgetSitesCommand.ExecuteAsync(null);
        Assert.False(made[0].Forgot);
        browser.Page.ForgetPasswords = true;
        await browser.Page.ForgetSitesCommand.ExecuteAsync(null);
        Assert.True(made[0].Forgot);
        Assert.False(browser.Page.ForgetPasswords);
    });

    [Fact]
    public Task Esc_leaves_the_browser_open() => Ui.Run(async () =>
    {
        Browsers(out var make);
        using var app = new TestApp(browser: make);
        var window = new ToolWindow(ToolKind.Browser, new ToolsViewModel(app.Services));
        window.Show();
        await GoAsync(window.Tools.Browser.Page, "https://karoo.co.za/");
        window.Tools.Browser.Page.CaptureAddress = "half typ";
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("AddressBox", (window.FocusManager?.GetFocusedElement() as Control)?.Name);
        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Assert.True(window.IsVisible);
        Assert.Equal("https://karoo.co.za/", window.Tools.Browser.Page.CaptureAddress);
        window.Close();
    });

    [Fact]
    public Task A_colour_added_before_the_palette_is_opened_joins_the_ones_there() => Ui.Run(() =>
    {
        using var app = new TestApp();
        app.Services.Settings.Palette = new PaletteSettings { Swatches = [new("ink", "#1C1D21"), new("sand", "#E9DCC9")] };
        using (var colours = new ColoursToolViewModel(app.Services))
        {
            colours.ColourInput = "#E8590C";
            colours.AddToPaletteCommand.Execute(null);
            Assert.Equal("#E8590C is in the palette.", colours.ColourMessage);
        }
        Assert.Equal(["ink", "sand", "colour-3"], app.Services.Settings.Palette.Swatches.Select(s => s.Name));
        using var again = new ColoursToolViewModel(app.Services);
        again.AddToPalette([new Rgb(1, 2, 3)], "a picture");
        Assert.Equal(4, app.Services.Settings.Palette.Swatches.Count);
    });

    [Fact]
    public Task The_second_logo_brings_its_own_name_unless_one_was_typed() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        using var logos = new LogosToolViewModel(app.Services);
        await logos.OpenLogoAsync(PutPicture("karoo-coffee.png"));
        Assert.Equal("Karoo coffee", logos.LogoName);
        await logos.OpenLogoAsync(PutPicture("bergview_dental.png"));
        Assert.Equal("Bergview dental", logos.LogoName);
        logos.LogoName = "Bergview Dental Practice";
        await logos.OpenLogoAsync(PutPicture("bergview-white.png"));
        Assert.Equal("Bergview Dental Practice", logos.LogoName);

        var folder = Directory.CreateDirectory(Path.Combine(root, "icons")).FullName;
        await logos.SaveFaviconsToCommand.ExecuteAsync(folder);
        Assert.Contains("only 40 pixels across", logos.LogoMessage, StringComparison.Ordinal);
    });

    [Fact]
    public Task Prepared_by_stays_empty_when_it_is_taken_out() => Ui.Run(() =>
    {
        using var app = new TestApp();
        app.Services.Settings.Xero = app.Services.Settings.Xero with { TenantName = "Karoo Studio" };
        using var logos = new LogosToolViewModel(app.Services);
        logos.LoadBrand();
        Assert.Equal("Karoo Studio", logos.BrandPreparedBy);
        logos.BrandPreparedBy = "";
        logos.LoadBrand();
        Assert.Equal("", logos.BrandPreparedBy);
    });

    [Fact]
    public Task Closing_smaller_pictures_stops_the_batch() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var files = Enumerable.Range(0, 8).Select(i => PutPicture($"photo{i}.png", 900, 900)).ToList();
        var tools = new ToolsViewModel(app.Services);
        var images = tools.Images;
        var busy = images.ShrinkImagesAsync(files);
        tools.Dispose();
        await busy;
        Assert.InRange(images.ImageResults.Count, 0, 1);
        Assert.False(images.ImagesBusy);
    });

    [Fact]
    public Task What_was_read_for_one_domain_goes_when_another_is_typed() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var dns = new DnsToolViewModel(app.Services) { MailDomain = "karoo.co.za" };
        dns.ShowMailNow([new DomainFinding("SPF", "v=spf1 -all")]);
        Assert.NotEmpty(dns.MailNow);
        dns.MailDomain = "bergview.co.za";
        Assert.Empty(dns.MailNow);
    });

    [Fact]
    public Task Stopping_the_watch_on_a_site_can_be_undone() => Ui.Run(() =>
    {
        using var app = new TestApp();
        app.Services.Settings.Uptime = new UptimeSettings
        {
            Extra = ["karoo.co.za"],
            Sites = new Dictionary<string, WatchedSite> { ["karoo.co.za"] = new() { Domain = "karoo.co.za", Days = [new UptimeDay(DateOnly.FromDateTime(DateTime.Today), 10, 10)] } },
        };
        var check = new SiteCheckViewModel(app.Services);
        check.RefreshWatched();
        check.Watched.Single().StopCommand.Execute(null);
        Assert.Empty(app.Services.Settings.Uptime.Sites);
        Assert.True(app.Services.UndoLast());
        Assert.Equal(10, app.Services.Settings.Uptime.Sites["karoo.co.za"].Days.Single().Up);
        Assert.Single(check.Watched);
    });

    [Fact]
    public Task A_crawls_results_are_kept_but_dont_hold_the_page_open() => Ui.Run(() =>
    {
        using var app = new TestApp();
        using var crawler = new CrawlerViewModel(app.Services);
        IHoldsWork held = crawler;
        Assert.False(held.HoldsWork || held.WorthKeeping);
        crawler.Address = "karoo.co.za";
        crawler.ShowResult(new Webignite.Services.CrawlResult([new CrawlRow(new CrawledPage { Url = new Uri("https://karoo.co.za/"), Status = 200 }, [], [])], false, false));
        Assert.True(held.WorthKeeping);
        Assert.False(held.HoldsWork);
        // The file is named after what was crawled, not after what is in the box now.
        crawler.Address = "bergview.co.za";
        Assert.StartsWith("karoo.co.za crawl", crawler.CsvName, StringComparison.Ordinal);
    });
}
