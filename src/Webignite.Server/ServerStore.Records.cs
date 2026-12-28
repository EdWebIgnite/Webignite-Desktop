using Microsoft.Data.Sqlite;
using Webignite.Core.Sync;

namespace Webignite.Server;

/// <summary>
/// The workspace's synced records. The server can't read them (they're locked on the PCs with the workspace key);
/// it only keeps the newest copy of each, numbered in the order they arrived so each PC can ask for what's new.
/// </summary>
public sealed partial class ServerStore
{
    /// <summary>Keeps the records as the newest copies, each numbered after everything before it. Returns the last number.</summary>
    public long PutRecords(string workspaceId, IReadOnlyList<SyncRecord> records)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction(); // IMMEDIATE, so two pushes can't take the same numbers
        long seq;
        using (var last = Command(db, LastSql, [("$w", workspaceId)]))
            seq = (long)last.ExecuteScalar()!;
        foreach (var record in records)
        {
            seq++;
            Run(db, """
                INSERT INTO records (workspace_id, kind, id, seq, payload) VALUES ($w, $kind, $id, $seq, $payload)
                ON CONFLICT (workspace_id, kind, id) DO UPDATE SET seq = $seq, payload = $payload
                """, ("$w", workspaceId), ("$kind", record.Kind), ("$id", record.Id), ("$seq", seq), ("$payload", record.Payload));
        }
        if (records.Count > 0)
            Run(db, "INSERT INTO marks (workspace_id, seq, mark) VALUES ($w, $seq, $mark)", ("$w", workspaceId), ("$seq", seq), ("$mark", Guid.NewGuid().ToString("N")));
        transaction.Commit();
        return seq;
    }

    // The last number given out, also when the records that had it were cleared since: a number is never used twice.
    private const string LastSql = """
        SELECT MAX((SELECT COALESCE(MAX(seq), 0) FROM records WHERE workspace_id = $w), (SELECT COALESCE(MAX(seq), 0) FROM marks WHERE workspace_id = $w))
        """;

    // Each push leaves a mark of its own on its last number. A server put back from a backup gives the same numbers out
    // again, but never with the same marks, which is how a PC that read further before is found out.
    private static void MakeMarkTable(SqliteConnection db) =>
        Run(db, "CREATE TABLE IF NOT EXISTS marks (workspace_id TEXT NOT NULL, seq INTEGER NOT NULL, mark TEXT NOT NULL, PRIMARY KEY (workspace_id, seq)) WITHOUT ROWID");

    /// <summary>The mark of the push a number belongs to, or null for one from before pushes were marked.</summary>
    public string? MarkAt(string workspaceId, long seq) =>
        Read("SELECT mark FROM marks WHERE workspace_id = $w AND seq >= $seq ORDER BY seq LIMIT 1", r => r.GetString(0), ("$w", workspaceId), ("$seq", seq)).FirstOrDefault();

    /// <summary>Whether a PC that read up to a number did so before this server was put back from a backup.</summary>
    public bool WasPutBack(string workspaceId, long since, string? mark) =>
        since > LastRecord(workspaceId) || (mark is not null && MarkAt(workspaceId, since) != mark);

    /// <summary>Records changed after a number, oldest first, up to a limit.</summary>
    public IReadOnlyList<SyncRecord> RecordsSince(string workspaceId, long since, int limit) =>
        Read("SELECT kind, id, payload, seq FROM records WHERE workspace_id = $w AND seq > $since ORDER BY seq LIMIT $limit",
            r => new SyncRecord(r.GetString(0), r.GetString(1), r.GetString(2), r.GetInt64(3)),
            ("$w", workspaceId), ("$since", since), ("$limit", limit));

    /// <summary>How much a workspace keeps: its records and their bytes, for the workspace's limit.</summary>
    public (long Records, long Bytes) Usage(string workspaceId) =>
        Read("SELECT COUNT(*), COALESCE(SUM(LENGTH(payload)), 0) FROM records WHERE workspace_id = $w", r => (r.GetInt64(0), r.GetInt64(1)), ("$w", workspaceId)).First();

    /// <summary>How many of these records the workspace holds already, and what those older copies take.</summary>
    public (long Records, long Bytes) Held(string workspaceId, IReadOnlyList<SyncRecord> records)
    {
        using var db = Open();
        long count = 0, bytes = 0;
        foreach (var record in records)
        {
            using var command = Command(db, "SELECT LENGTH(payload) FROM records WHERE workspace_id = $w AND kind = $kind AND id = $id",
                [("$w", workspaceId), ("$kind", record.Kind), ("$id", record.Id)]);
            if (command.ExecuteScalar() is not long length)
                continue;
            count++;
            bytes += length;
        }
        return (count, bytes);
    }

    public long LastRecord(string workspaceId) =>
        Read(LastSql, r => r.GetInt64(0), ("$w", workspaceId)).First();
}
