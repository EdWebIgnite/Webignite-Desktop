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

    /// <summary>
    /// The same, all the way down, for settings: a list's items are matched by what names them (an id, a sender, a
    /// name) and each is merged on its own, so a company added on one PC and a colour changed on the other both stay.
    /// A list whose items can't be told apart is taken whole from the later one.
    /// </summary>
    public static JsonNode? MergeDeep(JsonNode? agreed, JsonNode? older, JsonNode? newer)
    {
        if (JsonNode.DeepEquals(newer, agreed) || JsonNode.DeepEquals(older, newer))
            return older?.DeepClone();
        if (JsonNode.DeepEquals(older, agreed))
            return newer?.DeepClone();
        if (older is JsonObject first && newer is JsonObject last)
        {
            var was = agreed as JsonObject;
            var merged = new JsonObject();
            foreach (var name in last.Select(p => p.Key).Union(first.Select(p => p.Key)))
            {
                if (MergeDeep(was?[name], first[name], last[name]) is { } keep)
                    merged[name] = keep;
            }
            return merged;
        }
        if (older is JsonArray firsts && newer is JsonArray lasts
            && ByName(agreed as JsonArray ?? []) is { } before && ByName(firsts) is { } one && ByName(lasts) is { } other)
        {
            var merged = new JsonArray();
            // In the later one's order, with what only the other PC added after it.
            foreach (var name in other.Keys.Union(one.Keys))
            {
                if (MergeDeep(before.GetValueOrDefault(name), one.GetValueOrDefault(name), other.GetValueOrDefault(name)) is { } keep)
                    merged.Add(keep);
            }
            return merged;
        }
        return newer?.DeepClone();
    }

    // What names an item of a list, the first of these it has.
    private static readonly string[][] Names =
        [["id"], ["xero_id"], ["sender", "shape"], ["keyword"], ["hex"], ["kind"], ["card_id", "category"], ["category"], ["name"]];

    private static OrderedDictionary<string, JsonNode>? ByName(JsonArray list)
    {
        var all = new OrderedDictionary<string, JsonNode>(StringComparer.Ordinal);
        foreach (var item in list)
        {
            var name = item switch
            {
                JsonValue value => value.ToJsonString(),
                JsonObject o when Names.FirstOrDefault(n => n.All(o.ContainsKey)) is { } parts =>
                    string.Join('\n', parts.Select(p => p + "=" + o[p]?.ToJsonString())),
                _ => null,
            };
            if (name is null || !all.TryAdd(name, item!))
                return null;
        }
        return all;
    }
}
