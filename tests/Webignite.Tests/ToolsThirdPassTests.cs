using System.Net;
using System.Text;
using Webignite.Core.Renewals;
using Webignite.Core.Tools;
using Webignite.Core.Web;
using Webignite.Services;

namespace Webignite.Tests;

/// <summary>The rules behind the third pass over Tools in docs/bug-review.md; each test names its finding.</summary>
public sealed class ToolsThirdPassTests
{
    [Fact] // T42
    public void Advice_in_Googles_present_shape_is_read()
    {
        const string json = """
            {"lighthouseResult":{"categories":{"performance":{"score":0.31}},"audits":{
              "image-delivery-insight":{"title":"Improve image delivery","score":0,"displayValue":"Est savings of 3,204 KiB","metricSavings":{"FCP":0,"LCP":1850},"details":{"type":"table"}},
              "render-blocking-insight":{"title":"Render blocking requests","score":0.5,"displayValue":"Est savings of 640 ms","metricSavings":{"FCP":650,"LCP":650},"details":{"type":"table"}},
              "cache-insight":{"title":"Use efficient cache lifetimes","score":0,"displayValue":"Est savings of 512 KiB","metricSavings":{"FCP":0,"LCP":0},"details":{"type":"table"}},
              "cls-culprits-insight":{"title":"Layout shift culprits","score":0,"metricSavings":{"CLS":350.5},"details":{"type":"list"}},
              "font-display-insight":{"title":"Font display","score":1,"metricSavings":{"FCP":300}},
              "third-parties-insight":{"title":"3rd parties","score":null,"scoreDisplayMode":"informative"},
              "unused-javascript":{"title":"Reduce unused JavaScript","score":0,"details":{"type":"opportunity","overallSavingsMs":900}}}}}
            """;
        Assert.Equal(
        [
            "Make the pictures smaller, or save them as WebP or AVIF (saves about 1.9 s)",
            "Reduce unused JavaScript (saves about 900 ms)",
            "Load the CSS and scripts that hold the page up later (saves about 650 ms)",
            "Let browsers keep files for longer, so a second visit is quicker (saves about 512 KiB)",
            "Stop things jumping about: give pictures and embeds a width and height",
        ], SpeedReport.Parse(json).Fixes);
    }

    [Fact] // T43
    public void A_change_goes_onto_the_renewal_as_it_is_stored()
    {
        var opened = new Renewal { Id = "a", Name = "karoo.co.za", RenewsOn = new DateOnly(2027, 1, 31), Cost = 99 };
        var stored = opened with { RenewsOn = new DateOnly(2028, 1, 31), Price = 250 };
        Assert.Equal(stored with { Notes = "Ask Sam" }, RenewalRules.ChangeOnto(stored, opened, opened with { Notes = "Ask Sam" }));
        Assert.Equal(new DateOnly(2027, 3, 1), RenewalRules.ChangeOnto(stored, opened, opened with { RenewsOn = new DateOnly(2027, 3, 1) }).RenewsOn);
        Assert.Null(RenewalRules.ChangeOnto(stored, opened, opened with { Cost = null }).Cost);
    }

    [Fact] // T44, T52
    public void A_page_is_read_as_a_browser_with_JavaScript_sees_it()
    {
        var facts = HtmlFacts.Read("""
            <html><head><noscript><img height="1" width="1" src="https://www.facebook.com/tr?id=1"></noscript></head>
            <body><svg viewBox="0 0 1 1"><title>Menu</title><path d="M0 0"/></svg><a href="/a"><svg><title>Home</title></svg></a>
            <img src="data:image/gif;base64,R0lGOD" data-src="/late.jpg"><img data-lazy-src="/later.jpg" alt="Coffee"><img src="data:image/gif;base64,R0lGOD">
            <noscript>never closed <a href="/b">Shop</a></body></html>
            """);
        Assert.Equal("", facts.Title);
        Assert.Equal(["/late.jpg", "/later.jpg"], facts.Images);
        Assert.Equal(["/late.jpg"], facts.ImagesWithoutAlt);
        Assert.Equal([("/a", "Home"), ("/b", "Shop")], facts.Links.Select(l => (l.Href, l.Text)));
        Assert.Equal("Karoo", HtmlFacts.Read("<svg><title>Logo</title></svg><title>Karoo</title>").Title);
    }

    [Theory] // T45
    [InlineData("Môreson Bakkery", "moresonbakkery.co.za")]
    [InlineData("Café Karoo", "cafekaroo.co.za")]
    [InlineData("shop.karoocoffee.co.za", "karoocoffee.co.za")]
    [InlineData("https://shop.karoocoffee.io/menu", "karoocoffee.io")]
    [InlineData("shop.karoocoffee.co.uk", "karoocoffee.co.uk")]
    public void The_name_checked_is_the_one_typed(string typed, string first) => Assert.Equal(first, DomainAvailability.Names(typed)[0]);

    [Theory] // T47
    [InlineData("noindex, nofollow", true)]
    [InlineData("none", true)]
    [InlineData("NOINDEX", true)]
    [InlineData("googlebot: noindex", true)]
    [InlineData("otherbot: noindex, nofollow", false)]
    [InlineData("otherbot: noindex, googlebot: none", true)]
    [InlineData("max-snippet:-1, noindex", true)]
    [InlineData("max-image-preview:none", false)]
    [InlineData("index, follow", false)]
    [InlineData("", false)]
    public void Kept_out_of_Google_is_seen_however_it_is_said(string said, bool keptOut)
    {
        Assert.Equal(keptOut, HtmlFacts.KeepsOut(said));
        Assert.Equal(keptOut, HtmlFacts.Read($"<meta name=\"robots\" content=\"{said}\">").NoIndex);
    }

    private sealed class Site(string robots) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            if (request.RequestUri!.AbsolutePath != "/")
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            var answer = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<title>Karoo</title>", Encoding.UTF8, "text/html") };
            answer.Headers.TryAddWithoutValidation("X-Robots-Tag", robots);
            return Task.FromResult(answer);
        }
    }

    [Theory] // T47
    [InlineData("noindex", true)]
    [InlineData("nofollow", false)]
    public async Task The_server_can_keep_a_page_out_of_Google_too(string robots, bool keptOut)
    {
        using var http = new HttpClient(new Site(robots));
        var result = await new SiteCrawler(http).CrawlAsync(new Uri("https://karoo.co.za/"), 5, null, TestContext.Current.CancellationToken);
        Assert.Equal(keptOut, Assert.Single(result.Rows).Page.Facts!.NoIndex);
    }

    [Fact] // T50
    public void A_contrast_that_falls_short_isnt_shown_as_enough()
    {
        var grey = Colours.Contrast(Colours.Parse("#777777")!.Value, new Rgb(255, 255, 255));
        Assert.Equal("4.4 to 1", ColourPalettes.Ratio(grey));
        Assert.Equal(["4.5 to 1", "21.0 to 1", "1.0 to 1"], new[] { 4.5, 21, 1 }.Select(ColourPalettes.Ratio));
    }

    [Theory] // T51
    [InlineData("if (x) /a  b/.test(y)")]
    [InlineData("while (f(a, (b))) /a  b/.exec(y)")]
    [InlineData("if (`${ (a) }`) /a  b/.test(y)")]
    public void A_pattern_after_a_condition_keeps_its_spaces(string script) => Assert.Equal(script, Minify.Js(script));

    [Theory] // T51
    [InlineData("var a = (b)  /  c  /  d", "var a = (b) / c / d")]
    [InlineData("var a = x.if(b)  /  c  /  d", "var a = x.if(b) / c / d")]
    public void A_divide_after_a_bracket_is_still_a_divide(string script, string smaller) => Assert.Equal(smaller, Minify.Js(script));

    [Fact] // T52
    public void A_certificate_that_ran_out_earlier_today_has_run_out()
    {
        var look = new DomainLookup
        {
            Domain = "karoo.co.za", Today = new DateOnly(2026, 12, 31), Now = new DateTimeOffset(2026, 12, 31, 10, 0, 0, TimeSpan.Zero),
            CertificateExpires = new DateTimeOffset(2026, 12, 31, 8, 0, 0, TimeSpan.Zero),
        };
        string Said(DomainLookup at) => DomainReport.Build(at).Single(f => f.Label == "Security certificate").Value;
        Assert.Equal("Expired today. Visitors get a warning page.", Said(look));
        Assert.StartsWith("Valid until 31 December 2026 (today is its last day).", Said(look with { CertificateExpires = look.Now!.Value.AddHours(3) }), StringComparison.Ordinal);
    }

    [Theory] // T52
    [InlineData("v=spf1 mx ?all", " It ends in ?all, so it stops nobody.")]
    [InlineData("v=spf1 mx", " It doesn't say what to do with mail from anywhere else, so it stops nobody.")]
    [InlineData("v=spf1 redirect=_spf.karoo.co.za", "v=spf1 redirect=_spf.karoo.co.za")]
    [InlineData("v=spf1 mx ~all", "v=spf1 mx ~all")]
    [InlineData("v=spf1 mx all", "Use ~all.")]
    public void SPF_that_stops_nobody_is_said(string record, string said)
    {
        var value = DomainReport.MailAuth([record], [], hasMail: true)[0].Value;
        Assert.Contains(said, value, StringComparison.Ordinal);
        Assert.Equal(said == record, value == record);
    }

    [Fact] // T52
    public void A_domain_with_a_port_can_be_looked_up()
    {
        Assert.Equal("karoo.co.za", DnsMessage.NameFor("http://karoo.co.za:8080/menu", DnsType.A));
        Assert.Equal("karoo.co.za", DnsMessage.NameFor("karoo.co.za:8080", DnsType.MX));
        Assert.Null(DnsMessage.NameFor("karoo.co.za:x", DnsType.A));
    }
}
