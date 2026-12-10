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
    public bool CanLock { get; set; }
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

    public void OpenLink(Uri link)
    {
    }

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
