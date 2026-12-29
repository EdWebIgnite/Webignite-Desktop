using System.Globalization;
using System.Text.Json;

namespace Webignite.Core.Phone;

/// <summary>A newer Ignis for the phone: its number, the name people see, and where its APK downloads from.</summary>
public sealed record PhoneRelease(int Version, string Name, Uri Download);

/// <summary>
/// Ignis on the phone looks on GitHub for a newer version of itself. GitHub's Android build publishes each one as a
/// pre-release tagged <c>phone-{number}</c> with the APK attached; pre-release, so the PC app's own update check
/// (which skips pre-releases) never mistakes it for a PC release.
/// </summary>
public static class PhoneUpdates
{
    public const string Releases = "https://api.github.com/repos/EdWebIgnite/Webignite-Desktop/releases?per_page=100";

    public const string TagStart = "phone-";

    /// <summary>How often the app looks, at most, when it's opened.</summary>
    public static readonly TimeSpan CheckEvery = TimeSpan.FromHours(12);

    public static bool Due(DateTimeOffset? lastChecked, DateTimeOffset now) => lastChecked is not { } last || now - last >= CheckEvery || now < last;

    /// <summary>The newest phone release in GitHub's list of releases that is newer than the one installed, if any.</summary>
    public static PhoneRelease? Newest(string releasesJson, int installed)
    {
        using var document = JsonDocument.Parse(releasesJson);
        if (document.RootElement.ValueKind != JsonValueKind.Array)
            return null;
        PhoneRelease? best = null;
        foreach (var release in document.RootElement.EnumerateArray())
        {
            if (release.ValueKind != JsonValueKind.Object || Bool(release, "draft")
                || Text(release, "tag_name") is not { } tag || !tag.StartsWith(TagStart, StringComparison.Ordinal)
                || !int.TryParse(tag.AsSpan(TagStart.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var version)
                || version <= installed || (best is not null && version <= best.Version)
                || Apk(release) is not { } download)
                continue;
            best = new PhoneRelease(version, Text(release, "name") is { Length: > 0 } name ? name : "Ignis " + version, download);
        }
        return best;
    }

    private static Uri? Apk(JsonElement release)
    {
        if (!release.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
            return null;
        foreach (var asset in assets.EnumerateArray())
        {
            if (asset.ValueKind == JsonValueKind.Object
                && Text(asset, "name") is { } name && name.EndsWith(".apk", StringComparison.OrdinalIgnoreCase)
                && Text(asset, "browser_download_url") is { } url
                && Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps
                && uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase))
                return uri;
        }
        return null;
    }

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static bool Bool(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;
}
