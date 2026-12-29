using System.Text.Json;
using Webignite.Core.Sync;
using Webignite.Data;

namespace Webignite.Services;

// Settings that belong to the business (SharedSettings): merged part by part against the copy both PCs last had, the
// later change winning where both changed the same thing. A partner joining gets the owner's setup.
public sealed partial class SyncService
{
    private List<Out> OutgoingSettings() =>
        [.. store.ListSharedSettings().Select(s => MakeStored(SyncKinds.Setting, s.Name, s))];

    private Taken TakeInSetting(string id, string json, string fingerprint, bool owner, ref SyncState state, List<(string, string, string)> sent)
    {
        if (JsonSerializer.Deserialize<SharedSetting>(json, StoredJson.Options) is not { } arriving || arriving.Name != id
            || arriving.Value.ValueKind == JsonValueKind.Undefined)
            return Taken.Unreadable;
        if (!SharedSettings.IsShared(id))
        {
            state = state with { LeftUnreadBy = Build }; // a setting from a newer version of the app: read again once this one is updated
            return Taken.Same;
        }
        var here = store.ListSharedSettings().FirstOrDefault(s => s.Name == id);
        if (here is not null && RecordLock.Fingerprint(JsonSerializer.Serialize(here, StoredJson.Options)) == fingerprint)
        {
            sent.Add((SyncKinds.Setting, id, fingerprint));
            Agree(id, json);
            return Taken.Same;
        }
        var both = here is null || store.Agreed(SyncKinds.Setting, id) is not { } kept ? null : JsonSerializer.Deserialize<SharedSetting>(kept, StoredJson.Options);
        Agree(id, json);
        if (here is not null && both is not null)
            return TakeInBoth(id, both.Value, here, arriving, owner, fingerprint, sent);
        if (!SharedSettings.TakeArriving(here is null ? null : here.Updated, arriving.Updated, owner))
            return Taken.Same; // this PC's copy is newer: it goes on the next push
        store.PutSettingAsSynced(id, arriving.Value, arriving.Updated);
        sent.Add((SyncKinds.Setting, id, fingerprint));
        return Taken.Changed;
    }

    // Changed on one PC or on both since they last had the same copy: what each changed is kept.
    private Taken TakeInBoth(string id, JsonElement agreed, SharedSetting here, SharedSetting arriving, bool owner, string fingerprint, List<(string, string, string)> sent)
    {
        var later = SharedSettings.TakeArriving(here.Updated, arriving.Updated, owner);
        var merged = later ? SharedSettings.Merge(id, agreed, here.Value, arriving.Value) : SharedSettings.Merge(id, agreed, arriving.Value, here.Value);
        // As it arrived: it keeps its time, and nothing goes back. Otherwise it is a copy neither has yet, so it goes on the next push.
        var same = JsonElement.DeepEquals(merged, arriving.Value);
        var updated = same || later ? arriving.Updated : here.Updated;
        if (same)
            sent.Add((SyncKinds.Setting, id, fingerprint));
        if (JsonElement.DeepEquals(merged, here.Value))
        {
            if (updated != here.Updated)
                store.PutSettingAsSynced(id, merged, updated);
            return Taken.Same;
        }
        store.PutSettingAsSynced(id, merged, updated);
        return Taken.Changed;
    }

    // Settings that went before the copy both PCs have was kept: one the same as was last sent or taken in is that copy.
    private void AgreeOnSettings()
    {
        var sent = store.SentFingerprints();
        foreach (var setting in OutgoingSettings())
        {
            if (sent.GetValueOrDefault((setting.Kind, setting.Id)) == setting.Fingerprint && store.Agreed(setting.Kind, setting.Id) is null)
                store.KeepAgreed(setting.Kind, setting.Id, setting.Json);
        }
    }

    private void Agree(string id, string json)
    {
        if (OnlyTakes is null)
            store.KeepAgreed(SyncKinds.Setting, id, json);
    }
}
