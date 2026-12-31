using System.Security.Cryptography;
using System.Text;

namespace Webignite.Core.Phone;

/// <summary>
/// A second lock, inside the workspace key's, for what is one person's alone (their calendar): a key only their PC
/// and the phones signed in from it hold, handed over in the sign-in QR code (<see cref="PhoneSignIn"/>). Your
/// partner's PC can open the workspace lock but not this one. The same words lock to the same text, so a record
/// that didn't change isn't sent again; the nonce is made from the words, so it never repeats for different ones.
/// </summary>
public static class PersonalLock
{
    public const int KeyBytes = 32;

    private static readonly byte[] Bound = Encoding.UTF8.GetBytes("ignis personal lock");

    public static byte[] NewKey() => RandomNumberGenerator.GetBytes(KeyBytes);

    private const string ApartMark = "_for_";

    /// <summary>
    /// The id a person's copy goes under when they use two PCs: each PC then has one of its own on the server for the
    /// phones signed in from it, rather than the last to send taking the other's place. Made from the key, which it
    /// doesn't give away.
    /// </summary>
    public static string ApartId(string personId, byte[] key) =>
        personId + ApartMark + Convert.ToHexStringLower(HMACSHA256.HashData(key, "ignis which pc"u8))[..12];

    /// <summary>Whether this is such an id, and not one made with this key.</summary>
    public static bool IsForAnother(string id, byte[]? key)
    {
        ArgumentNullException.ThrowIfNull(id);
        return id.IndexOf(ApartMark, StringComparison.Ordinal) is > 0 and var at && (key is null || ApartId(id[..at], key) != id);
    }

    public static string Seal(string text, byte[] key)
    {
        ArgumentNullException.ThrowIfNull(key);
        var plain = Encoding.UTF8.GetBytes(text);
        var nonce = HMACSHA256.HashData(key, plain)[..12];
        var cipher = new byte[plain.Length];
        var tag = new byte[16];
        using (var aes = new AesGcm(key, 16))
            aes.Encrypt(nonce, plain, cipher, tag, Bound);
        return Convert.ToBase64String([.. nonce, .. tag, .. cipher]);
    }

    /// <summary>The words again, or null when it was locked with another key or changed.</summary>
    public static string? Open(string? locked, byte[]? key)
    {
        if (string.IsNullOrEmpty(locked) || key is not { Length: KeyBytes })
            return null;
        try
        {
            var all = Convert.FromBase64String(locked);
            if (all.Length < 28)
                return null;
            var plain = new byte[all.Length - 28];
            using var aes = new AesGcm(key, 16);
            aes.Decrypt(all.AsSpan(0, 12), all.AsSpan(28), all.AsSpan(12, 16), plain, Bound);
            return Encoding.UTF8.GetString(plain);
        }
        catch (Exception e) when (e is FormatException or CryptographicException or ArgumentException)
        {
            return null;
        }
    }
}
