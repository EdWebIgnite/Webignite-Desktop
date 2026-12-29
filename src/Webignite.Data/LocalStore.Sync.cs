namespace Webignite.Data;

/// <summary>
/// What this PC last sent to the sync server, as a fingerprint per record, so only records that changed since go
/// again; and for the business's own records the copy both PCs last had, locked as the records are, so changes made
/// on both can be told apart.
/// </summary>
public sealed partial class LocalStore
{
    public IReadOnlyDictionary<(string Kind, string Id), string> SentFingerprints()
    {
        using var command = Command("SELECT kind, id, fingerprint FROM sync_sent");
        using var reader = command.ExecuteReader();
        var sent = new Dictionary<(string, string), string>();
        while (reader.Read())
            sent[(reader.GetString(0), reader.GetString(1))] = reader.GetString(2);
        return sent;
    }

    public void MarkSent(IEnumerable<(string Kind, string Id, string Fingerprint)> records) => InOneGo(() =>
    {
        foreach (var (kind, id, fingerprint) in records)
            Run("INSERT INTO sync_sent (kind, id, fingerprint) VALUES ($kind, $id, $f) ON CONFLICT (kind, id) DO UPDATE SET fingerprint = $f",
                ("$kind", kind), ("$id", id), ("$f", fingerprint));
        return 0;
    });

    /// <summary>Forgets what was sent, for a new workspace: everything shared goes again.</summary>
    public void ForgetSent() => Run("DELETE FROM sync_sent; DELETE FROM sync_agreed;");

    /// <summary>
    /// For a server that lost some of what was sent: everything is compared and sent again where it differs, while
    /// what was once sent stays known, so something no longer shared is still taken back there. The kinds that go only
    /// once are forgotten altogether, so they go again unless the server turns out to have them.
    /// </summary>
    public void SendAgain(IReadOnlyList<string> onceOnly) => InOneGo(() =>
    {
        foreach (var kind in onceOnly)
            Run("DELETE FROM sync_sent WHERE kind = $kind", ("$kind", kind));
        Run("UPDATE sync_sent SET fingerprint = ''; DELETE FROM sync_agreed;");
        return 0;
    });

    private static string AgreedContext(string kind, string id) => $"agreed:{kind}:{id}";

    /// <summary>Keeps the copy of a shared record that both PCs have now, as it travelled.</summary>
    public void KeepAgreed(string kind, string id, string json) =>
        Run("INSERT INTO sync_agreed (kind, id, payload) VALUES ($kind, $id, $payload) ON CONFLICT (kind, id) DO UPDATE SET payload = $payload",
            ("$kind", kind), ("$id", id), ("$payload", Seal(AgreedContext(kind, id), json)));

    /// <summary>The copy of a shared record that both PCs last had, or null when it was never sent or taken in here.</summary>
    public string? Agreed(string kind, string id)
    {
        using var command = Command("SELECT payload FROM sync_agreed WHERE kind = $kind AND id = $id", ("$kind", kind), ("$id", id));
        return command.ExecuteScalar() is byte[] payload ? Open<string>(AgreedContext(kind, id), payload) : null;
    }

    /// <summary>A quote, invoice, client, contact, spend, bill or retainer was changed or deleted on this PC, so it can go to your partner soon.</summary>
    public event Action? SharedChanged;

    private T Told<T>(T saved)
    {
        SharedChanged?.Invoke();
        return saved;
    }

    /// <summary>
    /// Lets go of every quote, invoice, client and contact, the person's tasks and calendar, and what was sent and deleted, without
    /// marking any of them deleted: for the phone signing out, which only ever reads them from the sync server. Signed in again, it
    /// all comes back. Never used on a PC, where these are the business's own records.
    /// </summary>
    public void ForgetBusiness() => InOneGo(() =>
    {
        foreach (var table in BusinessTables)
            Run($"DELETE FROM {table}");
        Run("DELETE FROM settings WHERE name IN ('my-work', 'my-calendar', 'my-mailboxes', 'mailboxes-from-pc', 'phone-answers', 'phone-changes', 'phone-changes-not-done', 'phone-changes-sent', 'phone-documents', 'phone-id')");
        return 0;
    });

    private static readonly string[] BusinessTables = ["documents", "clients", "contacts", "sync_sent", "sync_agreed", "sync_gone"];

    /// <summary>
    /// Notes that a quote, invoice, client or contact was deleted here, and when, so the deletion reaches the other PC.
    /// Only the kind, id and time are kept.
    /// </summary>
    private void MarkGone(string kind, string id)
    {
        Run("INSERT INTO sync_gone (kind, id, at) VALUES ($kind, $id, $at) ON CONFLICT (kind, id) DO UPDATE SET at = $at",
            ("$kind", kind), ("$id", id), ("$at", clock.GetUtcNow().ToString("O")));
        SharedChanged?.Invoke();
    }

    /// <summary>Deleted here, as the other PC said, at the time it was deleted there.</summary>
    public void PutGone(string kind, string id, DateTimeOffset at) => InOneGo(() =>
    {
        if (kind == "entry")
            RemoveEntry(id);
        else
            Remove(kind switch
            {
                "document" => "documents", "client" => "clients", "contact" => "contacts", "bill" => "supplier_bills", "retainer" => "retainers",
                _ => throw new ArgumentException("Not a shared kind", nameof(kind)),
            }, id);
        Run("INSERT INTO sync_gone (kind, id, at) VALUES ($kind, $id, $at) ON CONFLICT (kind, id) DO UPDATE SET at = $at",
            ("$kind", kind), ("$id", id), ("$at", at.ToString("O")));
        return 0;
    });

    // Saved again here after being deleted: no longer gone.
    private void MarkStillHere(string kind, string id) => ForgetGone(kind, id);

    /// <summary>A deletion forgotten, as the record came back from the other PC changed after it.</summary>
    public void ForgetGone(string kind, string id) => Run("DELETE FROM sync_gone WHERE kind = $kind AND id = $id", ("$kind", kind), ("$id", id));

    public IReadOnlyList<(string Kind, string Id, DateTimeOffset At)> ListGone()
    {
        using var command = Command("SELECT kind, id, at FROM sync_gone");
        using var reader = command.ExecuteReader();
        var gone = new List<(string, string, DateTimeOffset)>();
        while (reader.Read())
            gone.Add((reader.GetString(0), reader.GetString(1), DateTimeOffset.Parse(reader.GetString(2), System.Globalization.CultureInfo.InvariantCulture)));
        return gone;
    }

    public DateTimeOffset? GoneAt(string kind, string id) => ListGone().Where(g => g.Kind == kind && g.Id == id).Select(g => (DateTimeOffset?)g.At).FirstOrDefault();
}
