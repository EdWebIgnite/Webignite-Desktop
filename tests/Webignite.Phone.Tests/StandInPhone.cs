using System.Security.Cryptography;
using Avalonia.Controls;
using Webignite.Data;

namespace Webignite.Phone.Tests;

/// <summary>A phone for the tests: a throwaway folder, passwords in memory, and answers set by each test.</summary>
public sealed class StandInPhone : IPhone, IDisposable
{
    private readonly byte[] key = RandomNumberGenerator.GetBytes(32);

    public string DataFolder { get; } = Path.Combine(Path.GetTempPath(), "ignis-phone-" + Guid.NewGuid().ToString("N"));
    public ISecretStore Secrets { get; } = new MemorySecretStore();
    public int Version { get; set; } = 10;
    public string VersionName => "0.1." + Version.ToString(System.Globalization.CultureInfo.InvariantCulture);
    public string DeviceName => "Ignis on a test phone";
    public List<Uri> Links { get; } = [];
    public bool CanLock { get; set; }
    public bool CanNotify { get; set; } = true;
    public int NotificationSettingsOpened { get; private set; }
    public void OpenNotificationSettings() => NotificationSettingsOpened++;
    public bool LetsIn { get; set; } = true;
    public string? NextScan { get; set; }
    public int UnlockAsks { get; private set; }

    public byte[] VaultKey() => key;

    public Task<bool> UnlockAsync()
    {
        UnlockAsks++;
        return Task.FromResult(LetsIn);
    }

    public Task<string?> ScanQrAsync() => Task.FromResult(NextScan);

    public IMailViewer NewMailViewer() => throw new NotSupportedException("The tests show no mail.");

    /// <summary>Whether the phone has an app for the links it is given.</summary>
    public bool OpensLinks { get; set; } = true;

    public bool OpenLink(Uri link)
    {
        if (OpensLinks)
            Links.Add(link);
        return OpensLinks;
    }

    /// <summary>The picked file can't be read, as one in Drive with no signal.</summary>
    public bool PickFails { get; set; }

    /// <summary>What the next Attach picks.</summary>
    public List<PickedFile> NextPick { get; } = [];

    /// <summary>Files saved or opened, by name.</summary>
    public List<string> Saved { get; } = [];
    public List<string> Opened { get; } = [];

    public Task<IReadOnlyList<PickedFile>> PickFilesAsync()
    {
        if (PickFails)
            throw new IOException("The file is in Drive and there's no signal.");
        IReadOnlyList<PickedFile> picked = [.. NextPick];
        NextPick.Clear();
        return Task.FromResult(picked);
    }

    public Task<bool> SaveFileAsync(string name, byte[] data)
    {
        Saved.Add(name);
        return Task.FromResult(true);
    }

    /// <summary>Whether the phone has an app for the files it is given to open; without one Android throws.</summary>
    public bool OpensFiles { get; set; } = true;

    public Task OpenFileAsync(string name, string contentType, byte[] data)
    {
        if (!OpensFiles)
            throw new InvalidOperationException("No Activity found to handle Intent { act=android.intent.action.VIEW typ=" + contentType + " }");
        Opened.Add(name);
        return Task.CompletedTask;
    }

    /// <summary>When Android was asked to run the look for mail again.</summary>
    public List<DateTimeOffset> Looks { get; } = [];

    public void LookAgainAt(DateTimeOffset when) => Looks.Add(when);

    /// <summary>When Android was last asked to wake Ignis for a reminder.</summary>
    public DateTimeOffset? Reminds { get; private set; }

    public void RemindAt(DateTimeOffset? when) => Reminds = when;

    public int WidgetsDrawn { get; private set; }

    public void DrawWidgets() => WidgetsDrawn++;

    public PickedFile? NextPhoto { get; set; }

    public Task<PickedFile?> TakePhotoAsync() => Task.FromResult(NextPhoto);

    public void Dispose()
    {
        try
        {
            Directory.Delete(DataFolder, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}
