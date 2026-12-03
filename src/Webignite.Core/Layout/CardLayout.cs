namespace Webignite.Core.Layout;

/// <summary>
/// How the person laid out the cards on Overview and My day: which are folded to their heading, which are hidden,
/// and how tall any was dragged to (taller content scrolls inside it). Cards are known by a name such as
/// "overview.requests". Kept on this PC (setting <c>card-layout</c>).
/// </summary>
public sealed record CardLayout
{
    public IReadOnlyList<string> Folded { get; init; } = [];
    public IReadOnlyList<string> Hidden { get; init; } = [];
    public IReadOnlyDictionary<string, int> Heights { get; init; } = new Dictionary<string, int>();

    /// <summary>The least and most a card can be dragged to, in pixels.</summary>
    public const int MinHeight = 80;
    public const int MaxHeight = 2000;

    public bool IsFolded(string key) => Folded.Contains(key, StringComparer.Ordinal);
    public bool IsHidden(string key) => Hidden.Contains(key, StringComparer.Ordinal);
    public int? HeightOf(string key) => Heights.TryGetValue(key, out var height) ? height : null;

    public CardLayout Fold(string key, bool folded) => this with { Folded = Set(Folded, key, folded) };
    public CardLayout Hide(string key, bool hidden) => this with { Hidden = Set(Hidden, key, hidden) };

    /// <summary>A height dragged to, kept between the least and the most; null puts the card back to fit what is in it.</summary>
    public CardLayout Height(string key, int? height)
    {
        var heights = new Dictionary<string, int>(Heights, StringComparer.Ordinal);
        if (height is { } h)
            heights[key] = Math.Clamp(h, MinHeight, MaxHeight);
        else
            heights.Remove(key);
        return this with { Heights = heights };
    }

    private static IReadOnlyList<string> Set(IReadOnlyList<string> list, string key, bool on) =>
        on ? (list.Contains(key, StringComparer.Ordinal) ? list : [.. list, key]) : [.. list.Where(k => !string.Equals(k, key, StringComparison.Ordinal))];
}
