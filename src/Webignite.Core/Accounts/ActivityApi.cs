namespace Webignite.Core.Accounts;

/// <summary>
/// When this person last used Ignis (a key, a click or a change of page in it), sent with the full sync every 15
/// minutes. Only the time goes, never what was done. Null when Ignis hasn't been used since it started.
/// </summary>
public sealed record ActivityRequest(DateTimeOffset? LastUsed);

/// <summary>
/// One person in the workspace as the owner sees them: when they last used Ignis, and when their Ignis was last
/// open and reached the server. Null when never.
/// </summary>
public sealed record MemberActivity(string Email, string Role, DateTimeOffset? LastUsed, DateTimeOffset? LastConnected);

/// <summary>Everyone in the workspace, for its owner only.</summary>
public sealed record TeamActivity(IReadOnlyList<MemberActivity> Members);

/// <summary>The line under each person in Your organisation, for the workspace's owner.</summary>
public static class ActivityLines
{
    /// <summary>Ignis sends its time with the full sync every 15 minutes, so within 20 it counts as open now.</summary>
    public static readonly TimeSpan OpenWithin = TimeSpan.FromMinutes(20);

    /// <summary>"Last used Ignis 12 minutes ago. Ignis open now." or "Last used Ignis yesterday at 16:05. Ignis last open yesterday at 17:30."</summary>
    public static string Line(MemberActivity member, DateTimeOffset now, TimeZoneInfo zone, IFormatProvider culture)
    {
        var used = member.LastUsed is { } at ? "Last used Ignis " + When(at, now, zone, culture) : "Hasn't used Ignis since this was switched on";
        var open = member.LastConnected switch
        {
            { } seen when now - seen <= OpenWithin => "Ignis open now",
            { } seen => "Ignis last open " + When(seen, now, zone, culture),
            null => null,
        };
        return open is null ? used + "." : $"{used}. {open}.";
    }

    /// <summary>"just now", "12 minutes ago", "today at 09:01", "yesterday at 16:05", "3 Dec at 08:40" or "3 Dec 2025 at 08:40".</summary>
    public static string When(DateTimeOffset at, DateTimeOffset now, TimeZoneInfo zone, IFormatProvider culture)
    {
        var gap = now - at;
        if (gap < TimeSpan.FromMinutes(2))
            return "just now";
        if (gap < TimeSpan.FromHours(1))
            return $"{(int)gap.TotalMinutes} minutes ago";
        var local = TimeZoneInfo.ConvertTime(at, zone).DateTime;
        var day = DateOnly.FromDateTime(local);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        var time = local.ToString("HH:mm", culture);
        return day == today ? $"today at {time}"
            : day == today.AddDays(-1) ? $"yesterday at {time}"
            : $"{day.ToString(day.Year == today.Year ? "d MMM" : "d MMM yyyy", culture)} at {time}";
    }
}
