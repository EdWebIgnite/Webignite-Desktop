using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Webignite.Core.Projects;

namespace Webignite.Core.Sync;

/// <summary>The kinds of record that sync, as named on the server (which can't see inside them).</summary>
public static class SyncKinds
{
    public const string Project = "project";
    public const string Heading = "heading";
    public const string Task = "task";
    public const string Comment = "comment";
    public const string Activity = "activity";
    public const string Team = "team";
    public const string Message = "message";

    /// <summary>Quotes and invoices, clients and people in Contacts: the business both of you run.</summary>
    public const string Document = "document";
    public const string Client = "client";
    public const string Contact = "contact";

    /// <summary>Money in and out, supplier's bills kept here, and retainers: the books both of you keep.</summary>
    public const string Entry = "entry";
    public const string Bill = "bill";
    public const string Retainer = "retainer";

    /// <summary>Chat between the two of you: messages, and the parts of files sent with them. Written once.</summary>
    public const string Chat = "chat";
    public const string ChatPart = "chatpart";

    /// <summary>The chat's stickers, shared by both of you (<see cref="Chat.Sticker"/>). The later change wins.</summary>
    public const string Sticker = "sticker";

    /// <summary>Each person's chat status (Available, Busy, Away), sent with every sync while Webignite is open.</summary>
    public const string Presence = "presence";

    /// <summary>Each PC's own person, with the name they chose, so the other PC shows it (<see cref="Projects.PeopleRules"/>).</summary>
    public const string Person = "person";

    /// <summary>A piece of a file attached to a task in a shared project (<see cref="Projects.AttachmentParts"/>).</summary>
    public const string AttachPart = "attachpart";

    /// <summary>Settings that belong to the business rather than the PC (<see cref="SharedSettings"/>).</summary>
    public const string Setting = "setting";

    /// <summary>
    /// My tasks as one PC has them, for that person's phone only (<see cref="Projects.MyWorkCopy"/>). PCs never take
    /// it in, so your own projects don't show on your partner's PC.
    /// </summary>
    public const string MyWork = "mywork";

    /// <summary>
    /// My calendar as one PC has it, for that person's phone only (<see cref="Calendar.MyCalendarCopy"/>), locked a
    /// second time with a key only that PC and the phone hold. PCs never take it in.
    /// </summary>
    public const string MyCalendar = "mycalendar";

    /// <summary>
    /// My mailboxes as one PC has them, with their passwords, for that person's phone only
    /// (<see cref="Mail.MyMailboxesCopy"/>), locked a second time with the personal key. PCs never take it in.
    /// </summary>
    public const string MyMailboxes = "mymailboxes";

    /// <summary>
    /// What was done on my phone to my tasks and calendar (<see cref="Phone.PhoneChangesCopy"/>), one record for each
    /// phone, locked a second time with the personal key: only the PC the phone was signed in from can read it, and does it.
    /// </summary>
    public const string PhoneChanges = "phonechanges";

    /// <summary>That PC's answers to them (<see cref="Phone.PhoneAnswersCopy"/>), locked the same way, for the phone only.</summary>
    public const string PhoneAnswers = "phoneanswers";

    /// <summary>Every part of the app, as pages are told what to read again.</summary>
    public static readonly IReadOnlyList<string> AllAreas = ["projects", "documents", "clients", "contacts", "chat", "settings"];

    /// <summary>
    /// The parts of the app that show a kind of record, so only those read again when one comes in: a chat message
    /// doesn't make Invoices read every invoice. The team changes ids everywhere, and a kind not known here could
    /// be shown anywhere, so both mean everything.
    /// </summary>
    public static IReadOnlyList<string> Areas(string kind) => kind switch
    {
        Project or Heading or Task or Comment or Activity or Message or Person or AttachPart or MyWork or MyCalendar or MyMailboxes or PhoneChanges or PhoneAnswers => ["projects"],
        Document => ["documents", "clients"], // a client's page shows what they owe
        Entry or Bill or Retainer => ["documents"], // Money and Recurring read again with the quotes and invoices
        Client => ["clients"],
        Contact => ["contacts"],
        Chat or ChatPart or Presence or Sticker => ["chat"],
        Setting => ["settings"],
        _ => AllAreas,
    };

    /// <summary>The areas to read again after these kinds came in, each once, in the usual order.</summary>
    public static IReadOnlyList<string> Areas(IEnumerable<string> kinds)
    {
        var areas = kinds.SelectMany(Areas).ToHashSet(StringComparer.Ordinal);
        return AllAreas.Where(areas.Contains).ToList();
    }

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal)
        { Project, Heading, Task, Comment, Activity, Team, Message, Document, Client, Contact, Entry, Bill, Retainer, Chat, ChatPart, Sticker, Setting, Presence, Person, AttachPart, MyWork, MyCalendar, MyMailboxes, PhoneChanges, PhoneAnswers };
}

/// <summary>
/// Records as they travel: JSON, locked with a key made from the workspace key (AES-256-GCM), with the kind and id
/// bound in so the server can't swap one record for another or change one unnoticed.
/// </summary>
public static class RecordLock
{
    public static readonly JsonSerializerOptions Json = new();

    public static byte[] KeyFrom(byte[] workspaceKey) =>
        HKDF.Expand(HashAlgorithmName.SHA256, workspaceKey, 32, Encoding.UTF8.GetBytes("webignite records"));

    private static byte[] Bound(string kind, string id) => Encoding.UTF8.GetBytes($"{kind}:{id}");

    public static string Seal(string kind, string id, string json, byte[] key)
    {
        var plain = Encoding.UTF8.GetBytes(json);
        var nonce = RandomNumberGenerator.GetBytes(12);
        var cipher = new byte[plain.Length];
        var tag = new byte[16];
        using (var aes = new AesGcm(key, 16))
            aes.Encrypt(nonce, plain, cipher, tag, Bound(kind, id));
        return Convert.ToBase64String([.. nonce, .. tag, .. cipher]);
    }

    /// <summary>The JSON again, or null when it was locked with another key, for another record, or changed.</summary>
    public static string? Open(string kind, string id, string payload, byte[] key)
    {
        try
        {
            var all = Convert.FromBase64String(payload);
            if (all.Length < 28)
                return null;
            var plain = new byte[all.Length - 28];
            using var aes = new AesGcm(key, 16);
            aes.Decrypt(all.AsSpan(0, 12), all.AsSpan(28), all.AsSpan(12, 16), plain, Bound(kind, id));
            return Encoding.UTF8.GetString(plain);
        }
        catch (Exception e) when (e is FormatException or CryptographicException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>
    /// A short fingerprint of a record's JSON, to know whether it changed since it was last sent. Properties are put
    /// in order first, so the same record gives the same fingerprint however its lists of stamps were built up.
    /// </summary>
    public static string Fingerprint(string json) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Ordered(JsonNode.Parse(json))?.ToJsonString() ?? "null")))[..32];

    private static JsonNode? Ordered(JsonNode? node) => node switch
    {
        JsonObject o => new JsonObject(o.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => KeyValuePair.Create(p.Key, Ordered(p.Value)))),
        JsonArray a => new JsonArray([.. a.Select(Ordered)]),
        null => null,
        _ => node.DeepClone(),
    };
}

/// <summary>
/// Two copies of the same record, one from each PC, made into one: each field keeps whichever change was made
/// later (by its stamp), so you and your partner can change different things on the same task at the same time
/// and both are kept. When both changed the same field, the later change wins.
/// </summary>
public static class RecordMerge
{
    // Which properties each stamped field covers. A property not listed goes with the copy changed last.
    private static readonly Dictionary<string, string[]> ProjectMap = new(StringComparer.Ordinal)
    {
        ["icon"] = ["Icon"], ["colour"] = ["Colour"], ["health"] = ["Health"], ["favourite"] = ["Favourite"], ["name"] = ["Name"],
        ["shared"] = ["Shared"], ["client"] = ["ClientId"], ["status"] = ["Status"], ["due"] = ["Due"], ["notes"] = ["Notes"],
        ["order"] = ["Order"], ["noteshtml"] = ["NotesHtml"], ["links"] = ["Links"], ["updates"] = ["Updates"], ["customfields"] = ["CustomFields"],
        ["template"] = ["Template"], ["for"] = ["For"], ["rate"] = ["HourlyRate"], ["needsmailed"] = ["NeedsMailed"], ["feedback"] = ["Feedback"], ["sessions"] = ["Sessions"],
    };

    private static readonly Dictionary<string, string[]> HeadingMap = new(StringComparer.Ordinal)
    {
        ["name"] = ["Name"], ["order"] = ["Order"],
    };

    private static readonly Dictionary<string, string[]> TaskMap = new(StringComparer.Ordinal)
    {
        ["project"] = ["ProjectId"], ["heading"] = ["HeadingId"], ["parent"] = ["ParentId"], ["title"] = ["Title"], ["notes"] = ["Notes"],
        ["noteshtml"] = ["NotesHtml"], ["assigned"] = ["AssignedTo"], ["start"] = ["Start"], ["due"] = ["Due", "DueTime", "RemindBefore"], ["done"] = ["Done"],
        ["order"] = ["Order"], ["client"] = ["ClientId"], ["document"] = ["DocumentId"], ["mail"] = ["Mail"], ["priority"] = ["Priority"],
        ["tags"] = ["Tags"], ["repeat"] = ["Repeat", "RepeatEvery", "RepeatOn"], ["attachments"] = ["Attachments"], ["cover"] = ["CoverId"], ["milestone"] = ["Milestone"], ["clientneed"] = ["ClientNeed"],
        ["form"] = ["IsForm"], ["formlink"] = ["FormLink"], ["formfor"] = ["FormFor"], ["formopen"] = ["FormOpen"], ["formresponses"] = ["FormResponses"], ["formmailed"] = ["FormMailed"],
        ["blockedby"] = ["BlockedBy"], ["values"] = ["Values"], ["repeatof"] = ["RepeatOf"], ["repeatfrom"] = ["RepeatFrom"], ["backon"] = ["BackOn"],
        ["urgent"] = ["Urgent"], ["for"] = ["For"], ["company"] = ["CompanyId"], ["waiting"] = ["WaitingFor", "WaitingSince"],
        ["minutes"] = ["Minutes"], ["clickup"] = ["ClickUpId", "ClickUpUrl"],
        ["check"] = ["CheckBy", "NagMinutes"], ["checked"] = ["Checked"], ["sentback"] = ["SentBack"], ["session"] = ["SessionId"],
    };

    private static readonly Dictionary<string, string[]> CommentMap = new(StringComparer.Ordinal) { ["text"] = ["Text", "Mentions"] };

    // Lists of people, tags and tasks waited on, merged one by one by their own stamps ("follower:{id}"), not as one field.
    // Where the list also has a stamp as a whole (its Field), that decides for what has none of its own: a list last
    // changed before they were kept.
    private static readonly (string Prefix, string Property)[] TaskSets =
        [(Sets.Follower, "Followers"), (Sets.Like, "LikedBy"), (Sets.Tag, "Tags"), (Sets.Waits, "BlockedBy")];
    private static readonly (string Prefix, string Property)[] TaskItems = [(Sets.File, "Attachments"), (Sets.Value, "Values")];
    private static readonly Dictionary<string, string> WholeList = new(StringComparer.Ordinal)
    {
        [Sets.Tag] = "tags", [Sets.Waits] = "blockedby", [Sets.File] = "attachments", [Sets.Value] = "values",
        [Sets.Link] = "links", [Sets.Update] = "updates", [Sets.CustomField] = "customfields",
    };
    private static readonly (string Prefix, string Property)[] CommentSets = [(Sets.Like, "LikedBy")];
    private static readonly (string Prefix, string Property)[] NoSets = [];

    private static readonly Dictionary<string, string[]> MessageMap = new(StringComparer.Ordinal) { ["subject"] = ["Subject"], ["text"] = ["Text", "Mentions"] };

    /// <summary>Whether a stamp is later than another; at the same moment, the one by the later id, so both PCs agree.</summary>
    public static bool Later(Stamp a, Stamp b) => a.At != b.At ? a.At > b.At : string.CompareOrdinal(a.By, b.By) > 0;

    // Lists of rows with their own ids, merged row by row by their own stamps ("person:{id}"): the row as the side
    // that changed it last has it, or gone when that side took it out.
    private static readonly (string Prefix, string Property)[] ProjectItems = [(Sets.Person, "People"), (Sets.Link, "Links"), (Sets.Update, "Updates"), (Sets.CustomField, "CustomFields"), (Sets.Feedback, "Feedback"), (Sets.Session, "Sessions")];

    public static Project Merge(Project local, Project remote)
    {
        var merged = Merge(local, remote, ProjectMap, NoSets, ProjectItems);
        // Updates read newest first, whichever PC they were written on.
        return merged with { Updates = [.. merged.Updates.OrderByDescending(u => u.At)] };
    }

    public static Heading Merge(Heading local, Heading remote) => Merge(local, remote, HeadingMap, NoSets);
    public static ProjectTask Merge(ProjectTask local, ProjectTask remote)
    {
        var merged = Merge(local, remote, TaskMap, TaskSets, TaskItems);
        // The same tag typed on both PCs in another case is one tag; a cover taken off with its file is no cover.
        return merged with
        {
            Tags = [.. merged.Tags.Distinct(StringComparer.OrdinalIgnoreCase)],
            CoverId = merged.Attachments.Any(a => a.Id == merged.CoverId) ? merged.CoverId : null,
        };
    }

    public static TaskComment Merge(TaskComment local, TaskComment remote) => Merge(local, remote, CommentMap, CommentSets);
    public static ProjectMessage Merge(ProjectMessage local, ProjectMessage remote) => Merge(local, remote, MessageMap, CommentSets);

    private static T Merge<T>(T local, T remote, Dictionary<string, string[]> map, (string Prefix, string Property)[] sets,
        (string Prefix, string Property)[]? items = null) where T : ITracked
    {
        var mine = JsonSerializer.SerializeToNode(local, RecordLock.Json)!.AsObject();
        var theirs = JsonSerializer.SerializeToNode(remote, RecordLock.Json)!.AsObject();
        var remoteNewer = Later(remote.Changed, local.Changed);
        var result = (remoteNewer ? theirs : mine).DeepClone().AsObject();
        var stamps = new Dictionary<string, Stamp>(local.Fields, StringComparer.Ordinal);
        // Whose side a thing with no stamp of its own goes by: that of its whole list when it has one, else the copy changed last.
        bool RemoteByList(string prefix) => WholeList.TryGetValue(prefix, out var field)
            && (local.Fields.TryGetValue(field, out var ls) ? ls : (Stamp?)null, remote.Fields.TryGetValue(field, out var rs) ? rs : (Stamp?)null) is var (l, r)
            ? (l, r) switch
            {
                (null, null) => remoteNewer,
                (null, _) => true,
                (_, null) => false,
                _ => Later(r!.Value, l!.Value),
            }
            : remoteNewer;
        foreach (var (field, properties) in map)
        {
            var l = local.Fields.TryGetValue(field, out var ls) ? ls : (Stamp?)null;
            var r = remote.Fields.TryGetValue(field, out var rs) ? rs : (Stamp?)null;
            var takeRemote = (l, r) switch
            {
                (null, null) => remoteNewer,
                (null, _) => true,
                (_, null) => false,
                _ => Later(r!.Value, l!.Value),
            };
            foreach (var property in properties)
                result[property] = (takeRemote ? theirs : mine)[property]?.DeepClone();
            if (takeRemote && r is { } stamp)
                stamps[field] = stamp;
        }
        foreach (var (prefix, property) in sets)
        {
            var mineList = Members(mine[property]);
            var theirList = Members(theirs[property]);
            var key = prefix + ":";
            var unstamped = RemoteByList(prefix);
            var everyone = mineList.Concat(theirList)
                .Concat(local.Fields.Keys.Concat(remote.Fields.Keys).Where(k => k.StartsWith(key, StringComparison.Ordinal)).Select(k => k[key.Length..]))
                .Distinct(StringComparer.Ordinal);
            var kept = new JsonArray();
            foreach (var id in everyone)
            {
                var l = local.Fields.TryGetValue(key + id, out var ls) ? ls : (Stamp?)null;
                var r = remote.Fields.TryGetValue(key + id, out var rs) ? rs : (Stamp?)null;
                var takeRemote = (l, r) switch
                {
                    (null, null) => unstamped,
                    (null, _) => true,
                    (_, null) => false,
                    _ => Later(r!.Value, l!.Value),
                };
                if ((takeRemote ? theirList : mineList).Contains(id))
                    kept.Add(id);
                if (takeRemote && r is { } stamp)
                    stamps[key + id] = stamp;
            }
            result[property] = kept;
        }
        foreach (var (prefix, property) in items ?? [])
        {
            var mineRows = Rows(mine[property]);
            var theirRows = Rows(theirs[property]);
            var key = prefix + ":";
            var unstamped = RemoteByList(prefix);
            // In the order of the copy changed last, then the other's, then rows known only by a stamp (taken out).
            var everyone = (remoteNewer ? theirRows.Concat(mineRows) : mineRows.Concat(theirRows)).Select(r => r.Id)
                .Concat(local.Fields.Keys.Concat(remote.Fields.Keys).Where(k => k.StartsWith(key, StringComparison.Ordinal)).Select(k => k[key.Length..]))
                .Distinct(StringComparer.Ordinal);
            var kept = new List<(string Id, JsonNode Row)>();
            foreach (var id in everyone)
            {
                var l = local.Fields.TryGetValue(key + id, out var ls) ? ls : (Stamp?)null;
                var r = remote.Fields.TryGetValue(key + id, out var rs) ? rs : (Stamp?)null;
                var takeRemote = (l, r) switch
                {
                    (null, null) => unstamped,
                    (null, _) => true,
                    (_, null) => false,
                    _ => Later(r!.Value, l!.Value),
                };
                if ((takeRemote ? theirRows : mineRows).FirstOrDefault(row => row.Id == id).Row is { } row)
                    kept.Add((id, row));
                if (takeRemote && r is { } stamp)
                    stamps[key + id] = stamp;
            }
            // A list of rows, or values by name.
            result[property] = mine[property] is JsonObject
                ? new JsonObject(kept.Select(x => KeyValuePair.Create(x.Id, (JsonNode?)x.Row.DeepClone())))
                : new JsonArray([.. kept.Select(x => x.Row.DeepClone())]);
        }
        // Properties no field covers go with the copy changed last (already in result); the bookkeeping is worked out here.
        result["Created"] = JsonSerializer.SerializeToNode(Later(local.Created, remote.Created) ? remote.Created : local.Created, RecordLock.Json);
        result["Changed"] = JsonSerializer.SerializeToNode(remoteNewer ? remote.Changed : local.Changed, RecordLock.Json);
        result["Fields"] = JsonSerializer.SerializeToNode(stamps, RecordLock.Json);
        result["Deleted"] = JsonSerializer.SerializeToNode(Deleted(local, remote), RecordLock.Json);
        return result.Deserialize<T>(RecordLock.Json)!;
    }

    private static List<(string Id, JsonNode Row)> Rows(JsonNode? list) =>
        list switch
        {
            JsonArray array => [.. array.OfType<JsonObject>().Where(o => o["Id"] is not null).Select(o => (o["Id"]!.GetValue<string>(), (JsonNode)o))],
            JsonObject values => [.. values.Where(v => v.Value is not null).Select(v => (v.Key, v.Value!))],
            _ => [],
        };

    private static List<string> Members(JsonNode? list) =>
        list is JsonArray array ? [.. array.Select(n => n?.GetValue<string>()).OfType<string>()] : [];

    // Deleted on either side stays deleted, unless the other side changed it after the deletion (put back or edited).
    private static Stamp? Deleted(ITracked local, ITracked remote) => (local.Deleted, remote.Deleted) switch
    {
        (null, null) => null,
        ({ } l, null) => Later(remote.Changed, l) ? null : l,
        (null, { } r) => Later(local.Changed, r) ? null : r,
        ({ } l, { } r) => Later(r, l) ? r : l,
    };
}

/// <summary>
/// Who's who across the PCs. Each PC made its own ids for "me" and "my partner" before anything was shared; the
/// ids the first of the owner's PCs sends are the ones every PC then uses. A PC that finds them on the server takes
/// them on and changes its own records over, so tasks given to someone stay given to the right person.
/// </summary>
public sealed record TeamRecord(Teammate Owner, Teammate Member);

public static class TeamIds
{
    /// <summary>This PC's ids mapped to the shared ones: its "me" to whichever of the two this PC's person is, its "partner" to the other.</summary>
    public static Dictionary<string, string> Map(TeamSettings local, Teammate me, Teammate partner)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        if (local.Me is { } localMe && localMe.Id != me.Id)
            map[localMe.Id] = me.Id;
        if (local.Partner is { } localPartner && localPartner.Id != partner.Id)
            map[localPartner.Id] = partner.Id;
        return map;
    }

    /// <summary>
    /// The team on this PC with the shared ids. Names stay as set here, except a partner still called "Partner"
    /// takes the name the other PC uses for its own person.
    /// </summary>
    public static TeamSettings TakeOn(TeamSettings local, Teammate me, Teammate partner)
    {
        var localPartner = local.Partner!;
        var name = localPartner.Name == ProjectRules.DefaultPartner && partner.Name is not ("" or "Me" or ProjectRules.DefaultPartner)
            ? partner.Name
            : localPartner.Name;
        return local with { Me = local.Me! with { Id = me.Id }, Partner = localPartner with { Id = partner.Id, Name = name } };
    }

    /// <summary>A record's JSON with the old ids changed over. Ids are unique, so swapping them in the text is safe.</summary>
    public static string Remap(string json, IReadOnlyDictionary<string, string> map) =>
        map.Aggregate(json, (text, pair) => text.Replace($"\"{pair.Key}\"", $"\"{pair.Value}\"", StringComparison.Ordinal));
}
