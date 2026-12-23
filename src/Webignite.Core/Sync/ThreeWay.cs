using System.Text.Json.Nodes;

namespace Webignite.Core.Sync;

/// <summary>
/// Two people's changes to one record made into one, against the copy both last had: what only one of you changed is
/// kept whoever saved last, and only where you both changed the same thing does the later one win. Lists (a quote's
/// lines) are one thing each, as half of one list and half of another would be neither.
/// </summary>
public static class ThreeWay
{
    /// <summary>
    /// The merged record. <paramref name="agreed"/> is the copy both PCs last had; <paramref name="inside"/> names the
    /// parts that are looked into field by field too, rather than taken whole.
    /// </summary>
    public static JsonObject Merge(JsonObject agreed, JsonObject older, JsonObject newer, IReadOnlySet<string>? inside = null)
    {
        var merged = new JsonObject();
        foreach (var name in newer.Select(p => p.Key).Union(older.Select(p => p.Key)))
        {
            var (was, first, last) = (agreed[name], older[name], newer[name]);
            var keep = JsonNode.DeepEquals(last, was) ? first
                : JsonNode.DeepEquals(first, was) ? last
                : inside?.Contains(name) == true && was is JsonObject w && first is JsonObject f && last is JsonObject l ? Merge(w, f, l)
                : last;
            // Left out rather than null, as the records themselves are written.
            if (keep is not null)
                merged[name] = keep.DeepClone();
        }
        return merged;
    }
}
