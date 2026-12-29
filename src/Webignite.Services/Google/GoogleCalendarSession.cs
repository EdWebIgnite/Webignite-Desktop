using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Webignite.Xero.Auth;

namespace Webignite.Services.Google;

/// <summary>
/// Signs in to Google from the desktop (the person's own browser, back to this PC) and reads and changes the
/// calendars looked after. The client id and secret are Webignite's own Google app, typed in Settings (a desktop
/// app's secret isn't secret, but it stays off the code all the same); the refresh token lives in Credential
/// Manager. Only what the person clicks is ever written: a proposed change to one event.
/// </summary>
public sealed class GoogleCalendarSession(string clientId, string clientSecret, HttpClient http, ITokenStore store, TimeProvider? clock = null) : IDisposable
{
    public const int RedirectPort = 53682;
    private const string Scope = "https://www.googleapis.com/auth/calendar.events https://www.googleapis.com/auth/calendar.readonly";
    private const string Api = "https://www.googleapis.com/calendar/v3/";
    private readonly TimeProvider clock = clock ?? TimeProvider.System;
    private readonly SemaphoreSlim gate = new(1, 1);
    private (string Token, DateTimeOffset Until)? access;

    public bool HasSavedSignIn => store.ReadRefreshToken() is not null;

    public void Dispose() => gate.Dispose();

    private static string RedirectUri => $"http://localhost:{RedirectPort}/callback/";

    /// <summary>Opens Google's sign-in in the person's browser and waits for them to finish.</summary>
    public async Task SignInAsync(Func<Uri, Task> openBrowser, CancellationToken cancel)
    {
        var verifier = Pkce.NewVerifier();
        var state = Pkce.NewState();
        using var receiver = new LoopbackReceiver(RedirectPort, "Google");
        var query = string.Join("&", new Dictionary<string, string>
        {
            ["response_type"] = "code",
            ["client_id"] = clientId,
            ["redirect_uri"] = RedirectUri,
            ["scope"] = Scope,
            ["state"] = state,
            ["code_challenge"] = Pkce.Challenge(verifier),
            ["code_challenge_method"] = "S256",
            ["access_type"] = "offline",
            ["prompt"] = "consent",
        }.Select(p => p.Key + "=" + Uri.EscapeDataString(p.Value)));
        await openBrowser(new Uri("https://accounts.google.com/o/oauth2/v2/auth?" + query));
        var code = await receiver.WaitForCodeAsync(state, cancel);
        await ExchangeAsync(new()
        {
            ["grant_type"] = "authorization_code",
            ["client_id"] = clientId,
            ["client_secret"] = clientSecret,
            ["code"] = code,
            ["redirect_uri"] = RedirectUri,
            ["code_verifier"] = verifier,
        }, cancel);
    }

    public void SignOut()
    {
        store.Clear();
        access = null;
    }

    private async Task<string> TokenAsync(CancellationToken cancel)
    {
        await gate.WaitAsync(cancel);
        try
        {
            if (access is { } a && clock.GetUtcNow() < a.Until - TimeSpan.FromMinutes(1))
                return a.Token;
            var refresh = store.ReadRefreshToken() ?? throw new GoogleCalendarException("Not signed in to Google.");
            await ExchangeAsync(new()
            {
                ["grant_type"] = "refresh_token",
                ["client_id"] = clientId,
                ["client_secret"] = clientSecret,
                ["refresh_token"] = refresh,
            }, cancel);
            return access!.Value.Token;
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task ExchangeAsync(Dictionary<string, string> form, CancellationToken cancel)
    {
        using var response = await http.PostAsync(new Uri("https://oauth2.googleapis.com/token"), new FormUrlEncodedContent(form), cancel);
        if (!response.IsSuccessStatusCode)
        {
            if (form["grant_type"] == "refresh_token" && (int)response.StatusCode is 400 or 401)
            {
                SignOut();
                throw new GoogleCalendarException("The Google sign-in has expired or was taken back. Connect Google again in Settings, Diaries and hours.");
            }
            throw new GoogleCalendarException($"Google sign-in failed ({(int)response.StatusCode}).");
        }
        var token = await response.Content.ReadFromJsonAsync<TokenReply>(CancellationToken.None)
                    ?? throw new GoogleCalendarException("Google sent an empty sign-in reply.");
        // Google sends a refresh token on the first sign-in only; a refresh keeps the one there is.
        if (token.RefreshToken is { Length: > 0 } refresh)
            store.WriteRefreshToken(refresh);
        access = (token.AccessToken, clock.GetUtcNow().AddSeconds(token.ExpiresIn));
    }

    /// <summary>The calendars the signed-in account can see: id and name.</summary>
    public async Task<IReadOnlyList<(string Id, string Name)>> CalendarsAsync(CancellationToken cancel)
    {
        var reply = await SendAsync(HttpMethod.Get, "users/me/calendarList?minAccessRole=reader", null, cancel);
        return [.. (reply["items"] as JsonArray ?? []).OfType<JsonObject>()
            .Select(c => (Id: (string?)c["id"] ?? "", Name: (string?)c["summaryOverride"] ?? (string?)c["summary"] ?? ""))
            .Where(c => c.Id.Length > 0)];
    }

    /// <summary>A calendar's events between two days (the first included, the second not), repeating ones as each time.</summary>
    public async Task<IReadOnlyList<JsonObject>> EventsAsync(string calendarId, DateTimeOffset from, DateTimeOffset to, CancellationToken cancel)
    {
        var items = new List<JsonObject>();
        string? page = null;
        do
        {
            var path = $"calendars/{Uri.EscapeDataString(calendarId)}/events?singleEvents=true&orderBy=startTime&maxResults=250"
                + $"&timeMin={Uri.EscapeDataString(from.ToString("o", System.Globalization.CultureInfo.InvariantCulture))}"
                + $"&timeMax={Uri.EscapeDataString(to.ToString("o", System.Globalization.CultureInfo.InvariantCulture))}"
                + (page is null ? "" : "&pageToken=" + Uri.EscapeDataString(page));
            var reply = await SendAsync(HttpMethod.Get, path, null, cancel);
            items.AddRange((reply["items"] as JsonArray ?? []).OfType<JsonObject>());
            page = (string?)reply["nextPageToken"];
        }
        while (page is not null && items.Count < 2000);
        return items;
    }

    /// <summary>What Google has of a meeting, by its invite's own id: the meeting itself, and any one date of it that was changed.</summary>
    public async Task<IReadOnlyList<JsonObject>> InviteAsync(string calendarId, string inviteId, CancellationToken cancel) =>
        Items(await SendAsync(HttpMethod.Get, $"calendars/{Uri.EscapeDataString(calendarId)}/events?iCalUID={Uri.EscapeDataString(inviteId)}", null, cancel));

    /// <summary>The dates of a repeating event between two moments.</summary>
    public async Task<IReadOnlyList<JsonObject>> DatesAsync(string calendarId, string eventId, DateTimeOffset from, DateTimeOffset to, CancellationToken cancel) =>
        Items(await SendAsync(HttpMethod.Get, $"calendars/{Uri.EscapeDataString(calendarId)}/events/{Uri.EscapeDataString(eventId)}/instances?maxResults=250"
            + $"&timeMin={Uri.EscapeDataString(from.ToString("o", System.Globalization.CultureInfo.InvariantCulture))}"
            + $"&timeMax={Uri.EscapeDataString(to.ToString("o", System.Globalization.CultureInfo.InvariantCulture))}", null, cancel));

    private static IReadOnlyList<JsonObject> Items(JsonObject reply) => [.. (reply["items"] as JsonArray ?? []).OfType<JsonObject>()];

    /// <summary>Puts a meeting from an invite in Google as a copy of the person's own; nobody is told. Returns the event as Google has it.</summary>
    public Task<JsonObject> ImportEventAsync(string calendarId, JsonObject fields, CancellationToken cancel) =>
        SendAsync(HttpMethod.Post, $"calendars/{Uri.EscapeDataString(calendarId)}/events/import", fields, cancel);

    /// <summary>Changes one event in Google: only the fields given. Used for a change the person clicked.</summary>
    /// <param name="tell">Whether Google mails the others on it. Off for an invite's meeting, whose organiser was mailed from here.</param>
    public Task<JsonObject> PatchEventAsync(string calendarId, string eventId, JsonObject fields, CancellationToken cancel, bool tell = true) =>
        SendAsync(HttpMethod.Patch, $"calendars/{Uri.EscapeDataString(calendarId)}/events/{Uri.EscapeDataString(eventId)}?sendUpdates={(tell ? "all" : "none")}", fields, cancel);

    /// <summary>Adds one event in Google, the person clicked (a booking or a task block): invitations go to those on it. Returns the event as Google has it.</summary>
    public Task<JsonObject> InsertEventAsync(string calendarId, JsonObject fields, CancellationToken cancel) =>
        SendAsync(HttpMethod.Post, $"calendars/{Uri.EscapeDataString(calendarId)}/events?sendUpdates=all", fields, cancel);

    /// <summary>
    /// Adds one event under an id of our own (<see cref="GoogleEvents.CanBeId"/>), so that asking twice makes one: Google
    /// refuses the second with 409, and the event is fetched as it has it. For what is asked again when the first answer
    /// never came, as an entry added on the phone is.
    /// </summary>
    public async Task<JsonObject> InsertEventOnceAsync(string calendarId, string eventId, JsonObject fields, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(fields);
        fields["id"] = eventId;
        try
        {
            return await InsertEventAsync(calendarId, fields, cancel);
        }
        catch (GoogleCalendarException e) when (e.Status == 409)
        {
            return await SendAsync(HttpMethod.Get, $"calendars/{Uri.EscapeDataString(calendarId)}/events/{Uri.EscapeDataString(eventId)}", null, cancel);
        }
    }

    /// <summary>Takes one event out of Google: the Undo of one just added here, or a meeting that was cancelled or declined.</summary>
    public Task<JsonObject> DeleteEventAsync(string calendarId, string eventId, CancellationToken cancel, bool tell = true) =>
        SendAsync(HttpMethod.Delete, $"calendars/{Uri.EscapeDataString(calendarId)}/events/{Uri.EscapeDataString(eventId)}?sendUpdates={(tell ? "all" : "none")}", null, cancel);

    private async Task<JsonObject> SendAsync(HttpMethod method, string path, JsonObject? body, CancellationToken cancel)
    {
        using var request = new HttpRequestMessage(method, new Uri(Api + path));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await TokenAsync(cancel));
        if (body is not null)
            request.Content = JsonContent.Create(body);
        using var response = await http.SendAsync(request, cancel);
        // Taking out one that somebody already took out there: it's gone, as was asked.
        if (method == HttpMethod.Delete && response.StatusCode is System.Net.HttpStatusCode.NotFound or System.Net.HttpStatusCode.Gone)
            return [];
        if (!response.IsSuccessStatusCode)
            throw new GoogleCalendarException((int)response.StatusCode switch
            {
                403 => "Google says this account can't do that on this calendar.",
                404 => "Google doesn't have that calendar or event any more.",
                _ => $"Google Calendar answered {(int)response.StatusCode}.",
            }, (int)response.StatusCode);
        // A delete answers with nothing.
        if (response.Content.Headers.ContentLength == 0 || response.StatusCode == System.Net.HttpStatusCode.NoContent)
            return [];
        return await response.Content.ReadFromJsonAsync<JsonObject>(cancel) ?? [];
    }

    private sealed record TokenReply(
        [property: JsonPropertyName("access_token")] string AccessToken,
        [property: JsonPropertyName("refresh_token")] string? RefreshToken,
        [property: JsonPropertyName("expires_in")] int ExpiresIn);
}

public sealed class GoogleCalendarException(string message, int status = 0) : Exception(message)
{
    /// <summary>What Google answered, such as 409 for an id it has already; 0 when it never got that far.</summary>
    public int Status { get; } = status;
}
