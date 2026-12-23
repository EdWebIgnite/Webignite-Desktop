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
        using (var last = Command(db, "SELECT COALESCE(MAX(seq), 0) FROM records WHERE workspace_id = $w", [("$w", workspaceId)]))
            seq = (long)last.ExecuteScalar()!;
        foreach (var record in records)
        {
            seq++;
            Run(db, """
                INSERT INTO records (workspace_id, kind, id, seq, payload) VALUES ($w, $kind, $id, $seq, $payload)
                ON CONFLICT (workspace_id, kind, id) DO UPDATE SET seq = $seq, payload = $payload
                """, ("$w", workspaceId), ("$kind", record.Kind), ("$id", record.Id), ("$seq", seq), ("$payload", record.Payload));
        }
        transaction.Commit();
        return seq;
    }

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
        Read("SELECT COALESCE(MAX(seq), 0) FROM records WHERE workspace_id = $w", r => r.GetInt64(0), ("$w", workspaceId)).First();
}
