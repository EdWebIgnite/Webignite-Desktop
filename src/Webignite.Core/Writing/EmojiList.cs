using System.Reflection;

namespace Webignite.Core.Writing;

/// <summary>One emoji: the group it's in, the emoji itself, its name, and other words it can be found by.</summary>
public sealed record EmojiEntry(int Group, string Text, string Name, string Words);

/// <summary>A group of emoji as the picker shows them, with the emoji on its tab.</summary>
public sealed record EmojiGroup(int Id, string Name, string Tab);

/// <summary>
/// The standard emoji, in groups as phones show them (faces first), each with its name and the words it can be found
/// by (from the Unicode emoji list, leaving out ones too new for Windows 10 to draw). Read from Emoji.txt the first
/// time it's asked for.
/// </summary>
public static class EmojiList
{
    public static IReadOnlyList<EmojiGroup> Groups { get; } =
    [
        new(0, "Smileys", "😀"), new(1, "People", "👋"), new(3, "Animals and nature", "🐻"), new(4, "Food and drink", "🍔"),
        new(5, "Travel and places", "🚗"), new(6, "Activities", "⚽"), new(7, "Objects", "💡"), new(8, "Symbols", "❤️"), new(9, "Flags", "🏁"),
    ];

    private static readonly Lazy<List<EmojiEntry>> Loaded = new(Load);

    public static IReadOnlyList<EmojiEntry> All => Loaded.Value;

    private static List<EmojiEntry> Load()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Webignite.Core.Writing.Emoji.txt");
        if (stream is null)
            return [];
        using var reader = new StreamReader(stream);
        var list = new List<EmojiEntry>();
        while (reader.ReadLine() is { } line)
        {
            var parts = line.Split('\t');
            if (!line.StartsWith('#') && parts.Length >= 3 && int.TryParse(parts[0], System.Globalization.CultureInfo.InvariantCulture, out var group))
                list.Add(new EmojiEntry(group, parts[1], parts[2], parts.Length > 3 ? parts[3] : ""));
        }
        return list;
    }

    public static IReadOnlyList<EmojiEntry> InGroup(int group) => [.. All.Where(e => e.Group == group)];

    /// <summary>
    /// The emoji whose name or words start with each word typed ("thumb up" finds thumbs up), names first, at most
    /// <paramref name="most"/>.
    /// </summary>
    public static IReadOnlyList<EmojiEntry> Find(string typed, int most = 160)
    {
        var words = typed.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (words.Length == 0)
            return [];
        static bool Starts(string text, string word) =>
            text.Split([' ', ':', '-', ','], StringSplitOptions.RemoveEmptyEntries).Any(w => w.StartsWith(word, StringComparison.OrdinalIgnoreCase));
        return
        [
            .. All.Select(e => (e, name: words.All(w => Starts(e.Name, w)), any: words.All(w => Starts(e.Name, w) || Starts(e.Words, w))))
                .Where(x => x.any)
                .OrderBy(x => x.name ? 0 : 1)
                .Take(most)
                .Select(x => x.e),
        ];
    }

    /// <summary>The emoji used lately after one more is used: it goes first, and only the newest few are kept.</summary>
    public static IReadOnlyList<string> Used(IReadOnlyList<string>? recent, string emoji, int keep = 24) =>
        [emoji, .. (recent ?? []).Where(e => e != emoji).Take(keep - 1)];

    /// <summary>What shows under Lately before anything has been used: the everyday ones.</summary>
    public static IReadOnlyList<string> Starters { get; } = ["😂", "👍", "😊", "🙏", "😅", "🎉", "❤️", "🔥", "😎", "🤔", "👏", "😉"];
}
