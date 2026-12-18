using Webignite.Core.Tools;

namespace Webignite.Core.Calendar;

/// <summary>The time zones offered in Settings, Diaries and hours.</summary>
public static class ZoneChoices
{
    /// <summary>The time zones offered, the common ones for working with the UK from abroad first.</summary>
    public static readonly IReadOnlyList<(string Id, string Name)> Zones = WithThisPc(
    [
        ("Europe/London", "UK"), ("Africa/Johannesburg", "South Africa"), ("Europe/Dublin", "Ireland"), ("Europe/Paris", "Central Europe"),
        ("Asia/Dubai", "Dubai"), ("America/New_York", "US Eastern"), ("America/Los_Angeles", "US Pacific"), ("Australia/Sydney", "Sydney"),
    ], TimeZones.Pc);

    /// <summary>The zones offered, with this PC's own added at the end when it isn't one of them, so it can always be picked.</summary>
    internal static IReadOnlyList<(string Id, string Name)> WithThisPc(IReadOnlyList<(string Id, string Name)> zones, string pc) =>
        zones.Any(z => z.Id == pc) ? zones : [.. zones, (pc, TimeZones.Label(pc))];
}
