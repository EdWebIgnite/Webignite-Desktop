using System.Globalization;
using Webignite.Core.Accounts;
using Webignite.Server;

namespace Webignite.Tests;

/// <summary>How the times are kept and worded, with no web host: they run on every date in the dates check too.</summary>
public sealed class TeamActivityRuleTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("webignite-activity-rules-").FullName;

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(folder, recursive: true);
    }

    [Fact]
    public void A_time_only_moves_forward_and_one_from_the_future_counts_as_now()
    {
        var kept = new ServerStore(Path.Combine(folder, "activity.db"));
        var now = new DateTimeOffset(2026, 12, 7, 10, 0, 0, TimeSpan.Zero);
        Assert.True(kept.AddAccount(new ServerStore.Account("eddie", "eddie@webignite.co.za", "salt", 1, [1], [1], null, null, -1, 0, null, "wrapped", "hash"),
            "workspace", "Webignite", AccountRoles.Owner, null, "wrapped", now));
        var account = (AccountId: "eddie", WorkspaceId: "workspace");

        kept.NoteActivity(account.AccountId, now.AddMinutes(-5), now);
        // A later sync from a PC that wasn't used since: the time stays.
        kept.NoteActivity(account.AccountId, now.AddMinutes(-30), now.AddMinutes(15));
        var seen = kept.Activity(account.WorkspaceId).Single();
        Assert.Equal(now.AddMinutes(-5), seen.LastUsed);
        Assert.Equal(now.AddMinutes(15), seen.LastConnected);

        // A PC whose clock is ahead can't claim to be used later than it reached the server.
        kept.NoteActivity(account.AccountId, now.AddDays(1), now.AddMinutes(30));
        Assert.Equal(now.AddMinutes(30), kept.Activity(account.WorkspaceId).Single().LastUsed);
    }

    [Theory]
    [InlineData(-1, -1, "Last used Ignis just now. Ignis open now.")]
    [InlineData(-12, -3, "Last used Ignis 12 minutes ago. Ignis open now.")]
    [InlineData(-180, -150, "Last used Ignis today at 09:00. Ignis last open today at 09:30.")]
    [InlineData(-1200, -1140, "Last used Ignis yesterday at 16:00. Ignis last open yesterday at 17:00.")]
    [InlineData(-10080, -10080, "Last used Ignis 30 Nov at 12:00. Ignis last open 30 Nov at 12:00.")]
    public void The_line_says_when_in_words(int usedMinutes, int openMinutes, string expected)
    {
        var now = new DateTimeOffset(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);
        var member = new MemberActivity("jaco@webignite.co.za", AccountRoles.Member, now.AddMinutes(usedMinutes), now.AddMinutes(openMinutes));
        Assert.Equal(expected, ActivityLines.Line(member, now, TimeZoneInfo.Utc, CultureInfo.InvariantCulture));
        Assert.Equal("Hasn't used Ignis since this was switched on.",
            ActivityLines.Line(member with { LastUsed = null, LastConnected = null }, now, TimeZoneInfo.Utc, CultureInfo.InvariantCulture));
    }
}
