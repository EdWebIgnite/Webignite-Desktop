using System.Globalization;

namespace Webignite.Core.Assistants;

/// <summary>Times as Claude and ChatGPT are given them: by this PC's clock, as the person sees them, not UTC or a sender's own.</summary>
public static class AssistantTimes
{
    /// <summary>"2026-03-10 14:05".</summary>
    public static string When(this TimeProvider clock, DateTimeOffset at) => Local(clock, at).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    /// <summary>"14:05".</summary>
    public static string TimeOf(this TimeProvider clock, DateTimeOffset at) => Local(clock, at).ToString("HH:mm", CultureInfo.InvariantCulture);

    private static DateTimeOffset Local(TimeProvider clock, DateTimeOffset at) => TimeZoneInfo.ConvertTime(at, clock.LocalTimeZone);
}
