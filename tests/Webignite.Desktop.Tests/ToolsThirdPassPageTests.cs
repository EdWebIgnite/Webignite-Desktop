using Avalonia.Controls;
using Webignite.Core.Renewals;
using Webignite.Core.Web;
using Webignite.Desktop.ViewModels;
using Webignite.Desktop.Web;
using Webignite.Services;

namespace Webignite.Desktop.Tests;

/// <summary>The Tools finds of the third pass in docs/bug-review.md, as the person meets them in the tools' windows.</summary>
public sealed class ToolsThirdPassPageTests
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.Today);

    private static Renewal Domain(int months = 12) => new()
    {
        Id = "d1", Name = "karoocoffee.co.za", Kind = RenewalKind.Domain, RenewsOn = Today.AddDays(10), PeriodMonths = months, Cost = 99, Price = 250, ClientName = "Karoo Coffee",
        Created = DateTimeOffset.UtcNow,
    };

    [Fact] // T43
    public Task Changing_a_domain_leaves_a_renewal_made_meanwhile() => Ui.Run(() =>
    {
        using var app = new TestApp();
        app.Store.SaveRenewal(Domain());
        var page = new DomainsViewModel(app.Services);
        page.Edit(Domain());
        app.Store.SaveRenewal(Domain() with { RenewsOn = Today.AddYears(1), Cost = 120 }); // renewed on the other PC
        page.FormNotes = "Ask Sam about it";
        page.SaveFormCommand.Execute(null);
        var saved = Assert.Single(app.Store.ListRenewals());
        Assert.Equal((Today.AddYears(1), 120m, 250m, "Ask Sam about it"), (saved.RenewsOn, saved.Cost, saved.Price, saved.Notes));
    });

    [Fact] // T43, the household's and companies' own
    public Task Changing_a_renewal_in_the_planner_leaves_one_made_meanwhile() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var passport = Domain(120) with { Kind = RenewalKind.Passport, Name = "Passport", Price = null, ClientName = null };
        app.Store.SaveRenewal(passport);
        var page = new RenewalsViewModel(app.Services);
        page.Edit(passport);
        app.Store.SaveRenewal(passport with { RenewsOn = Today.AddYears(10) });
        page.Notes = "In the safe";
        page.SaveCommand.Execute(null);
        var saved = Assert.Single(app.Store.ListRenewals());
        Assert.Equal((Today.AddYears(10), "In the safe"), (saved.RenewsOn, saved.Notes));
    });

    [Fact] // T46
    public Task A_domain_keeps_its_own_period_and_needs_a_date() => Ui.Run(() =>
    {
        using var app = new TestApp();
        app.Store.SaveRenewal(Domain(36));
        var page = new DomainsViewModel(app.Services);
        page.Edit(Domain(36));
        Assert.Equal("Every 3 years", page.FormPeriod.Label);
        page.FormDate = null;
        page.SaveFormCommand.Execute(null);
        Assert.Equal((true, "Pick the date it renews on."), (page.ShowForm, page.FormMessage));
        page.FormDate = DateTime.Today.AddDays(20);
        page.SaveFormCommand.Execute(null);
        var saved = Assert.Single(app.Store.ListRenewals());
        Assert.Equal((36, Today.AddDays(20), false), (saved.PeriodMonths, saved.RenewsOn, page.ShowForm));
    });

    // Stands in for WebView2 and WebKit, and is up only when the test says so.
    private sealed class Browser(Task up) : IWebEngine
    {
        public Control View { get; } = new Border();
        public List<Uri> Went { get; } = [];
        public event Action<Uri>? Loading;
        public event Action<PageOpened>? Opened;
        public Task StartAsync() => up;

        public void Open(Uri address)
        {
            Went.Add(address);
            Loading?.Invoke(address);
            Opened?.Invoke(new PageOpened(address, true, 200, "Page", ""));
        }

        public Task<string> DevToolsAsync(string method, string parametersJson) => Task.FromResult("{}");
        public Task<bool> SavePdfAsync(string path, PdfChoices choices) => Task.FromResult(true);
        public void Dispose() { }
    }

    [Fact] // T48
    public Task Words_typed_before_the_browser_is_up_are_searched_for_once_it_is() => Ui.Run(async () =>
    {
        var up = new TaskCompletionSource();
        var engine = new Browser(up.Task);
        using var app = new TestApp(browser: () => engine);
        using var browser = new BrowserToolViewModel(app.Services);
        var starting = browser.Page.StartCaptureAsync();
        browser.Page.CaptureAddress = "coffee in Graaff-Reinet";
        browser.Page.BrowseCommand.Execute(null);
        Assert.Empty(engine.Went);
        up.SetResult();
        await starting;
        Assert.Equal("https://www.google.com/search?q=coffee%20in%20Graaff-Reinet", Assert.Single(engine.Went).AbsoluteUri);
        Assert.False(browser.Page.CaptureProblem);
    });

    [Fact] // T48
    public Task A_bookmark_for_a_new_tab_leaves_the_page_alone_when_the_tabs_are_full() => Ui.Run(async () =>
    {
        using var app = new TestApp(browser: () => new Browser(Task.CompletedTask));
        using var browser = new BrowserToolViewModel(app.Services);
        while (browser.CanAddTab)
            browser.NewTabCommand.Execute(null);
        await browser.Page.StartCaptureAsync();
        browser.Page.CaptureAddress = "karoo.co.za";
        browser.Page.BrowseCommand.Execute(null);
        browser.Open(new Bookmark("Other", "https://other.co.za/"), newTab: true);
        Assert.Equal("https://karoo.co.za/", browser.Page.PageAddress);
        Assert.StartsWith("There is room for 12 tabs", browser.Page.CaptureNote, StringComparison.Ordinal);
    });

    [Fact] // T49
    public Task A_DNS_answer_is_about_what_was_asked() => Ui.Run(async () =>
    {
        var answered = new TaskCompletionSource();
        // Every name is there, with no records of any kind.
        var dns = new DnsClient(async (_, question, _) =>
        {
            await answered.Task;
            byte[] answer = [.. question];
            answer[2] |= 0x80;
            return answer;
        }, (_, _, _) => throw new HttpRequestException());
        using var app = new TestApp(dns: dns);
        var tool = new DnsToolViewModel(app.Services) { DnsName = "karoo.co.za" };
        var asking = tool.LookUpDnsCommand.ExecuteAsync(null);
        tool.DnsTypeChoice = DnsType.MX;
        answered.SetResult();
        await asking;
        Assert.Equal("karoo.co.za exists, but has no A record.", tool.DnsNote);

        answered = new TaskCompletionSource();
        tool.MailDomain = "karoo.co.za";
        var reading = tool.ReadMailRecordsCommand.ExecuteAsync(null);
        tool.MailDomain = "other.co.za";
        answered.SetResult();
        await reading;
        Assert.False(tool.HasMailNow);
        await tool.ReadMailRecordsCommand.ExecuteAsync(null);
        Assert.True(tool.HasMailNow);
    });
}
