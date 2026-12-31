using System.Globalization;
using System.Text.Json;

namespace Webignite.Core.Web;

public sealed record SpeedMetric(string Label, string Value, bool Problem);

/// <summary>Google's PageSpeed result, as a score out of 100, the main timings and what would help most.</summary>
public sealed record SpeedReport(int Score, IReadOnlyList<SpeedMetric> Metrics, IReadOnlyList<string> Fixes)
{
    /// <summary>Google's own bands: 90 and up is good, under 50 is poor.</summary>
    public string Verdict => Score >= 90 ? "Fast" : Score >= 50 ? "Needs work" : "Slow";
    public bool Problem => Score < 50;

    public const int MaxFixes = 5;

    // The timings shown, with Google's "good" limits (ms, or unitless for layout shift).
    private static readonly (string Id, string Label, double Good)[] Shown =
    [
        ("largest-contentful-paint", "Main content shows", 2500),
        ("first-contentful-paint", "First thing shows", 1800),
        ("total-blocking-time", "Page frozen for", 200),
        ("cumulative-layout-shift", "Things jumping about", 0.1),
        ("speed-index", "Looks loaded", 3400),
    ];

    public static SpeedReport Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var lighthouse = doc.RootElement.GetProperty("lighthouseResult");
        var score = lighthouse.GetProperty("categories").GetProperty("performance").TryGetProperty("score", out var s) && s.ValueKind == JsonValueKind.Number
            ? (int)Math.Round(s.GetDouble() * 100)
            // Google couldn't finish: no score isn't a score of 0.
            : throw new JsonException("The test came back without a score.");
        var audits = lighthouse.GetProperty("audits");

        var metrics = new List<SpeedMetric>();
        foreach (var (id, label, good) in Shown)
        {
            if (!audits.TryGetProperty(id, out var audit))
                continue;
            var shown = audit.TryGetProperty("displayValue", out var d) ? (d.GetString() ?? "").Replace(' ', ' ') : "";
            var value = audit.TryGetProperty("numericValue", out var n) && n.ValueKind == JsonValueKind.Number ? n.GetDouble() : 0;
            metrics.Add(new SpeedMetric(label, shown, value > good));
        }

        // What would save the most time, biggest first, then what is only known to be wrong.
        var fixes = new List<(double Saving, double Score, string Text)>();
        foreach (var audit in audits.EnumerateObject())
        {
            var a = audit.Value;
            if (Insights.TryGetValue(audit.Name, out var words))
            {
                if (a.TryGetProperty("score", out var passed) && passed.ValueKind == JsonValueKind.Number && passed.GetDouble() is < 0.9 and var how)
                    fixes.Add(Insight(a, words, how));
                continue;
            }
            if (!a.TryGetProperty("details", out var details) || details.ValueKind != JsonValueKind.Object
                || !details.TryGetProperty("type", out var type) || type.GetString() != "opportunity")
                continue;
            var saving = details.TryGetProperty("overallSavingsMs", out var ms) && ms.ValueKind == JsonValueKind.Number ? ms.GetDouble() : 0;
            if (saving < 100 || !a.TryGetProperty("title", out var title))
                continue;
            fixes.Add((saving, 0, $"{title.GetString()} (saves about {Seconds(saving)})"));
        }

        return new SpeedReport(score, metrics, fixes.OrderByDescending(f => f.Saving).ThenBy(f => f.Score).Take(MaxFixes).Select(f => f.Text).ToList());
    }

    // Google's advice in its present shape ("insights"): each says how much sooner a timing would be, or how much less
    // would be fetched. Its own titles name a subject ("Font display"), so what to do is said here.
    private static readonly Dictionary<string, string> Insights = new(StringComparer.Ordinal)
    {
        ["image-delivery-insight"] = "Make the pictures smaller, or save them as WebP or AVIF",
        ["render-blocking-insight"] = "Load the CSS and scripts that hold the page up later",
        ["cache-insight"] = "Let browsers keep files for longer, so a second visit is quicker",
        ["document-latency-insight"] = "Make the server answer sooner, without redirects and with compression on",
        ["lcp-discovery-insight"] = "Let the browser find the main picture sooner (no lazy loading on it)",
        ["font-display-insight"] = "Show the words while the fonts are still loading (font-display: swap)",
        ["cls-culprits-insight"] = "Stop things jumping about: give pictures and embeds a width and height",
        ["dom-size-insight"] = "Use fewer elements on the page",
        ["duplicated-javascript-insight"] = "Load each script library once",
        ["legacy-javascript-insight"] = "Leave out the JavaScript that only old browsers need",
        ["forced-reflow-insight"] = "Fix the scripts that make the browser lay the page out again and again",
        ["network-dependency-tree-insight"] = "Have fewer files that wait for one another before the page shows",
        ["third-parties-insight"] = "Cut down on scripts from other companies",
        ["viewport-insight"] = "Set the page up for phones (a viewport tag)",
        ["modern-http-insight"] = "Serve the site over HTTP/2 or newer",
    };

    private static (double Saving, double Score, string Text) Insight(JsonElement audit, string words, double score)
    {
        var saving = 0d;
        if (audit.TryGetProperty("metricSavings", out var savings) && savings.ValueKind == JsonValueKind.Object)
            foreach (var one in savings.EnumerateObject())
                // The jumping about (CLS) isn't a time.
                if (one.Name != "CLS" && one.Value.ValueKind == JsonValueKind.Number)
                    saving = Math.Max(saving, one.Value.GetDouble());
        if (saving >= 100)
            return (saving, score, $"{words} (saves about {Seconds(saving)})");
        const string size = "Est savings of ";
        var shown = audit.TryGetProperty("displayValue", out var d) && d.ValueKind == JsonValueKind.String ? (d.GetString() ?? "").Replace('\u00a0', ' ') : "";
        return (0, score, shown.StartsWith(size, StringComparison.Ordinal) ? $"{words} (saves about {shown[size.Length..]})" : words);
    }

    private static string Seconds(double ms) =>
        ms < 1000 ? $"{Math.Round(ms / 10) * 10:0} ms" : string.Create(CultureInfo.InvariantCulture, $"{ms / 1000:0.0} s");

    /// <summary>The address Google is asked to test, with https:// added when it's missing.</summary>
    public static string? Address(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
            return null;
        var text = input.Trim();
        if (!text.Contains("://", StringComparison.Ordinal))
            text = "https://" + text;
        return Uri.TryCreate(text, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" && uri.Host.Contains('.')
            ? uri.ToString()
            : null;
    }
}
