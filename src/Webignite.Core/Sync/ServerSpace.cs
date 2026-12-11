using Webignite.Core.Chat;
using Webignite.Core.Files;
using Webignite.Core.Projects;

namespace Webignite.Core.Sync;

/// <summary>How much one kind of record takes on the sync server. The server can't read records, only count them.</summary>
public sealed record KindSpace(string Kind, long Records, long Bytes);

/// <summary>What the sync server keeps for the workspace, for its owner only: each kind, the database file and the nightly backups.</summary>
public sealed record ServerSpace(IReadOnlyList<KindSpace> Kinds, long DatabaseBytes, long BackupsBytes);

/// <summary>One part of a file to take off the sync server: a chat file's or a task file's.</summary>
public sealed record ClearedPart(string Kind, string Id);

/// <summary>Parts of old files to take off the sync server, sent by the workspace's owner after they chose to.</summary>
public sealed record ClearRequest(IReadOnlyList<ClearedPart> Parts);

/// <summary>How many parts went, and the bytes they took.</summary>
public sealed record ClearReply(int Removed, long Bytes);

/// <summary>The space the sync server uses, in words, and which records may be cleared from it.</summary>
public static class ServerSpaceRules
{
    /// <summary>Parts per request, so a big clear goes in pieces the server can take.</summary>
    public const int MostPerClear = 500;

    /// <summary>Only the parts of files can be cleared: messages, tasks, quotes, invoices and the books never are.</summary>
    public static readonly IReadOnlyList<string> Clearable = [SyncKinds.ChatPart, SyncKinds.AttachPart];

    public static bool IsFine(ClearRequest? request) =>
        request?.Parts is { Count: > 0 and <= MostPerClear } parts
        && parts.All(p => p is not null && Clearable.Contains(p.Kind, StringComparer.Ordinal) && SyncLimits.IdIsFine(p.Id));

    private static readonly (string Label, string[] Kinds)[] Groups =
    [
        ("Files sent in chat", [SyncKinds.ChatPart]),
        ("Files on tasks", [SyncKinds.AttachPart]),
        ("Chat stickers", [SyncKinds.Sticker]),
        ("Chat messages", [SyncKinds.Chat, SyncKinds.Presence, SyncKinds.Person]),
        ("Quotes, invoices, clients and the books", [SyncKinds.Document, SyncKinds.Client, SyncKinds.Contact, SyncKinds.Entry, SyncKinds.Bill, SyncKinds.Retainer]),
        ("Projects and tasks", [SyncKinds.Project, SyncKinds.Heading, SyncKinds.Task, SyncKinds.Comment, SyncKinds.Activity, SyncKinds.Message, SyncKinds.MyWork]),
    ];

    /// <summary>
    /// The lines Settings shows, biggest first: "Files sent in chat: 120.4 MB". Kinds not in a group (settings, the
    /// team) are "Everything else"; a group with nothing in it isn't shown.
    /// </summary>
    public static IReadOnlyList<string> Lines(ServerSpace space)
    {
        var grouped = Groups.Select(g => (g.Label, Bytes: space.Kinds.Where(k => g.Kinds.Contains(k.Kind, StringComparer.Ordinal)).Sum(k => k.Bytes))).ToList();
        var known = Groups.SelectMany(g => g.Kinds).ToHashSet(StringComparer.Ordinal);
        grouped.Add(("Everything else", space.Kinds.Where(k => !known.Contains(k.Kind)).Sum(k => k.Bytes)));
        return [.. grouped.Where(g => g.Bytes > 0).OrderByDescending(g => g.Bytes).Select(g => $"{g.Label}: {FileSizes.Format(g.Bytes)}")];
    }

    /// <summary>"The sync server uses 412.0 MB: 380.0 MB in its database and 32.0 MB in nightly backups."</summary>
    public static string Summary(ServerSpace space) =>
        space.BackupsBytes > 0
            ? $"The sync server uses {FileSizes.Format(space.DatabaseBytes + space.BackupsBytes)}: {FileSizes.Format(space.DatabaseBytes)} in its database and {FileSizes.Format(space.BackupsBytes)} in nightly backups."
            : $"The sync server uses {FileSizes.Format(space.DatabaseBytes)}.";
}

/// <summary>
/// The date older files were cleared before, chosen by the workspace's owner: a setting the business shares, so every
/// PC takes the same files off and shows "File cleared" where they were. It only moves forward.
/// </summary>
public sealed record FileClearing(DateTimeOffset Before, DateTimeOffset At, string By);

/// <summary>Clearing old files sent in chat and attached to tasks in shared projects. Messages and tasks stay.</summary>
public static class FileClearingRules
{
    /// <summary>The shared setting that holds the <see cref="FileClearing"/>.</summary>
    public const string SettingName = "file-clearing";

    /// <summary>The ages offered, in months.</summary>
    public static readonly IReadOnlyList<int> Months = [3, 6, 12, 24];

    /// <summary>"Older than 6 months", "Older than a year".</summary>
    public static string AgeName(int months) => months switch
    {
        12 => "Older than a year",
        24 => "Older than two years",
        _ => $"Older than {months} months",
    };

    public static DateTimeOffset Before(DateTimeOffset now, int months) => now.AddMonths(-months);

    /// <summary>Whether a file sent or attached at <paramref name="when"/> has been cleared.</summary>
    public static bool IsCleared(DateTimeOffset when, FileClearing? clearing) => clearing is { } c && when < c.Before;

    /// <summary>The clearing to keep: never one that would bring back what an earlier one cleared.</summary>
    public static FileClearing Later(FileClearing? here, FileClearing next) => here is { } kept && kept.Before >= next.Before ? kept : next;

    /// <summary>The parts of files sent in chat before <paramref name="before"/>.</summary>
    public static IReadOnlyList<ClearedPart> ChatParts(IEnumerable<ChatMessage> messages, DateTimeOffset before) =>
        [.. messages.Where(m => m.Sent < before).SelectMany(m => m.Files)
            .SelectMany(f => Enumerable.Range(0, f.Parts).Select(i => new ClearedPart(SyncKinds.ChatPart, $"{f.Id}-{i}")))];

    /// <summary>The parts of files attached before <paramref name="before"/> to tasks in shared projects (only those travel).</summary>
    public static IReadOnlyList<ClearedPart> TaskParts(IEnumerable<ProjectTask> sharedTasks, DateTimeOffset before) =>
        [.. OldAttachments(sharedTasks, before)
            .SelectMany(a => Enumerable.Range(0, AttachmentParts.Count(a.Attachment.Size)).Select(i => new ClearedPart(SyncKinds.AttachPart, AttachmentParts.PartId(a.Attachment.Id, i))))];

    /// <summary>The files attached before <paramref name="before"/> that went to the server, with their tasks.</summary>
    public static IEnumerable<(ProjectTask Task, TaskAttachment Attachment)> OldAttachments(IEnumerable<ProjectTask> sharedTasks, DateTimeOffset before) =>
        sharedTasks.SelectMany(t => t.Attachments.Where(a => a.Added < before && AttachmentParts.Travels(a)).Select(a => (t, a)));

    /// <summary>How many files a clear takes, and their size.</summary>
    public static (int Files, long Bytes) Count(IEnumerable<ChatMessage> messages, IEnumerable<ProjectTask> sharedTasks, DateTimeOffset before)
    {
        var chat = messages.Where(m => m.Sent < before).SelectMany(m => m.Files).ToList();
        var tasks = OldAttachments(sharedTasks, before).ToList();
        return (chat.Count + tasks.Count, chat.Sum(f => f.Bytes) + tasks.Sum(a => a.Attachment.Size));
    }

    /// <summary>"This takes 34 files (120.4 MB) off the sync server and every PC. The messages and tasks stay."</summary>
    public static string Preview(int files, long bytes) => files switch
    {
        0 => "There are no files that old.",
        1 => $"This takes 1 file ({FileSizes.Format(bytes)}) off the sync server and every PC. The message or task stays, saying the file was cleared.",
        _ => $"This takes {files} files ({FileSizes.Format(bytes)}) off the sync server and every PC. The messages and tasks stay, saying the file was cleared.",
    };
}
