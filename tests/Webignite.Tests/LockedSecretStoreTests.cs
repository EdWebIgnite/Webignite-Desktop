using System.Security.Cryptography;
using System.Text;
using Webignite.Data;

namespace Webignite.Tests;

/// <summary>The file a Mac keeps passwords and sign-ins in, with a plain key standing in for the Keychain's.</summary>
public sealed class LockedSecretStoreTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("webignite-secrets-").FullName;
    private readonly Vault vault = new(RandomNumberGenerator.GetBytes(32));

    private string FilePath => Path.Combine(root, "data", "secrets.bin");

    // Each call is another program on the same file.
    private LockedSecretStore Store() => new(FilePath, plain => vault.Encrypt(plain, "secrets"), stored => vault.Decrypt(stored, "secrets"));

    public void Dispose() => Directory.Delete(root, recursive: true);

    [Fact]
    public void Keeps_passwords_for_the_next_start_and_never_in_the_open()
    {
        Assert.Null(Store().Read("Mail/eddie@example.co.za"));
        Store().Write("Mail/eddie@example.co.za", "geheim-123");
        Assert.Equal("geheim-123", Store().Read("Mail/eddie@example.co.za"));

        var onDisk = Encoding.UTF8.GetString(File.ReadAllBytes(FilePath));
        Assert.DoesNotContain("geheim-123", onDisk, StringComparison.Ordinal);
        Assert.DoesNotContain("eddie", onDisk, StringComparison.Ordinal);
    }

    [Fact]
    public void Forgets_only_the_one_asked()
    {
        var store = Store();
        store.Write("one", "1");
        store.Write("two", "2");
        store.Delete("one");
        store.Delete("never there");
        Assert.Null(store.Read("one"));
        Assert.Equal("2", store.Read("two"));
    }

    [Fact]
    public void Knows_when_it_cant_be_opened()
    {
        Assert.True(Store().Opens()); // no file yet
        Store().Write("one", "1");
        Assert.True(Store().Opens());
        var other = new Vault(RandomNumberGenerator.GetBytes(32));
        Assert.False(new LockedSecretStore(FilePath, plain => other.Encrypt(plain, "secrets"), stored => other.Decrypt(stored, "secrets")).Opens());
    }

    [Fact]
    public void Two_programs_writing_at_once_lose_nothing()
    {
        Parallel.For(0, 30, i => Store().Write($"name {i}", $"secret {i}"));
        var store = Store();
        Assert.All(Enumerable.Range(0, 30), i => Assert.Equal($"secret {i}", store.Read($"name {i}")));
    }

    [Fact]
    public void A_file_that_cant_be_unlocked_is_said_so_and_left_alone()
    {
        Store().Write("one", "1");
        var before = File.ReadAllBytes(FilePath);
        var stranger = new LockedSecretStore(FilePath, p => p, _ => throw new CryptographicException("not mine"));
        Assert.Throws<CryptographicException>(() => stranger.Write("two", "2"));
        Assert.Equal(before, File.ReadAllBytes(FilePath));
    }
}
