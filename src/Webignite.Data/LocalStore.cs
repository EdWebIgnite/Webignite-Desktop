using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Webignite.Core.Calendar;
using Webignite.Core.Clients;
using Webignite.Core.Finance;
using Webignite.Core.Renewals;
using Webignite.Core.Retainers;
using Webignite.Core.Documents;
using Webignite.Core.Tasks;

namespace Webignite.Data;

/// <summary>
/// The app's database on this PC. Only ids, kinds, statuses, dates and timestamps are readable in the file;
/// customers, amounts and everything else are encrypted by the <see cref="Vault"/>.
/// </summary>
public sealed partial class LocalStore : IDisposable
{
    // One connection per thread. The app and the connector both use the store from more than one thread (a
    // lookup in the background, two assistant requests at once), and one shared connection let a write from one
    // thread land inside another thread's transaction and be rolled back with it. SQLite keeps separate
    // connections apart and makes a writer wait for the other (WAL mode, and the command timeout as busy wait).
    // Every transaction here is opened and finished in one synchronous method, so it stays on one thread.
    private readonly ThreadLocal<Held> connections;
    private readonly string connectionString;
    private readonly Vault vault;
    private readonly TimeProvider clock;

    /// <summary>A thread's own connection, and when that thread last reached for it (by the system's tick count).</summary>
    private sealed class Held(SqliteConnection connection, int thread)
    {
        public SqliteConnection Connection { get; } = connection;
        public int Thread { get; } = thread;
        public long LastUsed;
    }

    // Set as the store starts to close: from then on nothing new is started on any connection.
    private volatile bool closing;

    private SqliteConnection connection
    {
        get
        {
            ObjectDisposedException.ThrowIf(closing, this);
            var held = connections.Value!;
            Volatile.Write(ref held.LastUsed, Environment.TickCount64);
            return held.Connection;
        }
    }

    public LocalStore(string databasePath, Vault vault, TimeProvider? clock = null)
    {
        this.vault = vault;
        this.clock = clock ?? TimeProvider.System;
        if (Path.GetDirectoryName(databasePath) is { Length: > 0 } folder)
            Directory.CreateDirectory(folder);
        connectionString = new SqliteConnectionStringBuilder { DataSource = databasePath, Pooling = false, DefaultTimeout = 30 }.ToString();
        connections = new ThreadLocal<Held>(() => new Held(OpenConnection(), Environment.CurrentManagedThreadId), trackAllValues: true);
        try
        {
            CreateTables();
            Upgrade();
        }
        catch
        {
            Dispose(); // so the file isn't left open, and a restore or a later try can use it
            throw;
        }
    }

    private void CreateTables() =>
        Execute("""
            PRAGMA journal_mode = WAL;
            CREATE TABLE IF NOT EXISTS documents (
                id TEXT PRIMARY KEY,
                kind TEXT NOT NULL,
                status TEXT NOT NULL,
                created TEXT NOT NULL,
                updated TEXT NOT NULL,
                payload BLOB NOT NULL
            );
            CREATE INDEX IF NOT EXISTS documents_kind_updated ON documents (kind, updated DESC);
            CREATE TABLE IF NOT EXISTS tasks (
                id TEXT PRIMARY KEY,
                auto_key TEXT UNIQUE,
                deleted INTEGER NOT NULL DEFAULT 0,
                payload BLOB NOT NULL
            );
            CREATE TABLE IF NOT EXISTS events (
                id TEXT PRIMARY KEY,
                date TEXT NOT NULL,
                payload BLOB NOT NULL
            );
            CREATE INDEX IF NOT EXISTS events_date ON events (date);
            CREATE TABLE IF NOT EXISTS diary_notes (
                id TEXT PRIMARY KEY,
                payload BLOB NOT NULL
            );
            CREATE TABLE IF NOT EXISTS clients (
                id TEXT PRIMARY KEY,
                payload BLOB NOT NULL
            );
            CREATE TABLE IF NOT EXISTS entries (
                id TEXT PRIMARY KEY,
                kind TEXT NOT NULL,
                date TEXT NOT NULL,
                recurring_key TEXT UNIQUE,
                deleted INTEGER NOT NULL DEFAULT 0,
                payload BLOB NOT NULL
            );
            CREATE INDEX IF NOT EXISTS entries_date ON entries (date);
            CREATE TABLE IF NOT EXISTS recurring (
                id TEXT PRIMARY KEY,
                payload BLOB NOT NULL
            );
            CREATE TABLE IF NOT EXISTS supplier_bills (
                id TEXT PRIMARY KEY,
                payload BLOB NOT NULL
            );
            CREATE TABLE IF NOT EXISTS retainers (
                id TEXT PRIMARY KEY,
                payload BLOB NOT NULL
            );
            CREATE TABLE IF NOT EXISTS drafts_made (
                key TEXT PRIMARY KEY,
                document_id TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS renewals (
                id TEXT PRIMARY KEY,
                payload BLOB NOT NULL
            );
            CREATE TABLE IF NOT EXISTS mail_accounts (
                id TEXT PRIMARY KEY,
                payload BLOB NOT NULL
            );
            CREATE TABLE IF NOT EXISTS mail_folders (
                account_id TEXT NOT NULL,
                path TEXT NOT NULL,
                payload BLOB NOT NULL,
                PRIMARY KEY (account_id, path)
            );
            CREATE TABLE IF NOT EXISTS mail_messages (
                account_id TEXT NOT NULL,
                folder TEXT NOT NULL,
                uid INTEGER NOT NULL,
                date TEXT NOT NULL,
                payload BLOB NOT NULL,
                PRIMARY KEY (account_id, folder, uid)
            );
            CREATE INDEX IF NOT EXISTS mail_messages_date ON mail_messages (account_id, folder, date DESC);
            CREATE INDEX IF NOT EXISTS mail_messages_newest ON mail_messages (date DESC);
            CREATE TABLE IF NOT EXISTS mail_bodies (
                account_id TEXT NOT NULL,
                folder TEXT NOT NULL,
                uid INTEGER NOT NULL,
                payload BLOB NOT NULL,
                PRIMARY KEY (account_id, folder, uid)
            );
            CREATE TABLE IF NOT EXISTS time_entries (
                id TEXT PRIMARY KEY,
                date TEXT NOT NULL,
                payload BLOB NOT NULL
            );
            CREATE INDEX IF NOT EXISTS time_entries_date ON time_entries (date);
            CREATE TABLE IF NOT EXISTS settings (
                name TEXT PRIMARY KEY,
                payload BLOB NOT NULL
            );
            CREATE TABLE IF NOT EXISTS file_tags (
                id TEXT PRIMARY KEY,
                payload BLOB NOT NULL
            );
            CREATE TABLE IF NOT EXISTS notebooks (
                id TEXT PRIMARY KEY,
                payload BLOB NOT NULL
            );
            CREATE TABLE IF NOT EXISTS notes (
                id TEXT PRIMARY KEY,
                payload BLOB NOT NULL
            );
            CREATE TABLE IF NOT EXISTS note_bodies (
                id TEXT PRIMARY KEY,
                payload BLOB NOT NULL
            );
            CREATE TABLE IF NOT EXISTS letters (
                id TEXT PRIMARY KEY,
                payload BLOB NOT NULL
            );
            CREATE TABLE IF NOT EXISTS letter_bodies (
                id TEXT PRIMARY KEY,
                payload BLOB NOT NULL
            );
            CREATE TABLE IF NOT EXISTS contacts (
                id TEXT PRIMARY KEY,
                payload BLOB NOT NULL
            );
            CREATE TABLE IF NOT EXISTS site_logins (
                id TEXT PRIMARY KEY,
                payload BLOB NOT NULL
            );
            CREATE TABLE IF NOT EXISTS projects (
                id TEXT PRIMARY KEY,
                payload BLOB NOT NULL
            );
            CREATE TABLE IF NOT EXISTS project_headings (
                id TEXT PRIMARY KEY,
                payload BLOB NOT NULL
            );
            CREATE TABLE IF NOT EXISTS project_tasks (
                id TEXT PRIMARY KEY,
                payload BLOB NOT NULL
            );
            CREATE TABLE IF NOT EXISTS task_comments (
                id TEXT PRIMARY KEY,
                task_id TEXT NOT NULL,
                payload BLOB NOT NULL
            );
            CREATE TABLE IF NOT EXISTS task_activity (
                id TEXT PRIMARY KEY,
                task_id TEXT NOT NULL,
                payload BLOB NOT NULL
            );
            CREATE TABLE IF NOT EXISTS project_messages (
                id TEXT PRIMARY KEY,
                project_id TEXT NOT NULL,
                payload BLOB NOT NULL
            );
            CREATE TABLE IF NOT EXISTS chat_messages (
                id TEXT PRIMARY KEY,
                sent TEXT NOT NULL,
                payload BLOB NOT NULL
            );
            CREATE TABLE IF NOT EXISTS chat_parts (
                id TEXT PRIMARY KEY,
                file_id TEXT NOT NULL,
                payload BLOB NOT NULL
            );
            CREATE TABLE IF NOT EXISTS stickers (
                id TEXT PRIMARY KEY,
                payload BLOB NOT NULL
            );
            CREATE TABLE IF NOT EXISTS sync_gone (
                kind TEXT NOT NULL,
                id TEXT NOT NULL,
                at TEXT NOT NULL,
                PRIMARY KEY (kind, id)
            );
            CREATE TABLE IF NOT EXISTS sync_agreed (
                kind TEXT NOT NULL,
                id TEXT NOT NULL,
                payload BLOB NOT NULL,
                PRIMARY KEY (kind, id)
            );
            CREATE TABLE IF NOT EXISTS sync_sent (
                kind TEXT NOT NULL,
                id TEXT NOT NULL,
                fingerprint TEXT NOT NULL,
                PRIMARY KEY (kind, id)
            );
            """);

    /// <summary>The layout this version of the app writes. Bump it when a table changes shape, and add the step below.</summary>
    public const int SchemaVersion = 2;

    /// <summary>What the database file was last written by, from SQLite's own user_version slot.</summary>
    public int StoredSchemaVersion
    {
        get
        {
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA user_version";
            return Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
        }
    }

    /// <summary>
    /// Brings an older database up to date, one numbered step at a time. The CREATE TABLE IF NOT EXISTS block above
    /// handles new tables on its own; this is for changing a table that already has data in it, e.g. a new column or
    /// an index over a field that is now in the clear. Records themselves are JSON, so a new field needs no step.
    /// </summary>
    private void Upgrade()
    {
        var version = StoredSchemaVersion;
        if (version > SchemaVersion)
            throw new NewerDataException();
        if (version == SchemaVersion)
            return;
        using var transaction = connection.BeginTransaction();
        if (version < 2)
            GroupDocumentFields();
        Execute($"PRAGMA user_version = {SchemaVersion}");
        transaction.Commit();
    }

    private SqliteConnection OpenConnection()
    {
        var opened = new SqliteConnection(connectionString);
        try
        {
            opened.Open();
            using var command = opened.CreateCommand();
            // With the write-ahead log, NORMAL keeps the database whole through a crash or a power cut and only skips
            // forcing each save to the disk before carrying on, which made every small save on the screen's thread
            // wait for the disk. The last save or two could be lost in a power cut, never the database.
            command.CommandText = "PRAGMA foreign_keys = ON; PRAGMA synchronous = NORMAL;";
            command.ExecuteNonQuery();
            return opened;
        }
        catch
        {
            opened.Dispose(); // a damaged file fails here, and mustn't stay open: a backup has to go in its place
            throw;
        }
    }

    /// <summary>
    /// Opens the database in the normal place, with the normal key, and checks the key fits before anything is
    /// written, so a wrong key stops here with a clear message instead of failing record by record later.
    /// </summary>
    public static LocalStore OpenDefault()
    {
        var root = DataPaths.Root();
        byte[] key;
        try
        {
            key = VaultKey.Load(root);
        }
        catch (System.Security.Cryptography.CryptographicException e)
        {
            throw new DataLockedException(
                "Windows can't open the key that unlocks Ignis's data on this PC. That happens after a Windows password was reset, " +
                "or when the data was copied from another PC. Nothing was changed. Restore your latest backup, which carries the right key.", e);
        }
        return OpenChecked(root, key);
    }

    /// <summary>The store in a data folder, looked at first: a damaged file or a wrong key says so here (<see cref="DataLockedException"/>).</summary>
    public static LocalStore OpenChecked(string root, byte[] key)
    {
        LocalStore? store = null;
        try
        {
            store = new LocalStore(Path.Combine(root, "webignite.db"), new Vault(key));
            store.Check();
        }
        // SQLITE_CORRUPT and SQLITE_NOTADB: the file itself is broken, after a disk fault or a power cut, say.
        catch (SqliteException e) when (e.SqliteErrorCode is 11 or 26)
        {
            store?.Dispose();
            SqliteConnection.ClearAllPools();
            throw new DataLockedException(
                "Ignis's data file on this PC is damaged and can't be read. That can happen when the disk has a fault or the power goes while it is saving. " +
                "Your latest backup has everything up to when it was made.", e);
        }
        catch (System.Security.Cryptography.CryptographicException e)
        {
            store?.Dispose();
            throw new DataLockedException(
                "Ignis's data on this PC can't be unlocked with the key on this PC. Nothing was changed. " +
                "Restore your latest backup, which carries the right key.", e);
        }
        return store;
    }

    /// <summary>Writes a consistent copy of the whole database to a new file, while the app keeps using it.</summary>
    public void CopyTo(string path)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "VACUUM INTO $path";
        command.Parameters.AddWithValue("$path", path);
        command.ExecuteNonQuery();
    }

    /// <summary>Unlocks a sample of every kind of record. Throws when the key doesn't match the data.</summary>
    public void Check()
    {
        var samples = new[]
        {
            ("SELECT name, payload FROM settings LIMIT 1", "setting:"),
            ("SELECT id, payload FROM documents LIMIT 1", "document:"),
            ("SELECT id, payload FROM clients LIMIT 1", "client:"),
            ("SELECT id, payload FROM tasks LIMIT 1", "task:"),
            ("SELECT id, payload FROM entries LIMIT 1", "entry:"),
            ("SELECT id, payload FROM time_entries LIMIT 1", "time:"),
            ("SELECT id, payload FROM events LIMIT 1", "event:"),
            ("SELECT id, payload FROM recurring LIMIT 1", "recurring:"),
            ("SELECT id, payload FROM retainers LIMIT 1", "retainer:"),
            ("SELECT id, payload FROM renewals LIMIT 1", "renewal:"),
            ("SELECT id, payload FROM mail_accounts LIMIT 1", "mail-account:"),
            ("SELECT id, payload FROM site_logins LIMIT 1", "sitelogin:"),
            ("SELECT id, payload FROM contacts LIMIT 1", "contact:"),
            ("SELECT id, payload FROM projects LIMIT 1", "project:"),
        };
        foreach (var (sql, prefix) in samples)
        {
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            using var reader = command.ExecuteReader();
            if (reader.Read())
                vault.Decrypt((byte[])reader[1], prefix + reader.GetString(0));
        }
    }

    public void Dispose()
    {
        // Each thread has its own connection, and one of them may be in the middle of a read on its own thread as
        // the store is closed: a count for a badge started a moment ago, say. Closing a connection under a read
        // hands that read rubbish and can throw on either side. So: nothing new may start (see the connection
        // property), another thread's connection is left until that thread has not reached for it for a moment,
        // and only then is it closed.
        closing = true;
        foreach (var held in connections.Values)
        {
            if (held.Thread != Environment.CurrentManagedThreadId)
                WaitUntilQuiet(held);
            Close(held.Connection);
        }
        connections.Dispose();
        lastLook.Dispose();
        inOneGo.Dispose();
    }

    // Reads here take milliseconds and reach for the connection at the start of each. One not reached for in the
    // last while has nothing under way. A connection last used long ago costs no wait at all.
    private const int QuietMilliseconds = 120;

    private static void WaitUntilQuiet(Held held)
    {
        for (var waited = 0; waited < 3000; waited += 10)
        {
            if (Environment.TickCount64 - Volatile.Read(ref held.LastUsed) >= QuietMilliseconds)
                return;
            Thread.Sleep(10);
        }
    }

    // The last guard: a connection that still turns out to be busy as it is closed is tried again, then left to go with the process.
    private static void Close(SqliteConnection opened)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                opened.Dispose();
                return;
            }
            catch (Exception e) when (e is InvalidOperationException or ArgumentException)
            {
                if (attempt >= 20)
                    return;
                Thread.Sleep(50);
            }
        }
    }

    private byte[] Seal<T>(string context, T value) =>
        vault.Encrypt(JsonSerializer.SerializeToUtf8Bytes(value, StoredJson.Options), context);

    private T Open<T>(string context, byte[] payload) =>
        JsonSerializer.Deserialize<T>(vault.Decrypt(payload, context), StoredJson.Options)!;

    private void Execute(string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }
}
