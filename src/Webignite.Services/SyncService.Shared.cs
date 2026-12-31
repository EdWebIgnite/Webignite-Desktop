using System.Text.Json;
using System.Text.Json.Nodes;
using Webignite.Core.Clients;
using Webignite.Core.Documents;
using Webignite.Core.Finance;
using Webignite.Core.Retainers;
using Webignite.Core.Sync;
using Webignite.Data;

namespace Webignite.Services;

// Quotes and invoices, clients and people in Contacts: the business both of you run, so all of them sync, not only
// what's ticked shared. They travel as Shared<T> (the record, when it was last changed, and when it was deleted), in
// the same JSON the PC keeps them in, and are merged by SharedMerge.
public sealed partial class SyncService
{
    private static string SharedJson<T>(Shared<T> value) where T : class => JsonSerializer.Serialize(value, StoredJson.Options);

    private static Out MakeShared<T>(string kind, string id, Shared<T> value) where T : class
    {
        var json = SharedJson(value);
        return new Out(kind, id, json, RecordLock.Fingerprint(json));
    }

    /// <summary>Every quote, invoice, client and contact on this PC, and each one deleted here.</summary>
    private List<Out> OutgoingShared()
    {
        var all = new List<Out>();
        all.AddRange(store.List().Select(d => MakeShared(SyncKinds.Document, d.Id, new Shared<StoredDocument>(d, d.Updated))));
        // A client's folder and linked files are paths on this PC, so they never leave it.
        all.AddRange(store.ListClients().Select(c => MakeShared(SyncKinds.Client, c.Id, new Shared<Client>(Travelling(c), c.Updated))));
        all.AddRange(store.ListContacts().Select(p => MakeShared(SyncKinds.Contact, p.Id, new Shared<Person>(p, p.Changed))));
        // The books: money in and out, bills kept here and retainers. A receipt's file stays on the PC it was kept on.
        all.AddRange(store.ListAllEntries().Select(e => MakeShared(SyncKinds.Entry, e.Id, new Shared<MoneyEntry>(e, Stamp(e.Changed, e.Created)))));
        all.AddRange(store.ListSupplierBills().Select(b => MakeShared(SyncKinds.Bill, b.Id, new Shared<SupplierBill>(b, Stamp(b.Changed, b.Created)))));
        all.AddRange(store.ListRetainers().Select(r => MakeShared(SyncKinds.Retainer, r.Id, new Shared<Retainer>(r, Stamp(r.Changed, r.Created)))));
        // What is here again since (put back with Undo by an Ignis that kept the note of its deletion) isn't gone. Sent
        // both ways, the record and its deletion would take each other's place on the server at every sync.
        var here = all.Select(r => (r.Kind, r.Id)).ToHashSet();
        foreach (var (kind, id, at) in store.ListGone().Where(g => !here.Contains((g.Kind, g.Id))))
        {
            all.Add(kind switch
            {
                SyncKinds.Document => MakeShared(kind, id, new Shared<StoredDocument>(null, at, at)),
                SyncKinds.Client => MakeShared(kind, id, new Shared<Client>(null, at, at)),
                SyncKinds.Entry => MakeShared(kind, id, new Shared<MoneyEntry>(null, at, at)),
                SyncKinds.Bill => MakeShared(kind, id, new Shared<SupplierBill>(null, at, at)),
                SyncKinds.Retainer => MakeShared(kind, id, new Shared<Retainer>(null, at, at)),
                _ => MakeShared(kind, id, new Shared<Person>(null, at, at)),
            });
        }
        return all;
    }

    private Taken TakeInShared(string kind, string id, string json, string fingerprint, List<(string, string, string)> sent) => kind switch
    {
        SyncKinds.Document => MergeShared(kind, id, json, fingerprint, sent,
            () => store.Get(id) is { } d ? new Shared<StoredDocument>(d, d.Updated) : null,
            SharedMerge.Document, d => store.PutAsSynced(d)),
        SyncKinds.Client => MergeShared(kind, id, json, fingerprint, sent,
            () => store.GetClient(id) is { } c ? new Shared<Client>(Travelling(c), c.Updated) : null,
            (_, newer, _) => newer, c => store.PutClientAsSynced(KeepHere(c))),
        SyncKinds.Entry => MergeShared(kind, id, json, fingerprint, sent,
            () => store.GetEntry(id) is { } e ? new Shared<MoneyEntry>(e, Stamp(e.Changed, e.Created)) : null,
            (_, newer, _) => newer, e => store.PutEntryAsSynced(e)),
        SyncKinds.Bill => MergeShared(kind, id, json, fingerprint, sent,
            () => store.GetSupplierBill(id) is { } b ? new Shared<SupplierBill>(b, Stamp(b.Changed, b.Created)) : null,
            (_, newer, _) => newer, b => store.PutSupplierBillAsSynced(b)),
        SyncKinds.Retainer => MergeShared(kind, id, json, fingerprint, sent,
            () => store.GetRetainer(id) is { } r ? new Shared<Retainer>(r, Stamp(r.Changed, r.Created)) : null,
            (_, newer, _) => newer, r => store.PutRetainerAsSynced(r)),
        _ => MergeShared(kind, id, json, fingerprint, sent,
            () => store.GetContact(id) is { } p ? new Shared<Person>(p, p.Changed) : null,
            (older, newer, _) => SharedMerge.Contact(older, newer), p => store.PutContactAsSynced(p)),
    };

    private Taken MergeShared<T>(string kind, string id, string json, string fingerprint, List<(string, string, string)> sent,
        Func<Shared<T>?> find, Func<T, T, bool, T> both, Action<T> save) where T : class
    {
        var remote = JsonSerializer.Deserialize<Shared<T>>(json, StoredJson.Options);
        if (remote is null || (remote.Value is null) == (remote.Deleted is null) || remote.Value is not null && IdOf(remote.Value) != id)
            return Taken.Unreadable;
        var local = find() ?? (store.GoneAt(kind, id) is { } at ? new Shared<T>(null, at, at) : null);
        var merged = local is null ? remote : SharedMerge.Merge(local, remote, (older, newer) =>
            Combined(kind, id, older, newer) is { } combined ? both(older, combined, true) : both(older, newer, false));
        var mergedJson = SharedJson(merged);
        // From here on, this is the copy both PCs have had, which later changes on either are held against.
        if (OnlyTakes is null)
            store.KeepAgreed(kind, id, json);
        // What the server has now matches this PC: nothing to send back. Otherwise this PC's copy goes on the next push.
        if (RecordLock.Fingerprint(mergedJson) == fingerprint)
            sent.Add((kind, id, fingerprint));
        if (local is not null && SharedJson(local) == mergedJson)
            return Taken.Same;
        if (merged.Deleted is { } deleted)
            store.PutGone(kind, id, deleted);
        else
        {
            store.ForgetGone(kind, id);
            save(merged.Value!);
        }
        return Taken.Changed;
    }

    private static readonly HashSet<string> LookedInto = new(StringComparer.Ordinal) { "document" };

    // What each PC changed since the copy both had, in one record; null when that copy isn't known here.
    private T? Combined<T>(string kind, string id, T older, T newer) where T : class
    {
        // Made final on one side only: the copies are taken as they are, so the final one keeps its own lines.
        if (older is StoredDocument one && newer is StoredDocument other && SharedMerge.MadeFinalOnOneOnly(one, other))
            return null;
        if (store.Agreed(kind, id) is not { } kept || JsonNode.Parse(kept)?["value"] is not JsonObject agreed
            || JsonSerializer.SerializeToNode(older, StoredJson.Options) is not JsonObject first
            || JsonSerializer.SerializeToNode(newer, StoredJson.Options) is not JsonObject last)
            return null;
        return ThreeWay.Merge(agreed, first, last, LookedInto).Deserialize<T>(StoredJson.Options);
    }

    private static bool IsShared(string kind) =>
        kind is SyncKinds.Document or SyncKinds.Client or SyncKinds.Contact or SyncKinds.Entry or SyncKinds.Bill or SyncKinds.Retainer;

    // Kept before changes were stamped: when it was made stands in.
    private static DateTimeOffset Stamp(DateTimeOffset changed, DateTimeOffset created) => changed != default ? changed : created;

    private static Client Travelling(Client client) => client with { Folder = null, Files = [] };

    // A client from the other PC keeps this PC's own folder and linked files.
    private Client KeepHere(Client arrived) =>
        store.GetClient(arrived.Id) is { } here ? SharedMerge.Client(here, here, arrived) : Travelling(arrived);

    private static string? IdOf(object value) => value switch
    {
        StoredDocument d => d.Id,
        Client c => c.Id,
        Person p => p.Id,
        MoneyEntry e => e.Id,
        SupplierBill b => b.Id,
        Retainer r => r.Id,
        _ => null,
    };
}
