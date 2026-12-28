using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;

namespace Webignite.Core.Finance;

/// <summary>
/// A shop the person names ("Pret A Manger") and the other ways banks and receipts write it ("PRET A MANGER",
/// "PRET*A*MANGER", "pret.co.uk"). The name always counts as one of its spellings.
/// </summary>
public sealed record Shop(string Name)
{
    public IReadOnlyList<string> Spellings { get; init; } = [];
}

/// <summary>The shops named so far. Kept in the setting <c>shops</c>, shared with the other PC.</summary>
public sealed record ShopSettings
{
    public IReadOnlyList<Shop> Shops { get; init; } = [];
}

/// <summary>Raw descriptions that look like one shop and aren't covered by a shop yet, with a name to group them under.</summary>
public sealed record ShopIdea(string Name, IReadOnlyList<string> Spellings);

/// <summary>
/// Shop names with several spellings, so a card spend whose bank text is "PRET*A*MANGER LDN" counts as the same shop
/// as earlier spends named "Pret A Manger", for category suggestions, receipt matching and the other company check.
/// <para>
/// Both sides are normalised first: upper case, anything that isn't a letter or digit becomes a space, spaces
/// squeezed. A spelling matches a description when the description contains it as whole words ("PRET A MANGER" is in
/// "PRET A MANGER 123 LONDON" but "TP" is not in "TPX"). A <c>*</c> in a spelling stands for anything, so "PRET*A*MANGER"
/// also matches "PRETAMANGER" and "PRET A MANGER", and "TESCO*" matches "TESCOSTORES". A spelling like "pret.co.uk" is a
/// domain: it matches a description that has it, and a receipt mailed from that domain or under it. When more than
/// one shop matches, the longest spelling wins (letters and digits counted), then one at the start of the description.
/// </para>
/// <para>
/// When no shop matches, the cheap fallback compares the text before its first digit ("PRET A MANGER 123 LONDON" is
/// "PRET A MANGER"), so store numbers and the town after them don't split one shop into many.
/// </para>
/// </summary>
public static partial class Shops
{
    /// <summary>The setting the shops are kept in.</summary>
    public const string SettingName = "shops";

    /// <summary>Upper case, letters and digits only, one space between words. With <paramref name="keepStars"/> a <c>*</c> stays as a word of its own.</summary>
    public static string Normalise(string? text, bool keepStars = false)
    {
        if (string.IsNullOrWhiteSpace(text))
            return "";
        var built = new StringBuilder(text.Length);
        var space = false;
        foreach (var ch in text)
        {
            if (char.IsLetterOrDigit(ch) || (keepStars && ch == '*'))
            {
                if (space && built.Length > 0)
                    built.Append(' ');
                space = false;
                if (ch == '*')
                {
                    if (built.Length > 0 && built[^1] != ' ' && built[^1] != '*')
                        built.Append(' ');
                    built.Append('*');
                    space = true;
                }
                else
                    built.Append(char.ToUpperInvariant(ch));
            }
            else
                space = true;
        }
        return built.ToString().Trim();
    }

    /// <summary>Letters and digits only, lower case: "Pret A Manger" and "PRET-A-MANGER" are both "pretamanger".</summary>
    public static string Squash(string? text) => text is null ? "" : new([.. text.ToLowerInvariant().Where(char.IsLetterOrDigit)]);

    /// <summary>
    /// The fallback: the normalised text before its first digit, "PRET A MANGER 123 LONDON" as "PRET A MANGER". When
    /// that leaves under two letters ("3 MOBILE"), the whole text with its digits left out.
    /// </summary>
    public static string Clean(string? description)
    {
        var text = Normalise(description);
        var digit = text.IndexOfAnyInRange('0', '9');
        var before = digit < 0 ? text : text[..digit].Trim();
        if (before.Count(char.IsLetter) >= 2)
            return before;
        return Normalise(new string([.. text.Where(c => !char.IsDigit(c))]));
    }

    /// <summary>Whether a spelling is a web domain, "pret.co.uk" or "travisperkins.co.uk".</summary>
    public static bool IsDomain(string? spelling) =>
        spelling is not null && DomainPattern().IsMatch(spelling.Trim());

    /// <summary>The name and every spelling of a shop, the name first, each once.</summary>
    public static IReadOnlyList<string> SpellingsOf(Shop shop) =>
        [.. new[] { shop.Name }.Concat(shop.Spellings).Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim()).Distinct(StringComparer.OrdinalIgnoreCase)];

    /// <summary>Whether a description has the spelling in it, as whole words, <c>*</c> standing for anything.</summary>
    public static bool Matches(string? description, string spelling) =>
        Pattern(spelling) is { } pattern && pattern.Regex.IsMatch(Normalise(description));

    /// <summary>The shop a bank or receipt description is, or null: the longest matching spelling wins.</summary>
    public static Shop? Find(string? description, ShopSettings? shops)
    {
        if (shops is null || shops.Shops.Count == 0 || string.IsNullOrWhiteSpace(description))
            return null;
        var text = Normalise(description);
        Shop? best = null;
        var bestLength = 0;
        var bestAtStart = false;
        foreach (var (shop, pattern) in Compiled(shops))
        {
            if (pattern.Regex.Match(text) is not { Success: true } found)
                continue;
            var atStart = found.Index == 0;
            if (pattern.Length > bestLength || (pattern.Length == bestLength && atStart && !bestAtStart))
            {
                best = shop;
                bestLength = pattern.Length;
                bestAtStart = atStart;
            }
        }
        return best;
    }

    /// <summary>The name the person gave the shop a description is, or null when it isn't one of theirs.</summary>
    public static string? NameFor(string? description, ShopSettings? shops) => Find(description, shops)?.Name;

    /// <summary>
    /// What a spend's shop is compared by: the given name squashed when it is one of the person's shops, else the
    /// fallback (<see cref="Clean"/>) squashed. Two spends are at the same shop when their keys are equal.
    /// </summary>
    public static string Key(string? party, ShopSettings? shops = null)
    {
        if (string.IsNullOrWhiteSpace(party))
            return "";
        if (Find(party, shops) is { } shop)
            return Squash(shop.Name);
        var clean = Squash(Clean(party));
        return clean.Length >= 2 ? clean : Squash(party);
    }

    /// <summary>What to show for a spend's shop: the given name when it is one of the person's shops, else the text as it came.</summary>
    public static string Show(string? party, ShopSettings? shops) =>
        NameFor(party, shops) ?? party?.Trim() ?? "";

    /// <summary>
    /// The bank's own text, for a tooltip or second line, when something else is shown: the shop's name, or a name a
    /// bank rule gave the spend at import (<paramref name="original"/> is the statement's text kept then,
    /// <see cref="MoneyEntry.Original"/>); else null.
    /// </summary>
    public static string? Raw(string? party, ShopSettings? shops, string? original = null)
    {
        var bank = MoneyEntry.OriginalOr(original, party)?.Trim();
        return string.IsNullOrEmpty(bank) || string.Equals(Show(party, shops), bank, StringComparison.OrdinalIgnoreCase) ? null : bank;
    }

    /// <summary>The bank's own text of a spend (its kept original, else its party), when the shop's name or another name is shown.</summary>
    public static string? Raw(MoneyEntry entry, ShopSettings? shops) => Raw(entry.Party, shops, entry.Original);

    /// <summary>
    /// One line with both, where there is room for one: "Pret A Manger · PRET A MANGER 123 LONDON" for a named shop
    /// (or a spend renamed at import, with the statement's text kept), else the text as it came; null for no text.
    /// </summary>
    public static string? Both(string? party, ShopSettings? shops, string? original = null)
    {
        var shown = Show(party, shops);
        if (shown.Length == 0)
            return string.IsNullOrWhiteSpace(original) ? null : original.Trim();
        return Raw(party, shops, original) is { } raw ? shown + " · " + raw : shown;
    }

    /// <summary>One line with the spend's shop and its bank text.</summary>
    public static string? Both(MoneyEntry entry, ShopSettings? shops) => Both(entry.Party, shops, entry.Original);

    /// <summary>Whether a search finds the spend: every word typed is in the shop's name, the stored name or the bank's own text.</summary>
    public static bool Finds(string query, string? party, ShopSettings? shops, string? original = null)
    {
        var words = Normalise(query).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var text = " " + Normalise(NameFor(party, shops) + " " + party + " " + original);
        return words.Length > 0 && words.All(w => text.Contains(" " + w, StringComparison.Ordinal));
    }

    /// <summary>
    /// The spelling to keep from a bank's text: the text before its first digit, upper case, as the bank wrote it
    /// ("PRET*A*MANGER LDN" stays so, its stars matching anything; "PRET A MANGER 123 LONDON" is "PRET A MANGER").
    /// </summary>
    public static string SpellingFrom(string raw)
    {
        var text = raw.Trim();
        var digit = text.IndexOfAnyInRange('0', '9');
        var before = digit < 0 ? text : text[..digit];
        if (before.Count(char.IsLetter) < 2)
            before = text;
        return before.Trim().TrimEnd('-', ',', '.', '/', '#', ':', ' ').ToUpperInvariant();
    }

    /// <summary>A name to offer for a new shop from a bank's text: "PRET A MANGER 123 LONDON" as "Pret A Manger".</summary>
    public static string NameFrom(string raw)
    {
        var clean = Clean(raw);
        return clean.Length == 0 ? raw.Trim() : CultureInfo.InvariantCulture.TextInfo.ToTitleCase(clean.ToLowerInvariant());
    }

    /// <summary>The shop with this name (any case), or null.</summary>
    public static Shop? Named(ShopSettings shops, string name) =>
        shops.Shops.FirstOrDefault(s => string.Equals(s.Name.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The shops with these spellings added under the name: to the shop of that name when there is one, else a new
    /// shop. A spelling that is the name itself, or one the shop has already (any case), isn't added twice.
    /// </summary>
    public static ShopSettings Add(ShopSettings shops, string name, IEnumerable<string> spellings)
    {
        name = name.Trim();
        if (name.Length == 0)
            return shops;
        var shop = Named(shops, name) ?? new Shop(name);
        var list = shop.Spellings.ToList();
        foreach (var spelling in spellings.Select(s => s.Trim()).Where(s => Pattern(s) is not null))
            if (!list.Contains(spelling, StringComparer.OrdinalIgnoreCase) && !string.Equals(spelling, shop.Name, StringComparison.OrdinalIgnoreCase))
                list.Add(spelling);
        var changed = shop with { Spellings = list };
        return Named(shops, name) is null
            ? shops with { Shops = [.. shops.Shops, changed] }
            : shops with { Shops = [.. shops.Shops.Select(s => ReferenceEquals(s, shop) ? changed : s)] };
    }

    /// <summary>The shops with one spelling taken off a shop.</summary>
    public static ShopSettings RemoveSpelling(ShopSettings shops, string name, string spelling) =>
        shops with
        {
            Shops = [.. shops.Shops.Select(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase)
                ? s with { Spellings = [.. s.Spellings.Where(x => !string.Equals(x, spelling, StringComparison.OrdinalIgnoreCase))] }
                : s)],
        };

    /// <summary>The shops without the one of this name.</summary>
    public static ShopSettings Remove(ShopSettings shops, string name) =>
        shops with { Shops = [.. shops.Shops.Where(s => !string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase))] };

    /// <summary>
    /// The shops with one change taken back, for Undo: what went from <paramref name="before"/> to
    /// <paramref name="after"/> goes the other way on the shops as they are <paramref name="now"/>, so a shop or
    /// spelling added since (on the other PC, say) stays.
    /// </summary>
    public static ShopSettings TakeBack(ShopSettings now, ShopSettings before, ShopSettings after)
    {
        var same = StringComparer.OrdinalIgnoreCase;
        var shops = now.Shops.ToList();
        foreach (var name in before.Shops.Concat(after.Shops).Select(s => s.Name).Distinct(same))
        {
            var was = Named(before, name);
            var made = Named(after, name);
            IReadOnlyList<string> had = was?.Spellings ?? [], got = made?.Spellings ?? [];
            if (was is not null && made is not null && had.SequenceEqual(got, StringComparer.Ordinal))
                continue;
            var at = shops.FindIndex(s => same.Equals(s.Name, name));
            IReadOnlyList<string> has = at < 0 ? [] : shops[at].Spellings;
            // Those it had before, in their old order, then what was added since.
            List<string> spellings = [.. had.Where(s => has.Contains(s, same) || !got.Contains(s, same)), .. has.Where(s => !had.Contains(s, same) && !got.Contains(s, same))];
            if (at >= 0 && was is null && spellings.Count == 0)
                shops.RemoveAt(at);
            else if (at >= 0)
                shops[at] = shops[at] with { Spellings = spellings };
            else if (was is not null)
                shops.Insert(Math.Min(before.Shops.ToList().IndexOf(was), shops.Count), was with { Spellings = made is null ? had : spellings });
        }
        return now with { Shops = shops };
    }

    /// <summary>How many of these spends are at the shop (by its spellings, so not those another shop's longer spelling takes).</summary>
    public static int Count(Shop shop, ShopSettings shops, IEnumerable<MoneyEntry> spends) =>
        spends.Count(e => e.Kind == EntryKind.Expense && Find(e.Party, shops) is { } found && string.Equals(found.Name, shop.Name, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Raw descriptions that look like one shop and aren't covered by any shop: the same text before its first digit,
    /// or one's text has the other's in it as whole words (four letters at least). Each idea has two descriptions or
    /// more, the most spends first, named from the shortest text.
    /// </summary>
    public static IReadOnlyList<ShopIdea> Alike(IEnumerable<string?> descriptions, ShopSettings shops, int most = 8)
    {
        var counts = descriptions.Where(d => !string.IsNullOrWhiteSpace(d) && Find(d, shops) is null)
            .GroupBy(d => d!.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g => (Raw: g.First()!.Trim(), Clean: Clean(g.Key), Count: g.Count()))
            .Where(d => d.Clean.Count(char.IsLetter) >= 2)
            .ToList();
        // Joined one to another, so "PRET A MANGER", "PRET A MANGER LDN" and "PRET A MANGER 12" end up together.
        var group = Enumerable.Range(0, counts.Count).ToArray();
        int Root(int i) => group[i] == i ? i : group[i] = Root(group[i]);
        for (var i = 0; i < counts.Count; i++)
            for (var j = i + 1; j < counts.Count; j++)
                if (Alike(counts[i].Clean, counts[j].Clean))
                    group[Root(j)] = Root(i);
        return [.. Enumerable.Range(0, counts.Count).GroupBy(Root).Where(g => g.Count() > 1)
            .Select(g => g.Select(i => counts[i]).ToList())
            .OrderByDescending(g => g.Sum(d => d.Count)).ThenBy(g => g.Min(d => d.Clean.Length))
            .Take(most)
            .Select(g =>
            {
                var shortest = g.OrderBy(d => d.Clean.Length).ThenBy(d => d.Clean, StringComparer.Ordinal).First();
                return new ShopIdea(CultureInfo.InvariantCulture.TextInfo.ToTitleCase(shortest.Clean.ToLowerInvariant()),
                    [.. g.OrderByDescending(d => d.Count).ThenBy(d => d.Raw, StringComparer.Ordinal).Select(d => d.Raw)]);
            })];
    }

    private static bool Alike(string a, string b)
    {
        if (a == b)
            return true;
        var (shorter, longer) = a.Length <= b.Length ? (a, b) : (b, a);
        return shorter.Count(char.IsLetter) >= 4 && (" " + longer + " ").Contains(" " + shorter + " ", StringComparison.Ordinal);
    }

    // A spelling as a pattern over normalised text, with how many letters and digits it has; null when under two.
    private sealed record SpellingPattern(Regex Regex, int Length);

    private static SpellingPattern? Pattern(string? spelling)
    {
        var text = Normalise(spelling, keepStars: true);
        var length = text.Count(char.IsLetterOrDigit);
        if (length < 2)
            return null;
        var pieces = text.Split('*');
        var built = new StringBuilder();
        if (!text.StartsWith('*'))
            built.Append(@"(?<![\p{L}\p{N}])");
        var first = true;
        foreach (var piece in pieces)
        {
            var words = piece.Trim();
            if (!first)
                built.Append(".*?");
            first = false;
            if (words.Length > 0)
                built.Append(Regex.Escape(words).Replace(@"\ ", " ", StringComparison.Ordinal));
        }
        if (!text.EndsWith('*'))
            built.Append(@"(?![\p{L}\p{N}])");
        return new SpellingPattern(new Regex(built.ToString(), RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(200)), length);
    }

    // Each shop's spellings made into patterns once per list of shops, as the same list is asked about for every spend.
    private static readonly ConditionalWeakTable<ShopSettings, List<(Shop Shop, SpellingPattern Pattern)>> Made = new();

    private static List<(Shop Shop, SpellingPattern Pattern)> Compiled(ShopSettings shops) =>
        Made.GetValue(shops, s => [.. s.Shops.SelectMany(shop => SpellingsOf(shop).Select(Pattern).OfType<SpellingPattern>().Select(p => (shop, p)))]);

    [GeneratedRegex(@"^(?:[a-z0-9](?:[a-z0-9-]*[a-z0-9])?\.)+[a-z]{2,}$", RegexOptions.IgnoreCase)]
    private static partial Regex DomainPattern();
}
