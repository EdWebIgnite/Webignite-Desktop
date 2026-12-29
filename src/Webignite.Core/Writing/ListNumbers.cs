namespace Webignite.Core.Writing;

/// <summary>
/// The number each point of a numbered list has, counted the same way in the editor, in the mail as sent and in its plain
/// text: a point further in doesn't break the count, anything that isn't a list does. Give it every block in turn.
/// </summary>
public sealed class ListNumbers
{
    private readonly Dictionary<int, int> counts = [];

    /// <summary>The number of this block, or null when it isn't a point in a numbered list.</summary>
    public int? Next(Block block)
    {
        if (block is not TextBlock { List: not ListKind.None } point)
        {
            counts.Clear();
            return null;
        }
        foreach (var deeper in counts.Keys.Where(k => k > point.Indent).ToList())
            counts.Remove(deeper);
        if (point.List == ListKind.Number)
            return counts[point.Indent] = counts.GetValueOrDefault(point.Indent) + 1;
        counts.Remove(point.Indent);
        return null;
    }
}
