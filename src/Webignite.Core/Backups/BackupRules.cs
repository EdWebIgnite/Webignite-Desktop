using System.Globalization;

namespace Webignite.Core.Backups;

/// <summary>Where backups go and how the last one went. The password itself lives in Credential Manager.</summary>
public sealed record BackupSettings
{
    public string? Folder { get; init; }
    public DateTimeOffset? LastBackup { get; init; }
    public string? LastFile { get; init; }
    public string? LastProblem { get; init; }
    public DateTimeOffset? LastProblemAt { get; init; }
}

/// <summary>A backup file found in the backup folder.</summary>
public sealed record BackupFile(string Path, DateTimeOffset Made)
{
    /// <summary>The PC it was made on; null for one from before the name said so.</summary>
    public string? Pc { get; init; }
}

/// <summary>The data a restore put aside before it, in a folder of its own.</summary>
public sealed record KeptAside(string Path, DateTimeOffset At, long Bytes);

public static class BackupRules
{
    public const string Extension = ".wbak";
    public const int Keep = 14;
    public const int MinimumPasswordLength = 10;
    public static readonly TimeSpan Every = TimeSpan.FromDays(1);

    /// <summary>A backup is due once a day, and straight away if there has never been one.</summary>
    public static bool IsDue(BackupSettings settings, DateTimeOffset now) =>
        Believable(settings, now).LastBackup is not { } last || now - last >= Every;

    /// <summary>
    /// The settings with a last backup that hasn't happened yet (the clock was once wrong) taken as one that is due, so
    /// a wrong date doesn't stop backups until it comes. A few minutes ahead is only a clock put right.
    /// </summary>
    public static BackupSettings Believable(BackupSettings settings, DateTimeOffset now) =>
        settings.LastBackup is { } last && last > now.AddMinutes(10) ? settings with { LastBackup = now - Every } : settings;

    /// <summary>
    /// "Webignite backup 2026-11-01 103000 (EDDIE-PC).wbak", in local time so it sorts and reads naturally, with the PC
    /// it is from, as two PCs can share one folder.
    /// </summary>
    public static string FileName(DateTimeOffset made, string? pc = null) =>
        "Webignite backup " + made.ToLocalTime().ToString("yyyy-MM-dd HHmmss", CultureInfo.InvariantCulture) + (Clean(pc) is { } name ? $" ({name})" : "") + Extension;

    // Only what any file name can hold.
    private static string? Clean(string? pc) =>
        new string([.. (pc ?? "").Where(c => char.IsLetterOrDigit(c) || c is '-' or '_')]) is { Length: > 0 } name ? name : null;

    /// <summary>Reads the time back out of a backup file name, or null for any other file.</summary>
    public static DateTimeOffset? MadeAt(string fileName) => Read(fileName)?.Made;

    /// <summary>A backup file by its name, or null for any other file.</summary>
    public static BackupFile? Of(string path) =>
        Read(Path.GetFileName(path)) is { } read ? new BackupFile(path, read.Made) { Pc = read.Pc } : null;

    private static (DateTimeOffset Made, string? Pc)? Read(string fileName)
    {
        const string prefix = "Webignite backup ";
        const string pattern = "yyyy-MM-dd HHmmss";
        if (!fileName.StartsWith(prefix, StringComparison.Ordinal) || !fileName.EndsWith(Extension, StringComparison.OrdinalIgnoreCase))
            return null;
        var rest = fileName[prefix.Length..^Extension.Length];
        string? pc = null;
        if (rest.Length > pattern.Length)
        {
            if (!rest[pattern.Length..].StartsWith(" (", StringComparison.Ordinal) || !rest.EndsWith(')') || rest.Length < pattern.Length + 4)
                return null;
            pc = rest[(pattern.Length + 2)..^1];
            rest = rest[..pattern.Length];
        }
        return DateTime.TryParseExact(rest, pattern, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var local)
            ? (new DateTimeOffset(local), pc)
            : null;
    }

    /// <summary>The backups that are this PC's to thin out: its own, and those from before the name said whose they are.</summary>
    public static IReadOnlyList<BackupFile> OfThisPc(IEnumerable<BackupFile> files, string? pc)
    {
        var mine = Clean(pc);
        return [.. files.Where(f => f.Pc is null || string.Equals(f.Pc, mine, StringComparison.OrdinalIgnoreCase))];
    }

    /// <summary>What Settings says about data restores put aside, with what it takes up; empty when there is none.</summary>
    public static string AsideText(IReadOnlyList<KeptAside> kept, DateTimeOffset now)
    {
        if (kept.Count == 0)
            return "";
        var size = Files.FileSizes.Format(kept.Sum(k => k.Bytes));
        var newest = kept.Max(k => k.At).ToLocalTime();
        var when = newest.Date == now.ToLocalTime().Date ? "today" : "on " + newest.ToString("d MMMM yyyy", CultureInfo.CurrentCulture);
        return kept.Count == 1
            ? $"Your data from before the restore {when} is still kept on this PC and takes up {size}. Once you're happy with the restore you can delete it."
            : $"Your data from before {kept.Count} restores, the last {when}, is still kept on this PC and takes up {size}. Once you're happy with the last one you can delete it.";
    }

    /// <summary>
    /// The backups to take off: all but the newest <see cref="Keep"/>, and the last one of each of the newest
    /// <see cref="Keep"/> days, so backing up by hand many times in a day doesn't push the days before it out. Only the
    /// app's own backup files are ever counted.
    /// </summary>
    public static IReadOnlyList<BackupFile> ToRemove(IEnumerable<BackupFile> files, int keep = Keep)
    {
        var newest = files.OrderByDescending(f => f.Made).ToList();
        var kept = newest.Take(keep).Concat(newest.GroupBy(f => f.Made.ToLocalTime().Date).Take(keep).Select(day => day.First())).ToHashSet();
        return [.. newest.Where(f => !kept.Contains(f))];
    }

    /// <summary>What to add after a new password when there are backups made with the one before; empty when there are none.</summary>
    public static string OlderNeedOldPassword(int older) => older switch
    {
        0 => "",
        1 => " The backup made before now still opens only with the old password, so keep that one too until it has gone.",
        _ => $" The {older} backups made before now still open only with the old password, so keep that one too until they have gone.",
    };

    /// <summary>Why a backup password can't be used, or null when it's fine.</summary>
    public static string? PasswordProblem(string password, string repeated)
    {
        if (password.Length < MinimumPasswordLength)
            return $"Use at least {MinimumPasswordLength} characters.";
        if (password != repeated)
            return "The two passwords don't match.";
        return null;
    }

    /// <summary>What the Settings page says about backups.</summary>
    public static string Status(BackupSettings settings, bool hasPassword, DateTimeOffset now)
    {
        if (!hasPassword)
            return "Backups are off. Choose a backup password to turn them on.";
        if (LastFailed(settings) && settings.LastProblem is { } problem)
            return "The last backup failed: " + problem;
        if (settings.LastBackup is not { } last)
            return "No backup yet. The first one runs in a moment.";
        var local = last.ToLocalTime();
        var when = local.Date == now.ToLocalTime().Date ? "today" : local.ToString("d MMMM yyyy", CultureInfo.InvariantCulture);
        return $"Last backup {when} at {local.ToString("HH:mm", CultureInfo.InvariantCulture)}.";
    }

    /// <summary>The newest attempt failed: a problem newer than the last good backup.</summary>
    public static bool LastFailed(BackupSettings settings) =>
        settings.LastProblem is not null && (settings.LastBackup is not { } ok || settings.LastProblemAt > ok);

    /// <summary>Whether Settings shows backups in red: off, the last one failed, or none for over two days.</summary>
    public static bool IsProblem(BackupSettings settings, bool hasPassword, DateTimeOffset now) =>
        !hasPassword || LastFailed(settings) || Overdue(settings, hasPassword, now);

    /// <summary>True when a backup password is set and backing up was tried, but it has never once worked.</summary>
    public static bool NeverWorked(BackupSettings settings, bool hasPassword) =>
        hasPassword && settings.LastBackup is null && LastFailed(settings);

    /// <summary>True when backups have been failing or missing for more than two days, worth a red note.</summary>
    public static bool Overdue(BackupSettings settings, bool hasPassword, DateTimeOffset now) =>
        hasPassword && settings.LastBackup is { } last && now - last > TimeSpan.FromDays(2);
}
