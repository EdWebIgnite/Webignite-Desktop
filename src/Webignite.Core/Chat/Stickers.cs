namespace Webignite.Core.Chat;

/// <summary>
/// A sticker for the chat: a picture the person added (a PNG, its white background cleared), shared with the team so
/// either of you can send it. Taken away by marking it removed, so the other PC lets it go too.
/// </summary>
public sealed record Sticker
{
    public required string Id { get; init; }
    public string Name { get; init; } = "";

    /// <summary>The picture as a PNG, at most <see cref="StickerRules.MostBytes"/>; empty once removed.</summary>
    public byte[] Picture { get; init; } = [];

    /// <summary>Who added it (the team's person id).</summary>
    public string From { get; init; } = "";

    public required DateTimeOffset Added { get; init; }

    /// <summary>When it was last changed (added or removed), so the later change wins between the two PCs.</summary>
    public required DateTimeOffset Updated { get; init; }

    public bool Removed { get; init; }

    public static string NewId() => Guid.CreateVersion7().ToString("N");
}

public static class StickerRules
{
    /// <summary>A sticker is drawn at most this big, which is plenty for the chat and keeps each one small.</summary>
    public const int Largest = 256;

    /// <summary>The most a sticker's picture may be, so it travels as one record.</summary>
    public const int MostBytes = 300 * 1024;

    /// <summary>The name of the picture that goes with a sticker message.</summary>
    public const string FileName = "sticker.png";

    public static bool IsSticker(ChatMessage message) => message.StickerId is not null && message.Text.Length == 0;

    /// <summary>The stickers to offer, oldest first, leaving out removed ones.</summary>
    public static IReadOnlyList<Sticker> Kept(IEnumerable<Sticker> stickers) =>
        [.. stickers.Where(s => !s.Removed && s.Picture.Length > 0).OrderBy(s => s.Added).ThenBy(s => s.Id, StringComparer.Ordinal)];

    /// <summary>Whether a sticker arriving from the other PC replaces the one here: the later change wins.</summary>
    public static bool TakeArriving(Sticker? here, Sticker arriving) => here is null || arriving.Updated > here.Updated;

    /// <summary>A sticker taken away: marked removed, with its picture dropped.</summary>
    public static Sticker Remove(Sticker sticker, DateTimeOffset now) => sticker with { Removed = true, Picture = [], Updated = now };

    /// <summary>The name for a sticker cut from a file: the file's name, numbered when one file gives several.</summary>
    public static string NameFor(string fileName, int index, int count)
    {
        var name = Path.GetFileNameWithoutExtension(fileName[(fileName.LastIndexOfAny(['/', '\\']) + 1)..]).Trim();
        if (name.Length == 0)
            name = "Sticker";
        return count > 1 ? $"{name} {index + 1}" : name;
    }
}

/// <summary>A picture's pixels, four bytes each with the alpha last (BGRA or RGBA: white is white either way).</summary>
public sealed record StickerPixels(int Width, int Height, byte[] Data)
{
    public int At(int x, int y) => (y * Width + x) * 4;

    public StickerPixels Crop(StickerArea area)
    {
        var data = new byte[area.Width * area.Height * 4];
        for (var y = 0; y < area.Height; y++)
            Array.Copy(Data, At(area.Left, area.Top + y), data, y * area.Width * 4, area.Width * 4);
        return new StickerPixels(area.Width, area.Height, data);
    }
}

public readonly record struct StickerArea(int Left, int Top, int Width, int Height)
{
    public int Right => Left + Width;
    public int Bottom => Top + Height;

    public StickerArea Join(StickerArea other)
    {
        var left = Math.Min(Left, other.Left);
        var top = Math.Min(Top, other.Top);
        return new StickerArea(left, top, Math.Max(Right, other.Right) - left, Math.Max(Bottom, other.Bottom) - top);
    }
}

/// <summary>
/// A sheet of stickers cut into one per sticker, as they come from a sticker maker: pictures on a white (or clear)
/// background with white between them. Rows are found first, then the stickers along each row; a small piece on its
/// own (confetti, a drop of sweat) joins the sticker nearest it. The white around each sticker is cleared, while white
/// inside it (eyes, teeth, a tick) stays.
/// </summary>
public static class StickerCutting
{
    /// <summary>Near enough to white, or clear, to count as background.</summary>
    public static bool IsBackground(byte[] data, int i) =>
        data[i + 3] < 24 || (data[i] >= 232 && data[i + 1] >= 232 && data[i + 2] >= 232);

    /// <summary>The stickers on a sheet, each trimmed to what's drawn; a single picture gives one.</summary>
    public static IReadOnlyList<StickerArea> Cut(StickerPixels sheet)
    {
        var rows = Runs(sheet.Height, y => LineHasInk(sheet, y, 0, sheet.Width, horizontal: true), Gap(sheet.Height));
        var pieces = new List<StickerArea>();
        foreach (var (top, bottom) in rows)
        {
            var columns = Runs(sheet.Width, x => LineHasInk(sheet, x, top, bottom, horizontal: false), Gap(sheet.Width));
            foreach (var (left, right) in columns)
                if (Trim(sheet, new StickerArea(left, top, right - left, bottom - top)) is { } piece)
                    pieces.Add(piece);
        }
        return JoinSmall(pieces);
    }

    // Lines this far apart or less are one piece: a gap smaller than this is inside a sticker, not between two.
    private static int Gap(int length) => Math.Max(3, length / 100);

    private static bool LineHasInk(StickerPixels sheet, int at, int from, int to, bool horizontal)
    {
        var ink = 0;
        var allowed = Math.Max(1, (to - from) / 400); // a speck or two of noise isn't a sticker
        for (var i = from; i < to; i++)
        {
            var index = horizontal ? sheet.At(i, at) : sheet.At(at, i);
            if (!IsBackground(sheet.Data, index) && ++ink > allowed)
                return true;
        }
        return false;
    }

    // Stretches of lines with something drawn on them, joining stretches separated by less than the gap.
    private static List<(int Start, int End)> Runs(int length, Func<int, bool> hasInk, int gap)
    {
        var runs = new List<(int Start, int End)>();
        int? start = null;
        var lastInk = -1;
        for (var i = 0; i < length; i++)
        {
            if (!hasInk(i))
                continue;
            if (start is null)
                start = i;
            else if (i - lastInk > gap)
            {
                runs.Add((start.Value, lastInk + 1));
                start = i;
            }
            lastInk = i;
        }
        if (start is not null)
            runs.Add((start.Value, lastInk + 1));
        return runs;
    }

    private static StickerArea? Trim(StickerPixels sheet, StickerArea area)
    {
        int left = int.MaxValue, top = int.MaxValue, right = -1, bottom = -1;
        for (var y = area.Top; y < area.Bottom; y++)
            for (var x = area.Left; x < area.Right; x++)
            {
                if (IsBackground(sheet.Data, sheet.At(x, y)))
                    continue;
                left = Math.Min(left, x);
                right = Math.Max(right, x);
                top = Math.Min(top, y);
                bottom = Math.Max(bottom, y);
            }
        return right < 0 ? null : new StickerArea(left, top, right - left + 1, bottom - top + 1);
    }

    // A piece much smaller than the rest is part of the sticker nearest it.
    private static List<StickerArea> JoinSmall(List<StickerArea> pieces)
    {
        if (pieces.Count < 2)
            return pieces;
        var sizes = pieces.Select(p => (long)p.Width * p.Height).OrderBy(s => s).ToList();
        var typical = sizes[sizes.Count / 2];
        var big = pieces.Where(p => (long)p.Width * p.Height * 6 >= typical).ToList();
        foreach (var small in pieces.Where(p => (long)p.Width * p.Height * 6 < typical))
        {
            var nearest = big.MinBy(b => Distance(b, small));
            var i = big.IndexOf(nearest);
            big[i] = nearest.Join(small);
        }
        return big;
    }

    private static double Distance(StickerArea a, StickerArea b)
    {
        var dx = Math.Max(0, Math.Max(a.Left - b.Right, b.Left - a.Right));
        var dy = Math.Max(0, Math.Max(a.Top - b.Bottom, b.Top - a.Bottom));
        return Math.Sqrt((double)dx * dx + (double)dy * dy);
    }

    /// <summary>
    /// The picture with its white surround made clear: white reachable from the edge without crossing the drawing.
    /// The soft edge where the drawing meets the white fades out rather than leaving a pale rim.
    /// </summary>
    public static StickerPixels ClearBackground(StickerPixels picture, int margin = 4)
    {
        var width = picture.Width + margin * 2;
        var height = picture.Height + margin * 2;
        var data = new byte[width * height * 4];
        for (var i = 0; i < data.Length; i += 4)
            data[i] = data[i + 1] = data[i + 2] = data[i + 3] = 255;
        for (var y = 0; y < picture.Height; y++)
            Array.Copy(picture.Data, picture.At(0, y), data, ((y + margin) * width + margin) * 4, picture.Width * 4);
        var result = new StickerPixels(width, height, data);

        var cleared = new bool[width * height];
        var queue = new Queue<int>();
        void Visit(int x, int y)
        {
            var p = y * width + x;
            if (cleared[p] || !IsBackground(data, p * 4))
                return;
            cleared[p] = true;
            queue.Enqueue(p);
        }
        for (var x = 0; x < width; x++)
        {
            Visit(x, 0);
            Visit(x, height - 1);
        }
        for (var y = 0; y < height; y++)
        {
            Visit(0, y);
            Visit(width - 1, y);
        }
        while (queue.TryDequeue(out var p))
        {
            var (x, y) = (p % width, p / width);
            if (x > 0) Visit(x - 1, y);
            if (x < width - 1) Visit(x + 1, y);
            if (y > 0) Visit(x, y - 1);
            if (y < height - 1) Visit(x, y + 1);
        }
        for (var p = 0; p < cleared.Length; p++)
        {
            var i = p * 4;
            if (cleared[p])
            {
                data[i] = data[i + 1] = data[i + 2] = data[i + 3] = 0;
                continue;
            }
            // Next to the cleared white: the paler it is, the more see-through, so no light rim shows on a dark chat.
            var (x, y) = (p % width, p / width);
            var edge = (x > 0 && cleared[p - 1]) || (x < width - 1 && cleared[p + 1]) || (y > 0 && cleared[p - width]) || (y < height - 1 && cleared[p + width]);
            if (!edge)
                continue;
            var darkest = Math.Min(data[i], Math.Min(data[i + 1], data[i + 2]));
            data[i + 3] = (byte)Math.Min(data[i + 3], Math.Clamp((255 - darkest) * 4, 0, 255));
        }
        return result;
    }
}
