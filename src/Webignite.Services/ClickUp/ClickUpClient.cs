using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Webignite.Core.Projects;

namespace Webignite.Services.ClickUp;

/// <summary>
/// ClickUp's API with the person's own API token (ClickUp, Settings, Apps), kept in Credential Manager. Reads the
/// workspaces, lists and the tasks assigned to the person; creates a task or ticks one off only when the person
/// clicks to.
/// </summary>
public sealed class ClickUpClient(string token, HttpClient http)
{
    private const string Api = "https://api.clickup.com/api/v2/";

    /// <summary>The person the token belongs to: their user id and name.</summary>
    public async Task<(long Id, string Name)> MeAsync(CancellationToken cancel)
    {
        var user = (await SendAsync(HttpMethod.Get, "user", null, cancel))["user"];
        return ((long?)user?["id"] ?? 0, (string?)user?["username"] ?? "");
    }

    /// <summary>The workspaces the token reaches.</summary>
    public async Task<IReadOnlyList<(string Id, string Name)>> WorkspacesAsync(CancellationToken cancel) =>
        [.. ((await SendAsync(HttpMethod.Get, "team", null, cancel))["teams"] as JsonArray ?? []).OfType<JsonObject>()
            .Select(t => ((string?)t["id"] ?? "", (string?)t["name"] ?? "")).Where(t => t.Item1.Length > 0)];

    /// <summary>Every list in a workspace, as "Space / Folder / List", for picking where tasks go.</summary>
    public async Task<IReadOnlyList<(string Id, string Name)>> ListsAsync(string teamId, CancellationToken cancel)
    {
        var lists = new List<(string, string)>();
        foreach (var space in ((await SendAsync(HttpMethod.Get, $"team/{teamId}/space?archived=false", null, cancel))["spaces"] as JsonArray ?? []).OfType<JsonObject>())
        {
            var (spaceId, spaceName) = ((string?)space["id"], (string?)space["name"] ?? "");
            foreach (var list in ((await SendAsync(HttpMethod.Get, $"space/{spaceId}/list?archived=false", null, cancel))["lists"] as JsonArray ?? []).OfType<JsonObject>())
                lists.Add(((string?)list["id"] ?? "", $"{spaceName} / {(string?)list["name"]}"));
            foreach (var folder in ((await SendAsync(HttpMethod.Get, $"space/{spaceId}/folder?archived=false", null, cancel))["folders"] as JsonArray ?? []).OfType<JsonObject>())
                foreach (var list in (folder["lists"] as JsonArray ?? []).OfType<JsonObject>())
                    lists.Add(((string?)list["id"] ?? "", $"{spaceName} / {(string?)folder["name"]} / {(string?)list["name"]}"));
        }
        return lists;
    }

    /// <summary>The open tasks assigned to a person in a workspace, a page at a time up to a few hundred.</summary>
    public async Task<IReadOnlyList<ClickUpTask>> AssignedAsync(string teamId, long userId, CancellationToken cancel)
    {
        var tasks = new List<ClickUpTask>();
        for (var page = 0; page < 5; page++)
        {
            var reply = await SendAsync(HttpMethod.Get, $"team/{teamId}/task?assignees[]={userId}&subtasks=true&include_closed=false&page={page}", null, cancel);
            var items = (reply["tasks"] as JsonArray ?? []).Select(Webignite.Core.Projects.ClickUp.Read).OfType<ClickUpTask>().ToList();
            tasks.AddRange(items);
            if ((bool?)reply["last_page"] != false || items.Count == 0)
                break;
        }
        return tasks;
    }

    /// <summary>Makes a task in a list; returns the new task. Only for a click on Send to ClickUp.</summary>
    public async Task<ClickUpTask> CreateAsync(string listId, JsonObject body, CancellationToken cancel) =>
        Webignite.Core.Projects.ClickUp.Read(await SendAsync(HttpMethod.Post, $"list/{listId}/task", body, cancel))
        ?? throw new ClickUpException("ClickUp didn't say what it made.");

    /// <summary>Ticks a task off in ClickUp: its list's closed status. Only for a click.</summary>
    public async Task CloseAsync(string taskId, CancellationToken cancel)
    {
        var task = await SendAsync(HttpMethod.Get, $"task/{taskId}", null, cancel);
        var listId = (string?)task["list"]?["id"] ?? throw new ClickUpException("ClickUp didn't say which list the task is in.");
        var statuses = (await SendAsync(HttpMethod.Get, $"list/{listId}", null, cancel))["statuses"] as JsonArray ?? [];
        var closed = statuses.OfType<JsonObject>().LastOrDefault(s => (string?)s["type"] is "closed" or "done")?["status"]?.GetValue<string>()
            ?? throw new ClickUpException("That ClickUp list has no closed status to tick it off with.");
        await SendAsync(HttpMethod.Put, $"task/{taskId}", new JsonObject { ["status"] = closed }, cancel);
    }

    private async Task<JsonObject> SendAsync(HttpMethod method, string path, JsonObject? body, CancellationToken cancel)
    {
        using var request = new HttpRequestMessage(method, new Uri(Api + path));
        request.Headers.TryAddWithoutValidation("Authorization", token);
        if (body is not null)
            request.Content = JsonContent.Create(body);
        using var response = await http.SendAsync(request, cancel);
        if (!response.IsSuccessStatusCode)
            throw new ClickUpException((int)response.StatusCode switch
            {
                401 => "ClickUp didn't accept the API token. Check it in Settings, ClickUp.",
                404 => "ClickUp doesn't have that any more.",
                429 => "ClickUp asked to slow down. It will try again shortly.",
                _ => $"ClickUp answered {(int)response.StatusCode}.",
            });
        return await response.Content.ReadFromJsonAsync<JsonObject>(cancel) ?? [];
    }
}

public sealed class ClickUpException(string message) : Exception(message);
