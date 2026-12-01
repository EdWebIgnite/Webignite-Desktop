using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Webignite.Core.Clients;
using Webignite.Core.Tasks;
using Webignite.Core.Web;
using Webignite.Data;
using Webignite.Services;
using Webignite.Xero;
using Webignite.Xero.Auth;

namespace Webignite.Tests;

/// <summary>The background checks, run against fake Xero, fake DNS and a fake website visit.</summary>
public sealed class ServicesTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("webignite-").FullName;
    private readonly LocalStore store;
    private static readonly DateTimeOffset Now = new(2026, 11, 3, 9, 0, 0, TimeSpan.FromHours(2));

    public ServicesTests() => store = new LocalStore(Path.Combine(folder, "test.db"), new Vault(RandomNumberGenerator.GetBytes(32)));

    // Payments

    private static XeroApi Api(HttpMessageHandler handler)
    {
        var tokens = new MemoryTokenStore();
        tokens.WriteRefreshToken("refresh");
        var http = new HttpClient(handler);
        return new XeroApi(new XeroSession(new XeroOptions { ClientId = "abc" }, http, tokens), http, "t1");
    }

    [Fact]
    public async Task A_paid_invoice_is_saved_as_paid_announced_and_its_chase_to_do_ticked_off()
    {
        var invoice = store.Save(new StoredDocument
        {
            Id = "inv1",
            Document = Samples.Completed(Samples.NewInvoice(Samples.Priced("Work", 1, 1000m))),
            Status = DocumentStatus.InXero,
            Xero = new()
            {
                Id = "x1",
                Number = "INV-0001",
                Checked = Now.AddHours(-1),
                AmountPaid = 0m,
                AmountDue = 1000m,
            },
        });
        store.SaveTask(new TaskItem { Id = "t1", Title = "Chase INV-0001", DocumentId = invoice.Id, AutoKey = "invoice-overdue:inv1" });
        var xero = new FakeXero("""{"InvoiceID":"x1","Status":"PAID","AmountDue":0,"AmountPaid":1000,"FullyPaidOnDate":"/Date(1762128000000+0000)/"}""");
        var watch = new PaymentWatch(store, () => Api(xero), new FixedClock(Now));

        var (news, problem) = await watch.RunAsync(TestContext.Current.CancellationToken);

        Assert.Null(problem);
        var payment = Assert.Single(news);
        Assert.Equal(1000m, payment.Amount);
        Assert.True(payment.PaidInFull);
        Assert.Equal(Settlement.Paid, store.Get("inv1")!.Settled?.As);
        Assert.True(store.ListTasks().Single(t => t.Id == "t1").Done);
        Assert.Equal(Now, watch.LastRun);
        Assert.False(watch.Due(Now.AddMinutes(10)));
        Assert.True(watch.Due(Now.AddMinutes(31)));
    }

    [Fact]
    public async Task Without_Xero_the_check_says_so_and_changes_nothing()
    {
        var watch = new PaymentWatch(store, () => null, new FixedClock(Now));
        var (news, problem) = await watch.RunAsync(TestContext.Current.CancellationToken);
        Assert.Empty(news);
        Assert.Equal("Connect Xero in Settings first.", problem);
        Assert.Null(watch.LastRun);
    }

    [Fact]
    public async Task A_Xero_outage_is_a_problem_to_show_not_a_crash()
    {
        store.Save(new StoredDocument { Id = "inv1", Document = Samples.Completed(Samples.NewInvoice()), Status = DocumentStatus.InXero, Xero = new() { Id = "x1" } });
        var watch = new PaymentWatch(store, () => Api(new FakeXero(null)), new FixedClock(Now));
        var (_, problem) = await watch.RunAsync(TestContext.Current.CancellationToken);
        Assert.StartsWith("Couldn't read payments from Xero", problem);
        Assert.Equal(Now, watch.LastTry);
        Assert.Null(watch.LastRun);
    }

    private sealed class FakeXero(string? invoiceJson) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            if (request.RequestUri!.Host == "identity.xero.com")
                return Task.FromResult(Json("""{"access_token":"a","refresh_token":"r","expires_in":1800}"""));
            if (invoiceJson is null)
                throw new HttpRequestException("connection reset");
            return Task.FromResult(Json(new JsonObject { ["Invoices"] = new JsonArray(JsonNode.Parse(invoiceJson)) }.ToJsonString()));
        }

        private static HttpResponseMessage Json(string json) =>
            new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now.ToUniversalTime();
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.CreateCustomTimeZone("sast", now.Offset, "SAST", "SAST");
    }

    public void Dispose()
    {
        store.Dispose();
        Directory.Delete(folder, recursive: true);
    }
}
