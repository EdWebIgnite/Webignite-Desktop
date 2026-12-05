namespace Webignite.Server;

/// <summary>
/// Each workspace's lists of numbers. The server knows a list only by a locked name and a document only by its id;
/// it keeps the last number given in each list, and which document had which, so asking again gets the same answer.
/// </summary>
public sealed partial class ServerStore
{
    private static void MakeNumberTables(Microsoft.Data.Sqlite.SqliteConnection db) => Run(db, """
        CREATE TABLE IF NOT EXISTS number_lists (workspace_id TEXT NOT NULL, list TEXT NOT NULL, last INTEGER NOT NULL,
            PRIMARY KEY (workspace_id, list));
        CREATE TABLE IF NOT EXISTS numbers_given (workspace_id TEXT NOT NULL, list TEXT NOT NULL, document TEXT NOT NULL, value INTEGER NOT NULL,
            PRIMARY KEY (workspace_id, list, document));
        """);

    /// <summary>
    /// The number for a document: the one it was given before, or the next in the list and never below
    /// <paramref name="atLeast"/>. One at a time, so two PCs asking together get different numbers.
    /// </summary>
    public long GiveNumber(string workspaceId, string list, string document, long atLeast)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction(); // IMMEDIATE, so two asking at once can't take the same number
        using (var given = Command(db, "SELECT value FROM numbers_given WHERE workspace_id = $w AND list = $l AND document = $d",
            [("$w", workspaceId), ("$l", list), ("$d", document)]))
        {
            if (given.ExecuteScalar() is long before)
                return before;
        }
        long last;
        using (var kept = Command(db, "SELECT COALESCE(MAX(last), 0) FROM number_lists WHERE workspace_id = $w AND list = $l", [("$w", workspaceId), ("$l", list)]))
            last = (long)kept.ExecuteScalar()!;
        var value = Math.Max(last + 1, atLeast);
        Run(db, """
            INSERT INTO number_lists (workspace_id, list, last) VALUES ($w, $l, $v)
            ON CONFLICT (workspace_id, list) DO UPDATE SET last = $v
            """, ("$w", workspaceId), ("$l", list), ("$v", value));
        Run(db, "INSERT INTO numbers_given (workspace_id, list, document, value) VALUES ($w, $l, $d, $v)",
            ("$w", workspaceId), ("$l", list), ("$d", document), ("$v", value));
        transaction.Commit();
        return value;
    }
}
