using System.Net;
using System.Net.Sockets;
using System.Text;
using SkiaSharp;
using Webignite.Core.Tools;
using Webignite.Core.Web;
using Webignite.Services;
using Webignite.Tools;

namespace Webignite.Tests;

/// <summary>The Tools finds of the second pass in docs/bug-review.md (T11 to T41), the rules and services behind them.</summary>
public sealed class ToolsSecondPassTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("webignite-tools2-").FullName;

    public void Dispose() => Directory.Delete(root, recursive: true);

    private static CancellationToken Stop => TestContext.Current.CancellationToken;

    // A pretend internet: each address answers as told, and one nobody told about is a 404.
    private sealed class Net(Func<HttpRequestMessage, HttpResponseMessage?> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            try
            {
                var response = answer(request) ?? new HttpResponseMessage(HttpStatusCode.NotFound);
                response.RequestMessage ??= request;
                return Task.FromResult(response);
            }
            catch (HttpRequestException e)
            {
                return Task.FromException<HttpResponseMessage>(e);
            }
        }
    }

    private static HttpResponseMessage Page(string body, string kind = "text/html") => new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, kind) };

    private static HttpResponseMessage To(string address)
    {
        var response = new HttpResponseMessage(HttpStatusCode.Found);
        response.Headers.Location = new Uri(address, UriKind.RelativeOrAbsolute);
        return response;
    }

    private static Task<CrawlResult> Crawl(Func<string, HttpMethod, HttpResponseMessage?> site, TimeSpan? wait = null) =>
        new SiteCrawler(new HttpClient(new Net(r => site(r.RequestUri!.ToString(), r.Method))), wait).CrawlAsync(new Uri("https://karoo.co.za/"), 50, null, Stop);

    // The crawler

    [Fact]
    public async Task A_link_on_to_an_app_or_a_dropped_line_costs_nothing_else()
    {
        var found = await Crawl((url, method) => url switch
        {
            "https://karoo.co.za/" => Page("<title>Home</title><a href='https://wa.example/27825550142'>WhatsApp</a><a href='https://picky.example/'>Picky</a><a href='/app'>App</a><a href='https://gone.example/'>Gone</a>"),
            "https://wa.example/27825550142" => To("whatsapp://send?phone=27825550142"),
            "https://karoo.co.za/app" => To("market://details?id=karoo"),
            "https://picky.example/" => method == HttpMethod.Head ? throw new HttpRequestException(HttpRequestError.ResponseEnded) : Page("fine"),
            "https://gone.example/" => new HttpResponseMessage(HttpStatusCode.Gone),
            _ => null,
        });

        Assert.Equal(2, found.Rows.Count);
        Assert.Equal(["https://gone.example/"], found.Rows[0].BrokenLinks.Select(l => l.Url.ToString()));
        Assert.Contains(found.Rows[1].Problems, p => p.StartsWith("Sends visitors on to an app: market://", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_page_that_turns_the_crawler_away_isnt_broken()
    {
        var found = await Crawl((url, _) => url switch
        {
            "https://karoo.co.za/" => Page("<title>Home</title><a href='/members'>Members</a><a href='/busy'>Busy</a>"),
            "https://karoo.co.za/members" => new HttpResponseMessage(HttpStatusCode.Unauthorized),
            "https://karoo.co.za/busy" => new HttpResponseMessage(HttpStatusCode.TooManyRequests),
            _ => null,
        });

        Assert.Empty(found.Rows[0].BrokenLinks);
        Assert.Contains(found.Rows, r => r.Problems.Any(p => p.StartsWith("Asks for a sign-in", StringComparison.Ordinal)));
        Assert.Contains(found.Rows, r => r.Problems.Any(p => p.StartsWith("Turned the crawler away (429", StringComparison.Ordinal)));
        Assert.False(SiteCrawl.IsBroken(403));
        Assert.True(SiteCrawl.IsBroken(404) && SiteCrawl.IsBroken(500) && SiteCrawl.IsBroken(0));
    }

    [Fact]
    public async Task Robots_txt_is_kept_to_when_it_sends_the_crawler_on_to_www()
    {
        var asked = new List<string>();
        await Crawl((url, _) =>
        {
            lock (asked)
                asked.Add(url);
            return url switch
            {
                "https://karoo.co.za/robots.txt" => To("https://www.karoo.co.za/robots.txt"),
                "https://www.karoo.co.za/robots.txt" => Page("User-agent: *\nDisallow: /private", "text/plain"),
                "https://karoo.co.za/" => Page("<title>Home</title><a href='/private/x'>No</a><a href='/yes'>Yes</a>"),
                _ => null,
            };
        });
        Assert.Contains("https://karoo.co.za/yes", asked);
        Assert.DoesNotContain("https://karoo.co.za/private/x", asked);
    }

    // Gives the start of a page and then nothing more.
    private sealed class HalfAPage : Stream
    {
        private bool given;

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (given)
                await Task.Delay(Timeout.Infinite, cancellationToken);
            given = true;
            return Encoding.ASCII.GetBytes("<title>Half", buffer.Span);
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => 0; set => throw new NotSupportedException(); }
        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    [Fact]
    public async Task A_page_that_stops_half_way_is_given_up_on()
    {
        var found = await Crawl((url, _) =>
        {
            if (url == "https://karoo.co.za/")
                return Page("<title>Home</title><a href='/half'>Half</a>");
            if (url != "https://karoo.co.za/half")
                return null;
            var half = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new HalfAPage()) };
            half.Content.Headers.ContentType = new("text/html");
            return half;
        }, TimeSpan.FromMilliseconds(200));
        Assert.Contains(found.Rows, r => r.Page.Url.AbsolutePath == "/half" && r.Page.Status == 0 && r.Page.Problem!.Contains("too long", StringComparison.Ordinal));
    }

    [Fact]
    public void A_page_is_read_in_the_letters_it_says_it_is_in()
    {
        byte[] old = [.. Encoding.ASCII.GetBytes("<html><head><meta charset=\"windows-1252\"><title>Caf"), 0xE9, .. Encoding.ASCII.GetBytes("</title>")];
        Assert.Equal("Café", HtmlFacts.Read(PageLetters.Read(old, null)).Title);
        Assert.Equal("Café", HtmlFacts.Read(PageLetters.Read(old, "windows-1252")).Title);
        Assert.Equal("Café", HtmlFacts.Read(PageLetters.Read(Encoding.UTF8.GetBytes("<title>Café</title>"), null)).Title);
    }

    [Fact]
    public void A_stray_smaller_than_sign_hides_nothing()
    {
        var facts = HtmlFacts.Read("<p>Under < R100 <a href='/tea'>Tea</a> and 3 <4 <a href='/coffee'>Coffee</a></p>");
        Assert.Equal(["/tea", "/coffee"], facts.Links.Select(l => l.Href));
    }

    // Site check

    private static DomainLookup Look(string domain = "karoo.co.za") => new() { Domain = domain, Today = new DateOnly(2027, 1, 4), Addresses = ["1.2.3.4"], MailServers = ["10 mx.karoo.co.za."] };

    private static DomainFinding Said(DomainLookup look, string label) => DomainReport.Build(look).First(f => f.Label == label);

    [Fact]
    public void A_site_only_on_www_is_said_to_be()
    {
        var found = Said(Look() with { Addresses = [], WwwAddresses = ["1.2.3.4"] }, "Website");
        Assert.True(found.Problem);
        Assert.StartsWith("Only www.karoo.co.za points anywhere", found.Value, StringComparison.Ordinal);
    }

    [Fact]
    public void A_lookup_that_failed_isnt_a_missing_record()
    {
        Assert.True(DomainReport.DnsFailed("""{"Status":2}"""));
        Assert.False(DomainReport.DnsFailed("""{"Status":0}"""));
        Assert.False(DomainReport.DnsFailed("""{"Status":3}"""));
        var look = Look() with { Addresses = [], MailServers = [], Failed = new HashSet<string> { "A", "MX", "TXT", "DMARC" } };
        foreach (var label in new[] { "Website", "Mail", "SPF", "DMARC" })
        {
            var found = Said(look, label);
            Assert.False(found.Problem, label);
            Assert.Contains("answered with an error", found.Value, StringComparison.Ordinal);
        }
        // A server that leaves the quotes off still gave a record.
        Assert.Equal(["v=spf1 -all"], DomainReport.DnsAnswers("""{"Status":0,"Answer":[{"type":16,"data":"v=spf1 -all"}]}""", 16));
    }

    [Fact]
    public void A_name_inside_a_domain_goes_by_the_domains_own_records()
    {
        Assert.Equal("karoo.co.za", Domains.Main("shop.karoo.co.za"));
        Assert.Equal("karoo.com", Domains.Main("a.b.karoo.com"));
        Assert.Equal("karoo.co.za", Domains.Main("karoo.co.za"));

        var look = Look("shop.karoo.co.za") with { MailServers = [], MainDmarcTxt = ["v=DMARC1; p=reject; sp=none"] };
        Assert.False(Said(look, "Mail").Problem);
        Assert.StartsWith("Goes by the one on karoo.co.za", Said(look, "DMARC").Value, StringComparison.Ordinal);

        Assert.StartsWith("Nobody has registered it", Said(Look("karoo-nothing.com") with { NotRegistered = true }, "Registration").Value, StringComparison.Ordinal);
        Assert.StartsWith("It says it takes no mail", Said(Look() with { MailServers = ["0 ."] }, "Mail").Value, StringComparison.Ordinal);
    }

    private static string Answers(int type, params string[] data) =>
        "{\"Status\":0,\"Answer\":[" + string.Join(',', data.Select(d => $"{{\"type\":{type},\"data\":\"{d}\"}}")) + "]}";

    [Fact]
    public async Task Site_check_asks_www_the_newer_addresses_and_the_registry_for_the_domain_itself()
    {
        var registry = new List<string>();
        var certificateFor = "";
        var checker = new SiteChecker(new HttpClient(new Net(request =>
        {
            var uri = request.RequestUri!;
            if (uri.Host == "rdap.org")
            {
                registry.Add(uri.AbsolutePath);
                return null;
            }
            var query = System.Web.HttpUtility.ParseQueryString(uri.Query);
            return Page((query["name"], query["type"]) switch
            {
                ("www.karoo.co.za", "AAAA") => Answers(28, "2001:db8::1"),
                ("shop.karoo.co.za", "AAAA") => Answers(28, "2001:db8::2"),
                ("karoo.co.za", "TXT") => "{\"Status\":2}",
                _ => "{\"Status\":0}",
            }, "application/dns-json");
        })), (name, _) =>
        {
            certificateFor = name;
            return Task.FromResult<(DateTimeOffset?, string?, string?)>((null, null, null));
        });

        var home = await checker.DomainAsync("karoo.co.za", Stop);
        Assert.Contains(home, f => f.Label == "Website" && f.Value.Contains("2001:db8::1", StringComparison.Ordinal) && f.Value.StartsWith("Only www.", StringComparison.Ordinal));
        Assert.Contains(home, f => f.Label == "SPF" && !f.Problem && f.Value.Contains("answered with an error", StringComparison.Ordinal));
        Assert.Equal("www.karoo.co.za", certificateFor);

        registry.Clear();
        var shop = await checker.DomainAsync("shop.karoo.co.za", Stop);
        Assert.Contains(shop, f => f.Label == "Website" && !f.Problem);
        Assert.All(registry, asked => Assert.EndsWith("/karoo.co.za", asked, StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_home_page_is_asked_for_the_ways_a_visitor_would()
    {
        var asked = new List<string>();
        Task<int> Get(Uri address, string works, bool named)
        {
            asked.Add(address.ToString());
            return address.ToString() == works ? Task.FromResult(200)
                : Task.FromException<int>(named ? new TaskCanceledException() : new HttpRequestException("no", new SocketException((int)SocketError.HostNotFound)));
        }
        // https that hangs: http is tried.
        Assert.Equal((200, false, false), await SiteChecker.AskHomeAsync("karoo.co.za", (a, _) => Get(a, "http://karoo.co.za/", named: true), Stop));
        asked.Clear();
        // Only on www: no such name isn't asked again over http.
        Assert.Equal((200, true, true), await SiteChecker.AskHomeAsync("karoo.co.za", (a, _) => Get(a, "https://www.karoo.co.za/", named: false), Stop));
        Assert.Equal(["https://karoo.co.za/", "https://www.karoo.co.za/"], asked);
        await Assert.ThrowsAsync<HttpRequestException>(() => SiteChecker.AskHomeAsync("karoo.co.za", (a, _) => Get(a, "", named: false), Stop));
    }

    // Mail records

    [Fact]
    public async Task Spf_lookups_count_what_is_inside_the_includes()
    {
        var records = new Dictionary<string, string>
        {
            ["_spf.a.example"] = "v=spf1 include:_spf.b.example a mx ~all",
            ["_spf.b.example"] = "v=spf1 include:_spf.a.example exists:%{i}.x.example ip4:1.2.3.4 -all",
        };
        var count = await MailRecords.LookupsAsync("v=spf1 ?include:_spf.a.example -all", name => Task.FromResult<IReadOnlyList<string>>(records.TryGetValue(name, out var r) ? [r] : []));
        Assert.Equal(6, count);

        var found = DomainReport.MailAuth(["v=spf1 include:_spf.a.example -all"], ["v=DMARC1; p=none"], true, spfLookups: 12).First(f => f.Label == "SPF");
        Assert.True(found.Problem);
        Assert.Contains("12 lookups, counting those inside", found.Value, StringComparison.Ordinal);
    }

    [Fact]
    public void Reports_to_another_domain_need_its_word()
    {
        Assert.Equal(["reports.example"], MailRecords.ReportsElsewhere("v=DMARC1; p=none; rua=mailto:a@reports.example,mailto:me@karoo.co.za", "karoo.co.za"));
        Assert.Equal("karoo.co.za._report._dmarc.reports.example", MailRecords.ReportsHost("karoo.co.za", "reports.example"));
        var found = DomainReport.MailAuth([], ["v=DMARC1; p=reject; rua=mailto:a@reports.example"], true, reportsRefused: ["reports.example"]).First(f => f.Label == "DMARC");
        Assert.True(found.Problem);
        Assert.Contains("The reports to reports.example don't arrive", found.Value, StringComparison.Ordinal);
        Assert.Contains(MailRecords.Dmarc(DmarcPolicy.None, "a@reports.example", domain: "karoo.co.za").Notes, n => n.Contains("karoo.co.za._report._dmarc", StringComparison.Ordinal));
    }

    [Fact]
    public void A_dkim_key_is_judged_by_its_own_strength()
    {
        static string Key(int bits)
        {
            using var rsa = System.Security.Cryptography.RSA.Create(bits);
            return "v=DKIM1; k=rsa; p=" + Convert.ToBase64String(rsa.ExportSubjectPublicKeyInfo());
        }
        Assert.Contains("1024 bits", MailRecords.DkimVerdict([Key(1024)]), StringComparison.Ordinal);
        Assert.Contains("looks right", MailRecords.DkimVerdict([Key(2048)]), StringComparison.Ordinal);
        Assert.Contains("Ed25519", MailRecords.DkimVerdict(["v=DKIM1; k=ed25519; p=11qYAYKxCrfVS/7TyWQHOg7hcvPapiMlrwIaaPcHURo="]), StringComparison.Ordinal);
    }

    // The watch

    private static readonly DateTimeOffset Morning = new(2027, 1, 4, 8, 0, 0, TimeSpan.FromHours(2));

    private static UptimePing Ping(double hours, bool up) => new(Morning.AddHours(hours), up, up ? 200 : 0, 100, null, up ? null : "No answer.");

    [Fact]
    public void An_outage_leaves_out_the_time_the_pc_was_off()
    {
        var today = new DateOnly(2027, 1, 4);
        WatchedSite? site = null;
        UptimeAlert? alert = null;
        foreach (var ping in new[] { Ping(0, false), Ping(0.25, false), Ping(72, false), Ping(72.25, true) })
            (site, alert) = Uptime.Record(site, "karoo.co.za", ping, today);
        Assert.Equal("karoo.co.za is back up", alert!.Title);
        Assert.Contains("not counting the time this PC was off", alert.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("day", alert.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void The_watchs_line_says_what_is_so()
    {
        var today = new DateOnly(2027, 1, 4);
        var up = new WatchedSite { Domain = "karoo.co.za", Last = Ping(0, true) };
        var on = new UptimeSettings { On = true };
        Assert.StartsWith("All up", Uptime.Summary([up], on, Morning, offline: false, today).Text, StringComparison.Ordinal);
        Assert.StartsWith("This PC is offline", Uptime.Summary([up], on, Morning, offline: true, today).Text, StringComparison.Ordinal);
        Assert.StartsWith("The watch is off", Uptime.Summary([up], on with { On = false }, null, offline: false, today).Text, StringComparison.Ordinal);
        var expired = up with { Last = up.Last! with { CertificateExpires = Morning.AddDays(-3) } };
        Assert.Equal(("1 certificate has run out.", true), Uptime.Summary([expired], on, Morning, offline: false, today));
        Assert.Equal("Certificate on karoo.co.za has run out", Uptime.Record(up, "karoo.co.za", expired.Last!, today).Alert!.Title);
    }

    [Fact]
    public void A_site_no_longer_watched_can_be_put_back_with_its_days()
    {
        var before = new UptimeSettings
        {
            Extra = ["karoo.co.za"],
            Sites = new Dictionary<string, WatchedSite> { ["karoo.co.za"] = new() { Domain = "karoo.co.za", Days = [new UptimeDay(new DateOnly(2027, 1, 3), 96, 95)] } },
        };
        var gone = Uptime.Remove(before, "karoo.co.za", []);
        Assert.Empty(gone.Sites);
        var back = Uptime.PutBack(gone, before, "karoo.co.za");
        Assert.Equal(["karoo.co.za"], back.Extra);
        Assert.Equal(95, back.Sites["karoo.co.za"].Days[0].Up);
        // Switched off while it was a client's, whose page has gone since: adding it watches it.
        Assert.Equal(["karoo.co.za"], Uptime.Domains([], Uptime.Add(new UptimeSettings { Off = ["karoo.co.za"] }, "karoo.co.za", [])).Select(d => d.Domain));
    }

    [Fact]
    public void Two_pages_of_a_site_keep_their_own_speed_history()
    {
        Assert.Equal("karoo.co.za", SpeedHistory.KeyFor("https://www.karoo.co.za/"));
        Assert.Equal("karoo.co.za/menu", SpeedHistory.KeyFor("https://karoo.co.za/menu/"));
    }

    [Fact]
    public void Names_nobody_could_ask_about_arent_called_taken()
    {
        static DomainCheck Check(DomainState state) => new("karoo.co.za", state, "");
        Assert.DoesNotContain("None of these is free", DomainAvailability.Summary([Check(DomainState.Unsure), Check(DomainState.Unsure)]), StringComparison.Ordinal);
        Assert.Contains("free", DomainAvailability.Summary([Check(DomainState.Free), Check(DomainState.Taken)]), StringComparison.Ordinal);
    }

    // DNS

    private static DnsClient Dns(Func<string, byte[]?> resolver, Func<string, DnsType, byte[]> server) => new(
        (uri, question, _) => resolver(uri.Host) is { } reply ? Task.FromResult(reply) : Task.FromException<byte[]>(new HttpRequestException("down")),
        (_, question, _) => Task.FromResult(server("karoo.co.za", DnsType.A)));

    [Fact]
    public async Task A_resolver_that_couldnt_find_out_isnt_the_last_word()
    {
        var hosts = DnsClient.Resolvers.Select(r => r.Address.Host).ToList();
        var client = Dns(host => host == hosts[0] ? DnsToolTests.Reply("karoo.co.za", DnsType.A, 2, false) : host == hosts[1] ? DnsToolTests.Reply("karoo.co.za", DnsType.A, (DnsType.A, 60, [1, 2, 3, 4])) : null,
            (n, t) => DnsToolTests.Reply(n, t));
        Assert.Equal(["1.2.3.4"], (await client.LookupAsync("karoo.co.za", DnsType.A, Stop)).Values(DnsType.A));
        var refusing = Dns(_ => DnsToolTests.Reply("karoo.co.za", DnsType.A, 2, false), (n, t) => DnsToolTests.Reply(n, t));
        Assert.True((await refusing.LookupAsync("karoo.co.za", DnsType.A, Stop)).Refused);
        await Assert.ThrowsAsync<HttpRequestException>(() => refusing.MailRecordsAsync("karoo.co.za", Stop));
    }

    [Fact]
    public void An_answer_says_whether_it_is_from_the_domains_own_server()
    {
        var reply = DnsToolTests.Reply("karoo.co.za", DnsType.A, (DnsType.A, 60, [1, 2, 3, 4]));
        Assert.False(DnsMessage.Read(reply).FromTheSource);
        Assert.True(DnsMessage.Read(DnsToolTests.Own(reply)).FromTheSource);
    }

    // The Browser

    [Theory]
    [InlineData("localhost:3000", "http://localhost:3000/")]
    [InlineData("http://localhost/wp-admin", "http://localhost/wp-admin")]
    [InlineData("192.168.1.10", "http://192.168.1.10/")]
    [InlineData("münchen.de", "https://münchen.de/")]
    [InlineData("karoocoffee.co.za/menu.pdf", "https://karoocoffee.co.za/menu.pdf")]
    [InlineData("karoocoffee.co.za/go?to=https://a.co.za", "https://karoocoffee.co.za/go?to=https://a.co.za")]
    public void What_is_an_address_is_opened(string typed, string opened) => Assert.Equal(opened, Browsing.Destination(typed)!.ToString());

    [Theory]
    [InlineData("node.js")]
    [InlineData("R3.50")]
    [InlineData("menu.pdf")]
    [InlineData("info@karoocoffee.co.za")]
    [InlineData("coffee near me")]
    public void What_isnt_is_searched_for(string typed) => Assert.Equal("www.google.com", Browsing.Destination(typed)!.Host);

    [Fact]
    public void Bookmarks_say_when_they_are_full_and_go_back_where_they_were()
    {
        var kept = new BrowserSettings().Keep("A", "https://a.co.za/").Keep("B", "https://b.co.za/").Keep("C", "https://c.co.za/");
        var place = kept.PlaceOf("https://b.co.za");
        Assert.Equal(["A", "B", "C"], kept.Drop("https://b.co.za/").PutBack(kept.Bookmarks[1], place).Bookmarks.Select(b => b.Title));
        Assert.False(kept.IsFull);
        for (var i = 0; !kept.IsFull; i++)
            kept = kept.Keep(null, $"https://site{i}.co.za/");
        Assert.Equal(BrowserSettings.MostBookmarks, kept.Bookmarks.Count);
    }

    [Fact]
    public void Pictures_of_pages_leave_the_temporary_folder_after_a_day()
    {
        var folder = Directory.CreateDirectory(Path.Combine(root, TemporaryFiles.Pages)).FullName;
        var old = Path.Combine(folder, "old.png");
        var fresh = Path.Combine(folder, "fresh.png");
        File.WriteAllText(old, "x");
        File.WriteAllText(fresh, "x");
        File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-3));
        TemporaryFiles.Clear(root, DateTime.UtcNow);
        Assert.False(File.Exists(old));
        Assert.True(File.Exists(fresh));
    }

    // Web helpers

    [Fact]
    public void Json_says_what_is_wrong_and_takes_deep_lists()
    {
        var half = JsonTidy.Tidy("{\n\"a\": \"\\\\ud83d \\ud83d\\ude00\",\n\"b\": \"\\ud83d\"}");
        Assert.False(half.Ok);
        Assert.Contains("half of an emoji", half.Problem, StringComparison.Ordinal);
        Assert.EndsWith("Look at line 3.", half.Problem, StringComparison.Ordinal);
        Assert.True(JsonTidy.Tidy("\"\\ud83d\\ude00\"").Ok);

        var deep = new string('[', 200) + new string(']', 200);
        Assert.Equal(deep, JsonTidy.Tidy(deep, oneLine: true).Text);
        Assert.False(JsonTidy.Tidy(new string('[', 5000) + new string(']', 5000)).Ok);
    }

    [Fact]
    public void Sentences_and_slugs_keep_prices_addresses_and_letters()
    {
        Assert.Equal("Coffee is r3.50 per cup. See karoocoffee.co.za", TextCases.Sentence("COFFEE IS R3.50 PER CUP. SEE KAROOCOFFEE.CO.ZA"));
        Assert.Equal("Really? (Yes.) Good\nNext", TextCases.Sentence("really? (yes.) good\nnext"));
        Assert.Equal("kobenhavn-strasse", TextCases.Slug("København Straße"));
        Assert.Equal("kobenhavn-aebler", ImageRules.Slug("København æbler"));
        Assert.Equal("lodz-cafe", LogoPack.Stem("Łódź Café"));
        Assert.Equal("strasse", ColourPalettes.CssName("Straße"));
    }

    [Fact]
    public void An_address_inside_a_link_isnt_the_links_own()
    {
        var link = UtmLinks.Build("karoocoffee.co.za/go?to=https://a.co.za", "newsletter", null, null);
        Assert.Equal("https://karoocoffee.co.za/go?to=https://a.co.za&utm_source=newsletter", link.Link);
        Assert.Equal("https://karoocoffee.co.za/go?to=https://a.co.za", QrText.Build(QrKind.Link, "karoocoffee.co.za/go?to=https://a.co.za"));
        Assert.Equal("mailto:hi@karoocoffee.co.za", QrText.Build(QrKind.Link, "mailto:hi@karoocoffee.co.za"));
        Assert.Equal("https://karoocoffee.co.za:8080", QrText.Build(QrKind.Link, "karoocoffee.co.za:8080"));
        Assert.Equal("That doesn't look like a phone number.", QrText.Problem(QrKind.Phone, "call me"));
        Assert.Null(QrText.Problem(QrKind.Phone, "082 555 0142"));
        Assert.Null(QrText.Problem(QrKind.Text, new string('a', 1200)));
        Assert.NotNull(QrText.Problem(QrKind.Text, new string('é', 700)));
    }

    [Fact]
    public void Quoted_pictures_in_css_are_left_alone() =>
        Assert.Equal("a{background:url(\"my  cup (1).png\") no-repeat;color:red}", Minify.Css("a { background: url( \"my  cup (1).png\" ) no-repeat; color: red; }"));

    // Pictures and logos

    private string Save(SKBitmap picture, string name)
    {
        var path = Path.Combine(root, name);
        using var data = picture.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(path, data.ToArray());
        return path;
    }

    // Upright lines in threes and fours, whose average is a middling grey.
    private string Lines(int width, int height, SKAlphaType alpha = SKAlphaType.Opaque)
    {
        using var picture = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, alpha));
        using (var canvas = new SKCanvas(picture))
        using (var black = new SKPaint { Color = SKColors.Black })
        {
            canvas.Clear(SKColors.White);
            for (var x = 0; x < width; x += 7)
                canvas.DrawRect(x, 0, 3, height, black);
        }
        return Save(picture, "lines.png");
    }

    private static int Unevenness(byte[] png)
    {
        using var small = SKBitmap.Decode(png);
        var across = Enumerable.Range(4, small.Width - 8).Select(x => (int)small.GetPixel(x, small.Height / 2).Red).ToList();
        return across.Max() - across.Min();
    }

    [Fact]
    public void Fine_lines_stay_smooth_when_a_picture_is_made_much_smaller()
    {
        var lines = Lines(2800, 2800);
        var small = ImageShrinker.Shrink(lines, new ImageJob(140, 0, ImageFormat.Png, 90));
        Assert.Null(small.Problem);
        Assert.InRange(Unevenness(File.ReadAllBytes(small.Output!)), 0, 40);

        using var logo = LogoMaster.Open(lines);
        Assert.InRange(Unevenness(LogoMaker.Icon(logo, 96, null)), 0, 40);

        Assert.InRange(Unevenness(SocialImages.Make(lines, new SocialSize("Test", "test", 140, 140), SocialFocus.Centre, "png")), 0, 40);
    }

    [Fact]
    public void A_phones_wider_colours_are_converted_not_dropped()
    {
        using var wide = SKColorSpace.CreateRgb(SKColorSpaceTransferFn.Srgb, SKColorSpaceXyz.DisplayP3);
        using var picture = new SKBitmap(new SKImageInfo(40, 40, SKColorType.Bgra8888, SKAlphaType.Opaque, wide));
        var pixels = picture.GetPixelSpan();
        for (var i = 0; i < pixels.Length; i += 4)
            (pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]) = (50, 50, 200, 255);
        var path = Save(picture, "phone.png");

        var small = ImageShrinker.Shrink(path, new ImageJob(20, 0, ImageFormat.Png, 90));
        using var shrunk = SKBitmap.Decode(small.Output!);
        Assert.True(shrunk.GetPixel(10, 10).Red > 210, "The red should come out stronger in the usual colours, " + shrunk.GetPixel(10, 10));
        using var social = SKBitmap.Decode(SocialImages.Make(path, new SocialSize("Test", "test", 20, 20), SocialFocus.Centre, "png"));
        Assert.True(social.GetPixel(10, 10).Red > 210);
    }

    [Fact]
    public void A_logo_on_a_rounded_tile_gets_no_plain_white_tile()
    {
        using var tile = new SKBitmap(new SKImageInfo(400, 400, SKColorType.Bgra8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(tile))
        using (var fill = new SKPaint { Color = SKColors.OrangeRed, IsAntialias = true })
        {
            canvas.Clear(SKColors.Transparent);
            canvas.DrawRoundRect(SKRect.Create(0, 0, 400, 400), 70, 70, fill);
        }
        using var logo = LogoMaster.Open(Save(tile, "tile.png"));
        Assert.False(logo.SeeThrough);
        Assert.True(logo.ClearEdges);
        var files = LogoPack.Plan("Tile", 400, false, logo.SeeThrough, logo.ClearEdges);
        Assert.All(files, f => Assert.Equal(LogoInk.Colour, f.Ink));
        Assert.Contains(files, f => f.Back == LogoBack.Transparent);
        Assert.Contains("tile", LogoPack.Warning(400, false, false, true), StringComparison.Ordinal);

        Assert.Contains("only 400 pixels", Favicons.Warning(400, 300, vector: false), StringComparison.Ordinal);
        Assert.Null(Favicons.Warning(400, 300, vector: true));
        Assert.Null(Favicons.Warning(512, 300, vector: false));
    }

    [Fact]
    public void An_svgs_colours_are_the_ones_it_is_drawn_in()
    {
        const string svg = """
            <svg><style>#abc { fill: teal } #dec{stroke:none}</style><text>&#8217;</text>
            <path fill="url(#fff)" stroke="Red"/><use href="#cafe12"/><path style="fill:#1c1d2180;stroke:rgba(232, 89, 12, .5)"/>
            <path fill="#0F08"/><path fill="#12345600" stroke="currentColor"/><stop stop-color="rgb(0% 50% 100%)"/></svg>
            """;
        Assert.Equal(["#008080", "#FF0000", "#1C1D21", "#E8590C", "#00FF00", "#0080FF"], ColourPalettes.FromSvg(svg).Select(c => c.Hex));
    }

    [Fact]
    public void A_brand_sheet_that_cant_be_made_leaves_the_one_there_alone()
    {
        var pdf = Path.Combine(root, "sheet.pdf");
        File.WriteAllText(pdf, "the sheet from yesterday");
        var content = new BrandSheetContent { Name = "Karoo Coffee Roasters and the Great Karoo Trading Company of Graaff-Reinet (Pty) Ltd, established 1887", LogoPath = Path.Combine(root, "gone.svg") };
        var error = Assert.Throws<IOException>(() => BrandSheetMaker.Write(content, pdf));
        Assert.Contains("gone.svg isn't where it was", error.Message, StringComparison.Ordinal);
        Assert.Equal("the sheet from yesterday", File.ReadAllText(pdf));

        BrandSheetMaker.Write(content with { LogoPath = "" }, pdf);
        Assert.Equal(1, PdfText.Pages(File.ReadAllBytes(pdf)));
        Assert.Equal([pdf], Directory.GetFiles(root, "sheet*"));
    }
}
