namespace Webignite.Server;

/// <summary>
/// One-time codes a signed-in PC asks for to sign a phone in (<see cref="AccountService.StartPairing"/>): kept only
/// as a hash, with the workspace key locked with a key the server never sees, until used once or run out.
/// </summary>
public sealed partial class ServerStore
{
    private static void MakePairingTable(Microsoft.Data.Sqlite.SqliteConnection db) => Run(db, """
        CREATE TABLE IF NOT EXISTS pairings (token_hash TEXT PRIMARY KEY, account_id TEXT NOT NULL, wrapped_key TEXT NOT NULL,
            expires TEXT NOT NULL);
        """);

    public void AddPairing(string tokenHash, string accountId, string wrappedKey, DateTimeOffset expires, DateTimeOffset now)
    {
        // Codes nobody used are cleared as new ones are made.
        Run("DELETE FROM pairings WHERE expires <= $now", ("$now", When(now)));
        Run("INSERT INTO pairings (token_hash, account_id, wrapped_key, expires) VALUES ($hash, $account, $key, $expires)",
            ("$hash", tokenHash), ("$account", accountId), ("$key", wrappedKey), ("$expires", When(expires)));
    }

    /// <summary>Takes a code that is still good, once: the account and the locked key, or null. It's gone after.</summary>
    public (string AccountId, string WrappedKey)? TakePairing(string tokenHash, DateTimeOffset now) =>
        Read("DELETE FROM pairings WHERE token_hash = $hash RETURNING account_id, wrapped_key, expires",
                r => (r.GetString(0), r.GetString(1), When(r.GetString(2))), ("$hash", tokenHash))
            .Where(p => p.Item3 > now).Select(p => ((string, string)?)(p.Item1, p.Item2)).FirstOrDefault();
}
