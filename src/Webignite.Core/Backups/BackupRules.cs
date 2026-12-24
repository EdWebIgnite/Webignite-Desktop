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
public sealed record BackupFile(string Path, DateTimeOffset Made);

public static class BackupRules
{
    public const string Extension = ".wbak";
    public const int Keep = 14;
    public const int MinimumPasswordLength = 10;
    public static readonly TimeSpan Every = TimeSpan.FromDays(1);

    /// <summary>A backup is due once a day, and straight away if there has never been one.</summary>
    public static bool IsDue(BackupSettings settings, DateTimeOffset now) =>
        settings.LastBackup is not { } last || now - last >= Every;

    /// <summary>"Webignite backup 2026-11-01 1030.wbak", in local time so it sorts and reads naturally.</summary>
    public static string FileName(DateTimeOffset made) =>
        "Webignite backup " + made.ToLocalTime().ToString("yyyy-MM-dd HHmmss", CultureInfo.InvariantCulture) + Extension;

    /// <summary>Reads the time back out of a backup file name, or null for any other file.</summary>
    public static DateTimeOffset? MadeAt(string fileName)
    {
        const string prefix = "Webignite backup ";
        if (!fileName.StartsWith(prefix, StringComparison.Ordinal) || !fileName.EndsWith(Extension, StringComparison.OrdinalIgnoreCase))
            return null;
        var stamp = fileName[prefix.Length..^Extension.Length];
        return DateTime.TryParseExact(stamp, "yyyy-MM-dd HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var local)
            ? new DateTimeOffset(local)
            : null;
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
