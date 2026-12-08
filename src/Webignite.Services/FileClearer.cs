using Webignite.Core.Chat;
using Webignite.Core.Files;
using Webignite.Core.Projects;
using Webignite.Core.Sync;
using Webignite.Data;

namespace Webignite.Services;

/// <summary>
/// Old files sent in chat and attached to tasks in shared projects, cleared when the workspace's owner chooses to
/// (Settings, Your organisation). The owner's Ignis tells the sync server which parts to take off, as the server
/// can't read them, then keeps the date as a setting the business shares; every PC takes the same files off its own
/// disk once the date reaches it. The messages and tasks stay, saying the file was cleared.
/// </summary>
public sealed class FileClearer(LocalStore store, Func<AccountClient> account, string attachmentsFolder, string chatFilesFolder, TimeProvider clock)
{
    // The date this PC last took files off for, so it isn't done again with every sync.
    private const string DoneName = "file-clearing-done";

    /// <summary>The date files were cleared before, or null when they never were.</summary>
    public FileClearing? Current => store.GetSetting<FileClearing>(FileClearingRules.SettingName);

    /// <summary>How many files a clear before <paramref name="before"/> takes, and their size.</summary>
    public (int Files, long Bytes) Count(DateTimeOffset before) => FileClearingRules.Count(Messages(), SharedTasks(), before);

    /// <summary>
    /// Clears files older than <paramref name="months"/>: off the sync server first, a few hundred parts at a time,
    /// then the server hands the space back to its disk, then this PC. Gives what to say.
    /// </summary>
    public async Task<(bool Worked, string Text)> ClearAsync(int months, string by, CancellationToken cancel = default)
    {
        var now = clock.GetUtcNow();
        var before = FileClearingRules.Before(now, months);
        var messages = Messages();
        var tasks = SharedTasks();
        var (files, bytes) = FileClearingRules.Count(messages, tasks, before);
        var parts = FileClearingRules.ChatParts(messages, before).Concat(FileClearingRules.TaskParts(tasks, before)).ToList();
        var client = account();
        foreach (var chunk in parts.Chunk(ServerSpaceRules.MostPerClear))
        {
            var reply = await client.ClearPartsAsync(new ClearRequest(chunk), cancel);
            if (!reply.Worked)
                return (false, reply.Status == 404 ? "The sync server needs updating before files can be cleared." : reply.Problem!);
        }
        if (parts.Count > 0 && await client.CompactServerAsync(cancel) is { Worked: false } compacted)
            AppLog.Write($"Handing the cleared space back on the sync server: {compacted.Problem}");
        store.SetSetting(FileClearingRules.SettingName, FileClearingRules.Later(Current, new FileClearing(before, now, by)));
        ApplyHere();
        return (true, files switch
        {
            0 => "There were no files that old.",
            1 => $"Cleared 1 file ({FileSizes.Format(bytes)}). Other PCs take it off with their next sync.",
            _ => $"Cleared {files} files ({FileSizes.Format(bytes)}). Other PCs take them off with their next sync.",
        });
    }

    /// <summary>
    /// Takes this PC's copies of cleared files off: at once on the owner's PC, after a sync on the others. True when
    /// there was a new date to clear for, so the chat and projects show "File cleared".
    /// </summary>
    public bool ApplyHere()
    {
        if (Current is not { } clearing || store.GetSetting<DateTimeOffset?>(DoneName) == clearing.Before)
            return false;
        var files = Messages().Where(m => m.Sent < clearing.Before).SelectMany(m => m.Files).Select(f => f.Id).ToList();
        store.DeleteChatParts(files);
        foreach (var file in files)
            Remove(Path.Combine(chatFilesFolder, file));
        foreach (var (task, attachment) in FileClearingRules.OldAttachments(SharedTasks(), clearing.Before).Where(a => SyncLimits.IdIsFine(a.Task.Id)))
            Remove(Path.Combine(attachmentsFolder, task.Id, attachment.Id));
        store.SetSetting(DoneName, clearing.Before);
        return true;
    }

    private static void Remove(string folder)
    {
        // Ids come from records, so a folder name is checked before anything is deleted.
        if (!SyncLimits.IdIsFine(Path.GetFileName(folder)))
            return;
        try
        {
            if (Directory.Exists(folder))
                Directory.Delete(folder, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            AppLog.Write($"Taking off a cleared file in {folder}", e);
        }
    }

    private IReadOnlyList<ChatMessage> Messages() => store.ListChatMessages(int.MaxValue);

    // Tasks in projects shared now, taken off or not: their files went to the server.
    private List<ProjectTask> SharedTasks()
    {
        var shared = store.ListProjects().Where(p => p.Shared).Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
        return [.. store.ListProjectTasks().Where(t => shared.Contains(t.ProjectId))];
    }
}
