using Webignite.Core.Sync;

namespace Webignite.Server;

/// <summary>
/// The space a workspace takes, by kind of record, and old file parts taken off when the owner asks. The server can't
/// read the records, so the owner's Ignis says which parts are old; only parts of files can go.
/// </summary>
public sealed partial class ServerStore
{
    public IReadOnlyList<KindSpace> SpaceByKind(string workspaceId) =>
        Read("SELECT kind, COUNT(*), COALESCE(SUM(LENGTH(payload)), 0) FROM records WHERE workspace_id = $w GROUP BY kind ORDER BY kind",
            r => new KindSpace(r.GetString(0), r.GetInt64(1), r.GetInt64(2)), ("$w", workspaceId));

    /// <summary>The database file with its write-ahead log, as it takes space on the disk.</summary>
    public long DatabaseBytes() =>
        new[] { DatabasePath, DatabasePath + "-wal" }.Where(File.Exists).Sum(f => new FileInfo(f).Length);

    /// <summary>Takes the parts off, in one go; anything but a part of a file is left alone. Gives how many went and their bytes.</summary>
    public ClearReply ClearParts(string workspaceId, IReadOnlyList<ClearedPart> parts)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction();
        var removed = 0;
        long bytes = 0;
        foreach (var part in parts.Where(p => ServerSpaceRules.Clearable.Contains(p.Kind, StringComparer.Ordinal)))
        {
            using (var size = Command(db, "SELECT LENGTH(payload) FROM records WHERE workspace_id = $w AND kind = $k AND id = $id",
                [("$w", workspaceId), ("$k", part.Kind), ("$id", part.Id)]))
            {
                if (size.ExecuteScalar() is not long length)
                    continue;
                bytes += length;
            }
            Run(db, "DELETE FROM records WHERE workspace_id = $w AND kind = $k AND id = $id", ("$w", workspaceId), ("$k", part.Kind), ("$id", part.Id));
            removed++;
        }
        transaction.Commit();
        return new ClearReply(removed, bytes);
    }

    /// <summary>Gives the space freed by a clear back to the disk: SQLite keeps it in the file until asked.</summary>
    public void Compact()
    {
        using var db = Open();
        Run(db, "VACUUM");
        Run(db, "PRAGMA wal_checkpoint(TRUNCATE)");
    }
}
