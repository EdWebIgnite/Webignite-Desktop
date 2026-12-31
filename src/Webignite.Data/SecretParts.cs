using System.Globalization;
using System.Text;

namespace Webignite.Data;

/// <summary>
/// A secret too long for one entry in Windows Credential Manager, such as a long sign-in token, is kept over several:
/// the first says how many there are, and each carries the same mark, so parts of two different saves are never put
/// together. One that fits is kept as it is.
/// </summary>
public static class SecretParts
{
    /// <summary>The most one entry holds (CRED_MAX_CREDENTIAL_BLOB_SIZE).</summary>
    public const int MostBytes = 5 * 512;

    // Starts a first entry that has others after it. No password starts with it.
    private const char Split = '\u0002';
    private const int MarkLength = 8;

    // Room for the split sign, the count and the mark in front of each part.
    private const int InEach = MostBytes - 32;

    private static string PartName(string name, int part) => name + "#" + (part + 1).ToString(CultureInfo.InvariantCulture);

    public static string? Read(string name, Func<string, byte[]?> read)
    {
        if (read(name) is not { } first)
            return null;
        if (CountOf(first) is not (> 1 and var count))
            return Encoding.UTF8.GetString(first);
        var mark = first.AsSpan(2, MarkLength).ToArray();
        var whole = new List<byte>(first[(2 + MarkLength)..]);
        for (var part = 1; part < count; part++)
        {
            if (read(PartName(name, part)) is not { } more || !more.AsSpan().StartsWith(mark))
                return null; // half saved: as good as none, so it is asked for again
            whole.AddRange(more[MarkLength..]);
        }
        return Encoding.UTF8.GetString([.. whole]);
    }

    public static void Write(string name, string secret, Func<string, byte[]?> read, Action<string, byte[]> write, Action<string> delete)
    {
        var bytes = Encoding.UTF8.GetBytes(secret);
        var had = CountOf(read(name));
        var parts = bytes.Length <= MostBytes ? [bytes] : bytes.Chunk(InEach).ToList();
        if (parts.Count == 1)
            write(name, bytes);
        else
        {
            var mark = Encoding.ASCII.GetBytes(Guid.NewGuid().ToString("N")[..MarkLength]);
            for (var part = 1; part < parts.Count; part++)
                write(PartName(name, part), [.. mark, .. parts[part]]);
            write(name, [(byte)Split, (byte)parts.Count, .. mark, .. parts[0]]);
        }
        for (var part = parts.Count; part < had; part++)
            delete(PartName(name, part));
    }

    public static void Delete(string name, Func<string, byte[]?> read, Action<string> delete)
    {
        var had = CountOf(read(name));
        delete(name);
        for (var part = 1; part < had; part++)
            delete(PartName(name, part));
    }

    private static int CountOf(byte[]? first) => first is { Length: > 2 + MarkLength } && first[0] == Split ? first[1] : 1;
}
