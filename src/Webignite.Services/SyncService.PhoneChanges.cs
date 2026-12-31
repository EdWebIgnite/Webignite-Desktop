using System.Text.Json;
using Webignite.Core.Documents;
using Webignite.Core.Phone;
using Webignite.Core.Projects;
using Webignite.Core.Sync;

namespace Webignite.Services;

// What was done on my phone to my tasks and calendar (PhoneChanges): the phone sends what its PC hasn't answered yet, the
// PC keeps it for PhoneChangesTaker to do, and answers. With the quotes and invoices made or changed on it, which go to
// every PC as any other does, that is all a phone ever sends.
public sealed partial class SyncService
{
    /// <summary>On the phone: the PC's last answers, by whose they are, still locked.</summary>
    public const string PhoneAnswersName = "phone-answers";

    private const string PhoneIdName = "phone-id";
    private const string PhoneSentAtName = "phone-changes-sent";

    private const string PhoneDocumentsName = "phone-documents";

    /// <summary>On the phone: this quote or invoice was made, changed or deleted here, so it goes with the next sync.</summary>
    public void SendDocument(string id)
    {
        lock (PhoneDocuments)
            store.SetSetting(PhoneDocumentsName, DocumentsToSend.Where(d => d != id).Append(id).ToList());
    }

    /// <summary>On the phone: the quotes and invoices changed here that haven't reached the server yet.</summary>
    public IReadOnlyList<string> DocumentsToSend => store.GetSetting<List<string>>(PhoneDocumentsName) ?? [];

    private static readonly Lock PhoneDocuments = new();

    private List<Out> OutgoingDocuments()
    {
        var going = new List<Out>();
        foreach (var id in DocumentsToSend)
        {
            if (store.Get(id) is { } document)
                going.Add(MakeShared(SyncKinds.Document, id, new Shared<StoredDocument>(document, document.Updated)));
            else if (store.GoneAt(SyncKinds.Document, id) is { } at)
                going.Add(MakeShared(SyncKinds.Document, id, new Shared<StoredDocument>(null, at, at)));
        }
        return going;
    }

    /// <summary>On the phone: what's waiting for the PC and ready to go. Unset on a PC.</summary>
    public Func<IReadOnlyList<PhoneChange>>? PhoneSends { get; init; }

    /// <summary>The PC's answers to this person's phones as last sent, still locked; null before any came.</summary>
    public PhoneAnswersCopy? PhoneAnswersOf(string personId) =>
        Mine(store.GetSetting<Dictionary<string, PhoneAnswersCopy>>(PhoneAnswersName), personId);

    /// <summary>
    /// Sends the quotes and invoices changed here, and what's waiting for the PC when that changed since it last went or
    /// has waited so long the PC may have skipped it. A phone signed in without the personal key sends only the first,
    /// as its PC couldn't tell whose changes they are.
    /// </summary>
    private async Task<(int Sent, string? Problem)> SendFromPhoneAsync(byte[] key, CancellationToken cancel)
    {
        var already = store.SentFingerprints();
        // Documents first, so one a change is about is there when the PC does the change.
        var documents = OutgoingDocuments();
        var going = documents.Where(r => !already.TryGetValue((r.Kind, r.Id), out var f) || f != r.Fingerprint).ToList();
        var changes = 0;
        if (PhoneSends is { } waiting && account.PersonalKey is { } personal)
        {
            var list = waiting();
            if (store.GetSetting<string>(PhoneIdName) is not { Length: > 0 } phone)
                store.SetSetting(PhoneIdName, phone = "phone-" + Guid.NewGuid().ToString("N"));
            var record = Make(SyncKinds.PhoneChanges, phone, PhoneChanges.Lock(phone, list, personal));
            var known = already.TryGetValue((record.Kind, record.Id), out var before);
            var again = list.Count > 0 && clock.GetUtcNow() - (store.GetSetting<DateTimeOffset?>(PhoneSentAtName) ?? DateTimeOffset.MinValue) >= PhoneChanges.SendsAgain;
            if (known ? before != record.Fingerprint || again : list.Count > 0)
            {
                going.Add(record);
                changes = list.Count;
            }
        }
        foreach (var batch in Batches(going))
        {
            var reply = await account.PushAsync([.. batch.Select(r => new SyncRecord(r.Kind, r.Id, RecordLock.Seal(r.Kind, r.Id, r.Json, key)))], cancel);
            if (!reply.Worked)
                return (0, reply.Problem);
            store.MarkSent(batch.Select(r => (r.Kind, r.Id, r.Fingerprint)));
            if (batch.Any(r => r.Kind == SyncKinds.PhoneChanges))
                store.SetSetting(PhoneSentAtName, clock.GetUtcNow());
        }
        // Changed again while it went: it stays on the list for the next sync.
        lock (PhoneDocuments)
        {
            var now = OutgoingDocuments().ToDictionary(r => r.Id, r => r.Fingerprint, StringComparer.Ordinal);
            var gone = documents.Where(r => now.GetValueOrDefault(r.Id) == r.Fingerprint).Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
            if (documents.Count > 0)
                store.SetSetting(PhoneDocumentsName, DocumentsToSend.Where(id => !gone.Contains(id) && now.ContainsKey(id)).ToList());
        }
        return (going.Count(r => r.Kind == SyncKinds.Document) + changes, null);
    }

    // On a PC. One this PC's personal key doesn't open is from my partner's phone, or a phone of my other PC's.
    private Taken TakeInPhoneChanges(string id, string json)
    {
        if (OnlyTakes is not null || account.PersonalKey is not { } personal)
            return Taken.Same;
        if (JsonSerializer.Deserialize<PhoneChangesCopy>(json, RecordLock.Json) is not { } copy || copy.Phone != id)
            return Taken.Unreadable;
        return PhoneChanges.Open(copy, personal) is { } changes && new PhoneInbox(store).Add(changes) ? Taken.Changed : Taken.Same;
    }

    private IEnumerable<Out> OutgoingPhoneAnswers()
    {
        if (account.PersonalKey is not { } personal || store.GetSetting<TeamSettings>(TeamName)?.Me is not { } me)
            yield break;
        if (new PhoneInbox(store).Answers() is { Count: > 0 } answers)
            foreach (var id in CopyIds(me.Id))
                yield return Make(SyncKinds.PhoneAnswers, id, PhoneChanges.Lock(id, answers, personal));
    }

    private Taken TakeInPhoneAnswers(string id, string json)
    {
        if (OnlyTakes is null || PersonalLock.IsForAnother(id, account.PersonalKey))
            return Taken.Same;
        if (JsonSerializer.Deserialize<PhoneAnswersCopy>(json, RecordLock.Json) is not { } copy || copy.Of != id)
            return Taken.Unreadable;
        var all = store.GetSetting<Dictionary<string, PhoneAnswersCopy>>(PhoneAnswersName) ?? new Dictionary<string, PhoneAnswersCopy>(StringComparer.Ordinal);
        // The answers of my other PC, to its own phones: mine stay (KeepsTheOneItOpens).
        if (all.TryGetValue(id, out var have) && KeepsTheOneItOpens(key => PhoneChanges.Open(have, key) is not null, key => PhoneChanges.Open(copy, key) is not null))
            return Taken.Same;
        all[id] = copy;
        store.SetSetting(PhoneAnswersName, all);
        return Taken.Changed;
    }
}
