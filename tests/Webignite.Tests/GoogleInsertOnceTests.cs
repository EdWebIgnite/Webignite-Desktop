using System.Net;
using System.Text;
using Webignite.Core.Calendar;
using Webignite.Core.Phone;
using Webignite.Services.Google;

namespace Webignite.Tests;

public sealed class GoogleInsertOnceTests
{
    [Fact]
    public void The_phones_ids_are_ones_google_takes()
    {
        Assert.True(GoogleEvents.CanBeId(PhoneChange.NewId()));
        Assert.True(GoogleEvents.CanBeId("0123456789abcdefghijklmnopqrstuv"));
        Assert.False(GoogleEvents.CanBeId("abc"));
        Assert.False(GoogleEvents.CanBeId("has-a-dash"));
        Assert.False(GoogleEvents.CanBeId("UPPERCASE"));
        Assert.False(GoogleEvents.CanBeId("wxyz1"));
        Assert.False(GoogleEvents.CanBeId(null));
    }

    [Fact]
    public async Task Asked_again_after_an_answer_that_never_came_it_is_still_one_entry_in_google()
    {
        var google = new Google();
        using var http = new HttpClient(google);
        var tokens = new Webignite.Xero.Auth.MemoryTokenStore();
        tokens.WriteRefreshToken("refresh");
        using var session = new GoogleCalendarSession("id", "secret", http, tokens);
        var id = PhoneChange.NewId();

        var first = await session.InsertEventOnceAsync("me", id, new() { ["summary"] = "Coffee with Pieter" }, TestContext.Current.CancellationToken);
        // The same again, as the PC does when the first answer timed out.
        var second = await session.InsertEventOnceAsync("me", id, new() { ["summary"] = "Coffee with Pieter" }, TestContext.Current.CancellationToken);

        Assert.Equal(id, (string?)first["id"]);
        Assert.Equal(id, (string?)second["id"]);
        Assert.Equal(1, google.Made);
        Assert.Equal(["POST", "POST", "GET"], google.Asked);
    }

    private sealed class Google : HttpMessageHandler
    {
        private string? has;
        public int Made { get; private set; }
        public List<string> Asked { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            if (request.RequestUri!.Host.StartsWith("oauth2", StringComparison.Ordinal))
                return Json("""{"access_token":"t","expires_in":3600}""");
            Asked.Add(request.Method.Method);
            if (request.Method == HttpMethod.Get)
                return Json(has!);
            var body = await request.Content!.ReadAsStringAsync(cancel);
            if (has is not null)
                return new HttpResponseMessage(HttpStatusCode.Conflict);
            Made++;
            has = body;
            return Json(body);
        }

        private static HttpResponseMessage Json(string text) => new(HttpStatusCode.OK) { Content = new StringContent(text, Encoding.UTF8, "application/json") };
    }
}
