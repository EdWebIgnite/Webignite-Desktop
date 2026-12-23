using System.Net;
using System.Text.Json.Nodes;
using Webignite.Core.Calendar;
using Webignite.Data;

namespace Webignite.Desktop.Tests;

/// <summary>
/// A stand-in for Google Calendar with one calendar, "sam@bosveld.example": finds an invite by its id, takes a copy in
/// (import), changes, takes out and puts back an event, and gives the dates of one that repeats every week. Each call is
/// kept, with whether Google was to tell the guests.
/// </summary>
internal sealed class FakeGoogle : HttpMessageHandler
{
    public const string Calendar = "sam@bosveld.example";

    public List<JsonObject> Events { get; } = [];
    public List<string> Calls { get; } = [];
    public bool Down { get; set; }

    /// <summary>The app's services over a test's data, signed in to this Google, with Sam's diary read from it.</summary>
    public AppServices Services(TestApp app)
    {
        var services = new AppServices(app.Store) { Secrets = new MemorySecretStore(), TokenStore = new Webignite.Xero.Auth.MemoryTokenStore(), XeroHttp = new HttpClient(this) };
        services.Settings.Google = services.Settings.Google with { ClientId = "id" };
        services.Secrets.Write(AppServices.GoogleSecretName, "secret");
        services.Secrets.Write("google-sign-in", "refresh");
        services.Settings.Diaries = new DiarySettings
        {
            Calendars = [new DiaryCalendar("annelie", "Annelie", "green"), new DiaryCalendar("sam", "Sam", "blue") { GoogleId = Calendar }],
            TheirZone = "Africa/Johannesburg", MyZone = "Africa/Johannesburg",
        };
        return services;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
    {
        if (Down)
            throw new HttpRequestException("No internet");
        var url = request.RequestUri!;
        if (url.Host.StartsWith("oauth2", StringComparison.Ordinal))
            return Json("""{"access_token":"t","expires_in":3600}""");
        var path = Uri.UnescapeDataString(url.AbsolutePath);
        var rest = path[(path.IndexOf("/events", StringComparison.Ordinal) + "/events".Length)..].Trim('/');
        Calls.Add($"{request.Method} {rest}{(url.Query.Contains("sendUpdates=all", StringComparison.Ordinal) ? " telling" : "")}".Trim());
        var body = request.Content is null ? null : JsonNode.Parse(await request.Content.ReadAsStringAsync(cancel)) as JsonObject;
        if (request.Method == HttpMethod.Get)
            return List(rest.EndsWith("/instances", StringComparison.Ordinal) ? Dates(Find(rest[..^"/instances".Length])) : Events.Where(e => (string?)e["iCalUID"] == Asked(url, "iCalUID")));
        if (request.Method == HttpMethod.Post)
        {
            body!["id"] = "g" + (Events.Count + 1);
            body["status"] = "confirmed";
            Events.Add(body);
            return Json(At(body).ToJsonString());
        }
        var one = Find(rest);
        if (request.Method == HttpMethod.Delete)
        {
            one["status"] = "cancelled";
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        }
        foreach (var (name, value) in body!)
            one[name] = value?.DeepClone();
        return Json(At(one).ToJsonString());
    }

    private JsonObject Find(string id) => Events.First(e => (string?)e["id"] == id);

    // Every week from its start, as many times as its COUNT says.
    private static IEnumerable<JsonObject> Dates(JsonObject master)
    {
        var rule = (string)master["recurrence"]![0]!;
        var times = int.Parse(rule.Split("COUNT=")[1].Split(';')[0], System.Globalization.CultureInfo.InvariantCulture);
        for (var n = 0; n < times; n++)
        {
            var date = (JsonObject)master.DeepClone();
            date.Remove("recurrence");
            date["id"] = $"{(string)master["id"]!}_{n}";
            date["recurringEventId"] = (string)master["id"]!;
            foreach (var end in new[] { "start", "end" })
                date[end]!["dateTime"] = DateTime.Parse((string)master[end]!["dateTime"]!, System.Globalization.CultureInfo.InvariantCulture).AddDays(7 * n).ToString("s", System.Globalization.CultureInfo.InvariantCulture) + "+02:00";
            yield return date;
        }
    }

    private static string? Asked(Uri url, string name) => url.Query.TrimStart('?').Split('&').Select(p => p.Split('=', 2)).Where(p => p[0] == name).Select(p => Uri.UnescapeDataString(p[1])).FirstOrDefault();

    private static HttpResponseMessage List(IEnumerable<JsonObject> items) => Json(new JsonObject { ["items"] = new JsonArray([.. items.Select(i => (JsonNode)At(i))]) }.ToJsonString());

    // Google gives times with their offset, whatever zone they were sent in.
    private static JsonObject At(JsonObject item)
    {
        var said = (JsonObject)item.DeepClone();
        foreach (var end in new[] { "start", "end" })
            if ((string?)said[end]?["dateTime"] is { Length: 19 } plain)
                said[end]!["dateTime"] = plain + "+02:00";
        return said;
    }

    private static HttpResponseMessage Json(string text) => new(HttpStatusCode.OK) { Content = new StringContent(text, System.Text.Encoding.UTF8, "application/json") };
}
