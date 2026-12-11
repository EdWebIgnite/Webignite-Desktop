using System.Security.Cryptography;
using System.Text;

namespace Webignite.Core.Phone;

/// <summary>
/// The lock on what the PC hands to the phone in a QR code: the QR holds it locked, and an 8-letter code shown beside
/// it unlocks it, so a photo of the QR alone opens nothing. AES-GCM with a key stretched from the code (PBKDF2,
/// SHA-256), the QR's kind (its prefix) bound in, so one kind of code can't be passed off as another.
/// </summary>
public static class QrLock
{
    /// <summary>Letters and digits that can't be mistaken for each other (no 0, O, 1, I or L).</summary>
    private const string Alphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";

    public const int CodeLength = 8;
    private const int Iterations = 210_000;
    private const int SaltSize = 16;
    private const int NonceSize = 12;
    private const int TagSize = 16;

    /// <summary>Why a scanned QR didn't open.</summary>
    public enum Trouble
    {
        None,
        NotOurs,
        Unreadable,
        CodeLength,
        WrongCode,
    }

    /// <summary>Locks <paramref name="plain"/> behind a new code: the QR's text and the code to show, as XXXX-XXXX.</summary>
    public static (string Payload, string Code) Lock(string prefix, byte[] plain)
    {
        ArgumentNullException.ThrowIfNull(prefix);
        ArgumentNullException.ThrowIfNull(plain);
        var code = NewCode();
        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var sealedBytes = new byte[plain.Length];
        var tag = new byte[TagSize];
        using (var aes = new AesGcm(Key(code, salt), TagSize))
            aes.Encrypt(nonce, plain, sealedBytes, tag, Encoding.ASCII.GetBytes(prefix));
        return (prefix + Convert.ToBase64String([.. salt, .. nonce, .. tag, .. sealedBytes]), code[..4] + "-" + code[4..]);
    }

    /// <summary>Whether scanned text is a QR of this kind at all.</summary>
    public static bool Is(string prefix, string? scanned) => scanned?.Trim().StartsWith(prefix, StringComparison.Ordinal) == true;

    /// <summary>Tidies what the person typed: capitals, with spaces, dashes and anything else left out.</summary>
    public static string Tidy(string typed) =>
        new([.. (typed ?? "").ToUpperInvariant().Where(c => Alphabet.Contains(c, StringComparison.Ordinal))]);

    /// <summary>Opens a scanned QR with the typed code; what's inside, or why it wouldn't open.</summary>
    public static (byte[]? Plain, Trouble Trouble) Open(string prefix, string scanned, string typed)
    {
        ArgumentNullException.ThrowIfNull(prefix);
        if (!Is(prefix, scanned))
            return (null, Trouble.NotOurs);
        byte[] all;
        try
        {
            all = Convert.FromBase64String(scanned.Trim()[prefix.Length..]);
        }
        catch (FormatException)
        {
            return (null, Trouble.Unreadable);
        }
        if (all.Length <= SaltSize + NonceSize + TagSize)
            return (null, Trouble.Unreadable);
        var code = Tidy(typed);
        if (code.Length != CodeLength)
            return (null, Trouble.CodeLength);

        var salt = all[..SaltSize];
        var nonce = all[SaltSize..(SaltSize + NonceSize)];
        var tag = all[(SaltSize + NonceSize)..(SaltSize + NonceSize + TagSize)];
        var sealedBytes = all[(SaltSize + NonceSize + TagSize)..];
        var plain = new byte[sealedBytes.Length];
        try
        {
            using var aes = new AesGcm(Key(code, salt), TagSize);
            aes.Decrypt(nonce, sealedBytes, tag, plain, Encoding.ASCII.GetBytes(prefix));
        }
        catch (AuthenticationTagMismatchException)
        {
            return (null, Trouble.WrongCode);
        }
        return (plain, Trouble.None);
    }

    private static string NewCode() =>
        new([.. Enumerable.Range(0, CodeLength).Select(_ => Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)])]);

    private static byte[] Key(string code, byte[] salt) =>
        Rfc2898DeriveBytes.Pbkdf2(Encoding.ASCII.GetBytes(code), salt, Iterations, HashAlgorithmName.SHA256, 32);
}
