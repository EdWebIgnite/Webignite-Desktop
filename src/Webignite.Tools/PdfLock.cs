using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Webignite.Tools;

/// <summary>
/// Locks a PDF with a password, as PDF readers know it: AES with a 256-bit key (the standard security handler, revision 6
/// of ISO 32000-2, which Acrobat, Edge, Chrome and Preview open). PDFium opens locked files but can't lock one, so this
/// writes the file PDFium saved again with every string and stream in it scrambled. The key is chosen by chance and is in
/// the file only as scrambled by the password, so without the password nobody gets it back, Ignis included.
/// </summary>
public static class PdfLock
{
    /// <summary>The PDF given, opened only with <paramref name="password"/>. It must be one that isn't locked.</summary>
    public static byte[] Lock(byte[] pdf, string password)
    {
        if (password.Length == 0)
            throw new ArgumentException("Type a password.", nameof(password));
        byte[] plain;
        lock (PdfPages.Gate)
        {
            // As PDFium writes it: one plain list of objects, whatever way the file was made.
            using var document = Pdfium.Open(pdf);
            plain = Pdfium.Save(document.Handle, unlocked: true);
        }
        using var writer = new Writer(plain);
        var locked = writer.Write(password);
        // Opened once as the person will, so a file that can't be opened again is never what they are left with.
        if (PdfEdit.Unlock(locked, password) is not { } opened || PdfText.Pages(opened) != PdfText.Pages(plain))
            throw new IOException("This PDF couldn't be locked.");
        return locked;
    }

    private sealed class Writer(byte[] pdf) : IDisposable
    {
        private readonly MemoryStream target = new();
        private readonly byte[] key = RandomNumberGenerator.GetBytes(32);

        public void Dispose() => target.Dispose();

        public byte[] Write(string password)
        {
            var (offsets, trailer) = ReadList();
            target.Write("%PDF-1.7\n%\u00E2\u00E3\u00CF\u00D3\n"u8);
            var places = new SortedDictionary<int, long>();
            foreach (var (number, offset) in offsets.OrderBy(o => o.Key))
            {
                places[number] = target.Position;
                var at = Skip(offset);
                at = Skip(Number(at).End);      // the object's number
                at = Skip(Number(at).End);      // its generation
                at += 3;                        // obj
                Put($"{number} 0 obj\n");
                Object(at);
                Put("\nendobj\n");
            }
            var size = offsets.Keys.Max() + 1;
            places[size] = target.Position;
            Put($"{size} 0 obj\n{Handler(password)}\nendobj\n");

            var list = target.Position;
            Put($"xref\n0 {size + 1}\n0000000000 65535 f \n");
            for (var i = 1; i <= size; i++)
                Put(places.TryGetValue(i, out var place) ? $"{place:D10} 00000 n \n" : "0000000000 65535 f \n");
            var id = Hex(RandomNumberGenerator.GetBytes(16));
            Put($"trailer\n<< /Size {size + 1} /Root {trailer.Root} 0 R{(trailer.Info is { } info ? $" /Info {info} 0 R" : "")} /Encrypt {size} 0 R /ID [{id} {id}] >>\nstartxref\n{list}\n%%EOF\n");
            return target.ToArray();
        }

        // What says how to open it: the password's fingerprint, and the key scrambled by the password (as the one who opens
        // it and, with a password by chance that nobody has, as its owner).
        private string Handler(string password)
        {
            var user = Encoding.UTF8.GetBytes(password.Normalize(NormalizationForm.FormKC));
            user = user.Length > 127 ? user[..127] : user;
            var owner = RandomNumberGenerator.GetBytes(32);
            var (u, ue) = Sides(user, []);
            var (o, oe) = Sides(owner, u);
            // What may be done once it is open: everything.
            byte[] rights = [0xFC, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, (byte)'T', (byte)'a', (byte)'d', (byte)'b', .. RandomNumberGenerator.GetBytes(4)];
            using var aes = Aes.Create();
            aes.Key = key;
            return $"<< /Filter /Standard /V 5 /R 6 /Length 256 /P -4 /EncryptMetadata true /CF << /StdCF << /CFM /AESV3 /AuthEvent /DocOpen /Length 32 >> >> /StmF /StdCF /StrF /StdCF"
                + $" /U {Hex(u)} /UE {Hex(ue)} /O {Hex(o)} /OE {Hex(oe)} /Perms {Hex(aes.EncryptEcb(rights, PaddingMode.None))} >>";
        }

        private (byte[] Check, byte[] Key) Sides(byte[] password, byte[] with)
        {
            var (check, salt) = (RandomNumberGenerator.GetBytes(8), RandomNumberGenerator.GetBytes(8));
            using var aes = Aes.Create();
            aes.Key = Hash(password, salt, with);
            return ([.. Hash(password, check, with), .. check, .. salt], aes.EncryptCbc(key, new byte[16], PaddingMode.None));
        }

        // The standard's own way from a password to a key (algorithm 2.B): many rounds, so guessing takes long.
        private static byte[] Hash(byte[] password, byte[] salt, byte[] with)
        {
            byte[] k = SHA256.HashData([.. password, .. salt, .. with]);
            for (var round = 0; ; round++)
            {
                byte[] once = [.. password, .. k, .. with];
                var many = new byte[once.Length * 64];
                for (var i = 0; i < 64; i++)
                    once.CopyTo(many, i * once.Length);
                using var aes = Aes.Create();
                aes.Key = k[..16];
                var e = aes.EncryptCbc(many, k.AsSpan(16, 16), PaddingMode.None);
                k = (e.Take(16).Sum(b => b) % 3) switch
                {
                    0 => SHA256.HashData(e),
                    1 => SHA384.HashData(e),
                    _ => SHA512.HashData(e),
                };
                if (round >= 63 && e[^1] <= round - 31)
                    return k[..32];
            }
        }

        private byte[] Scramble(ReadOnlySpan<byte> bytes)
        {
            using var aes = Aes.Create();
            aes.Key = key;
            var start = RandomNumberGenerator.GetBytes(16);
            return [.. start, .. aes.EncryptCbc(bytes, start)];
        }

        // One object, its strings scrambled, and its stream when it has one.
        private void Object(int at)
        {
            at = Skip(at);
            var from = target.Position;
            var end = Value(at, out var length);
            var next = Skip(end);
            if (!Is(next, "stream"))
                return;
            if (length is not { } size)
                throw Unreadable();
            next += 6;
            next += pdf[next] == '\r' ? 2 : 1;
            var scrambled = Scramble(pdf.AsSpan(next, size));
            // The stream is longer now, and says so itself.
            var words = target.ToArray().AsSpan((int)from).ToArray();
            target.SetLength(from);
            var mark = words.AsSpan().LastIndexOf(">>"u8);
            target.Write(words.AsSpan(0, mark));
            Put($" /Length {scrambled.Length} >>\nstream\n");
            target.Write(scrambled);
            Put("\nendstream");
        }

        // Writes the value that starts here and says where it ends. The length a stream's own list gives is taken out of the
        // list and handed back, as the stream changes its length.
        private int Value(int at, out int? length, bool outermost = true)
        {
            length = null;
            var first = pdf[at];
            if (first == '<' && pdf[at + 1] == '<')
            {
                Put("<<");
                at = Skip(at + 2);
                while (!(pdf[at] == '>' && pdf[at + 1] == '>'))
                {
                    var name = Word(at);
                    var said = Encoding.Latin1.GetString(pdf, at, name - at);
                    var value = Skip(name);
                    if (outermost && said == "/Length" && StreamLength(value) is { } given)
                    {
                        length = given.Length;
                        at = Skip(given.End);
                        // Kept when it turns out to be a list that isn't a stream's.
                        if (!IsStreamList(at))
                            Put($" /Length {given.Length}");
                        continue;
                    }
                    Put(" ");
                    target.Write(pdf, at, name - at);
                    Put(" ");
                    at = Skip(Value(value, out _, outermost: false));
                }
                Put(" >>");
                return at + 2;
            }
            if (first == '[')
            {
                Put("[");
                at = Skip(at + 1);
                while (pdf[at] != ']')
                {
                    Put(" ");
                    at = Skip(Value(at, out _, outermost: false));
                }
                Put(" ]");
                return at + 1;
            }
            if (first is (byte)'(' or (byte)'<')
            {
                var (words, after) = first == '(' ? Plain(at) : HexWords(at);
                Put(Hex(Scramble(words)));
                return after;
            }
            // A name, a number, true, false, null, or "12 0 R", which is written as the three words it is.
            var last = Word(at);
            if (last == at)
                throw Unreadable();
            target.Write(pdf, at, last - at);
            return last;
        }

        // The list ends with ">>" and the word "stream" after it. Lists inside this one are stepped over whole.
        private bool IsStreamList(int at)
        {
            while (!(pdf[at] == '>' && pdf[at + 1] == '>'))
                at = Skip(After(at));
            return Is(Skip(at + 2), "stream");
        }

        private int After(int at)
        {
            if (pdf[at] == '(')
                return Plain(at).End;
            var list = pdf[at] == '<' && pdf[at + 1] == '<';
            if (pdf[at] == '<' && !list)
                return HexWords(at).End;
            if (!list && pdf[at] != '[')
                return Word(at) is var end && end > at ? end : throw Unreadable();
            at = Skip(at + (list ? 2 : 1));
            while (!(list ? pdf[at] == '>' && pdf[at + 1] == '>' : pdf[at] == ']'))
                at = Skip(After(at));
            return at + (list ? 2 : 1);
        }

        private (int Length, int End)? StreamLength(int at)
        {
            if (!char.IsAsciiDigit((char)pdf[at]))
                return null;
            var (number, end) = Number(at);
            var generation = Skip(end);
            if (!char.IsAsciiDigit((char)pdf[generation]))
                return (number, end);
            var mark = Skip(Number(generation).End);
            if (pdf[mark] != 'R')
                return (number, end);
            // "12 0 R": the length is an object of its own.
            var there = Skip(Offsets[number]);
            there = Skip(Number(Skip(Number(there).End)).End) + 3;
            return (Number(Skip(there)).Value, mark + 1);
        }

        // A string in brackets, as the bytes it stands for.
        private (byte[] Bytes, int End) Plain(int at)
        {
            var bytes = new List<byte>();
            var deep = 1;
            for (at++; ; at++)
            {
                var c = pdf[at];
                if (c == '\\')
                {
                    c = pdf[++at];
                    if (c is >= (byte)'0' and <= (byte)'7')
                    {
                        var value = 0;
                        for (var i = 0; i < 3 && pdf[at] is >= (byte)'0' and <= (byte)'7'; i++)
                            value = value * 8 + (pdf[at++] - '0');
                        at--;
                        bytes.Add((byte)value);
                    }
                    else if (c == '\r')
                    {
                        if (pdf[at + 1] == '\n')
                            at++;
                    }
                    else if (c != '\n')
                    {
                        bytes.Add(c switch
                        {
                            (byte)'n' => (byte)'\n',
                            (byte)'r' => (byte)'\r',
                            (byte)'t' => (byte)'\t',
                            (byte)'b' => (byte)'\b',
                            (byte)'f' => (byte)'\f',
                            _ => c,
                        });
                    }
                    continue;
                }
                deep += c == '(' ? 1 : c == ')' ? -1 : 0;
                if (deep == 0)
                    return ([.. bytes], at + 1);
                bytes.Add(c);
            }
        }

        private (byte[] Bytes, int End) HexWords(int at)
        {
            var end = Array.IndexOf(pdf, (byte)'>', at);
            if (end < 0)
                throw Unreadable();
            var digits = string.Concat(Encoding.ASCII.GetString(pdf, at + 1, end - at - 1).Where(char.IsAsciiHexDigit));
            return (Convert.FromHexString(digits.Length % 2 == 1 ? digits + "0" : digits), end + 1);
        }

        // Reading the list at the end of the file: where each object starts, and which are the first and the one about the file.

        private Dictionary<int, int> Offsets { get; } = [];

        private (Dictionary<int, int> Offsets, (int Root, int? Info) Trailer) ReadList()
        {
            var last = pdf.AsSpan().LastIndexOf("startxref"u8);
            if (last < 0)
                throw Unreadable();
            var at = Number(Skip(last + 9)).Value;
            if (!Is(at, "xref"))
                throw Unreadable();
            at = Skip(at + 4);
            while (char.IsAsciiDigit((char)pdf[at]))
            {
                var (first, end) = Number(at);
                (var count, end) = Number(Skip(end));
                at = Skip(end);
                for (var i = 0; i < count; i++)
                {
                    (var offset, end) = Number(at);
                    end = Skip(Number(Skip(end)).End);
                    if (pdf[end] == 'n' && offset > 0)
                        Offsets[first + i] = offset;
                    at = Skip(end + 1);
                }
            }
            if (!Is(at, "trailer") || Offsets.Count == 0)
                throw Unreadable();
            int? root = null, info = null;
            at = Skip(at + 7);
            at = Skip(at + 2);
            while (!(pdf[at] == '>' && pdf[at + 1] == '>'))
            {
                var name = Word(at);
                var said = Encoding.Latin1.GetString(pdf, at, name - at);
                var value = Skip(name);
                if (said == "/Root")
                    root = Number(value).Value;
                if (said == "/Info" && char.IsAsciiDigit((char)pdf[value]) && Offsets.ContainsKey(Number(value).Value))
                    info = Number(value).Value;
                at = value;
                while (pdf[at] != '/' && !(pdf[at] == '>' && pdf[at + 1] == '>'))
                    at = Skip(After(at));
            }
            return (Offsets, (root ?? throw Unreadable(), info));
        }

        private (int Value, int End) Number(int at)
        {
            var end = at;
            while (end < pdf.Length && char.IsAsciiDigit((char)pdf[end]))
                end++;
            return end > at ? (int.Parse(pdf.AsSpan(at, end - at), NumberStyles.None, CultureInfo.InvariantCulture), end) : throw Unreadable();
        }

        // Past spaces, line ends and remarks.
        private int Skip(int at)
        {
            while (at < pdf.Length)
            {
                if (pdf[at] == '%')
                {
                    while (at < pdf.Length && pdf[at] is not ((byte)'\n' or (byte)'\r'))
                        at++;
                }
                else if (pdf[at] is 0 or 9 or 10 or 12 or 13 or 32)
                {
                    at++;
                }
                else
                {
                    return at;
                }
            }
            throw Unreadable();
        }

        // Where the word that starts here ends: a name with its slash, a number, true, R.
        private int Word(int at)
        {
            var end = pdf[at] == '/' ? at + 1 : at;
            while (end < pdf.Length && pdf[end] is not (0 or 9 or 10 or 12 or 13 or 32 or (byte)'(' or (byte)')' or (byte)'<' or (byte)'>' or (byte)'[' or (byte)']' or (byte)'{' or (byte)'}' or (byte)'/' or (byte)'%'))
                end++;
            return end;
        }

        private bool Is(int at, string word) => at + word.Length <= pdf.Length && pdf.AsSpan(at, word.Length).SequenceEqual(Encoding.ASCII.GetBytes(word));

        private void Put(FormattableString text) => target.Write(Encoding.Latin1.GetBytes(FormattableString.Invariant(text)));

        private void Put(string text) => target.Write(Encoding.Latin1.GetBytes(text));

        private static string Hex(byte[] bytes) => $"<{Convert.ToHexString(bytes)}>";

        private static IOException Unreadable() => new("This PDF is put together in a way that can't be locked.");
    }
}
