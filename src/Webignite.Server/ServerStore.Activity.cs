using System.Globalization;

namespace Webignite.Server;

/// <summary>
/// When each person last used Ignis and when their Ignis last reached the server: times only, nothing about what was
/// done. Only the workspace's owner is shown them (<see cref="ActivityService"/>).
/// </summary>
public sealed partial class ServerStore
{
    private static void MakeActivityTable(Microsoft.Data.Sqlite.SqliteConnection db) => Run(db, """
        CREATE TABLE IF NOT EXISTS activity (account_id TEXT PRIMARY KEY, last_used TEXT, last_connected TEXT NOT NULL)
        """);

    /// <summary>
    /// Notes that the account's Ignis reached the server now and, if later than what is kept, when it was last used.
    /// A time from the future is taken as now, so a PC with its clock ahead can't claim to be used later than it was.
    /// </summary>
    public void NoteActivity(string accountId, DateTimeOffset? lastUsed, DateTimeOffset now)
    {
        var used = lastUsed is { } at ? (at > now ? now : at).UtcDateTime.ToString("O", CultureInfo.InvariantCulture) : null;
        Run("""
            INSERT INTO activity (account_id, last_used, last_connected) VALUES ($a, $u, $c)
            ON CONFLICT (account_id) DO UPDATE SET last_connected = $c,
                last_used = CASE WHEN $u IS NOT NULL AND (last_used IS NULL OR $u > last_used) THEN $u ELSE last_used END
            """, ("$a", accountId), ("$u", used), ("$c", now.UtcDateTime.ToString("O", CultureInfo.InvariantCulture)));
    }

    /// <summary>Everyone in a workspace with their times, in the order they joined.</summary>
    public IReadOnlyList<Webignite.Core.Accounts.MemberActivity> Activity(string workspaceId) =>
        Read("""
            SELECT a.email, m.role, t.last_used, t.last_connected FROM members m JOIN accounts a ON a.id = m.account_id
            LEFT JOIN activity t ON t.account_id = m.account_id WHERE m.workspace_id = $w ORDER BY a.created
            """,
            r => new Webignite.Core.Accounts.MemberActivity(r.GetString(0), r.GetString(1), Time(r, 2), Time(r, 3)), ("$w", workspaceId));

    private static DateTimeOffset? Time(Microsoft.Data.Sqlite.SqliteDataReader r, int column) =>
        r.IsDBNull(column) ? null : DateTimeOffset.Parse(r.GetString(column), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);
}
