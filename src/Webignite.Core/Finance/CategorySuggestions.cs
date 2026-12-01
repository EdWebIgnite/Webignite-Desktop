namespace Webignite.Core.Finance;

/// <summary>A category for a spend, from earlier spends at the same shop: which, how often, whether sure, and why in plain words.</summary>
public sealed record CategorySuggestion(string Category, bool Sure, int Times, int Of, string Why);

/// <summary>
/// Categories for card spends from the shop's past: a spend with no category, or Other (what a card statement brings
/// in when nothing was learned), takes the category its shop has had before. Shops are matched by <see cref="Shops.Key"/>:
/// every spelling of a shop the person named counts as that shop, else the text before its first digit. Sure, to be set straight away with Undo, when the shop has had at least
/// two spends with a category and every one of them was the same, and it isn't Personal (which puts the spend on the
/// personal sheet to be paid back, so a person decides). Otherwise the most usual category is suggested, to be chosen
/// with Use this; a tie between two suggests nothing.
/// </summary>
public static class CategorySuggestions
{
    /// <summary>What a statement line with no learned category comes in as.</summary>
    public const string Other = "Other";

    /// <summary>How many of the shop's spends are needed, all agreeing, for a suggestion to be set by itself.</summary>
    public const int SureAfter = 2;

    /// <summary>Whether a spend still wants a category: none, or Other.</summary>
    public static bool Needs(MoneyEntry entry) =>
        entry.Kind == EntryKind.Expense && (string.IsNullOrWhiteSpace(entry.Category) || entry.Category.Trim().Equals(Other, StringComparison.OrdinalIgnoreCase));

    /// <summary>The category the shop's earlier spends suggest, or null when there are none or two are tied.</summary>
    public static CategorySuggestion? Suggest(MoneyEntry spend, IEnumerable<MoneyEntry> history, ShopSettings? shops = null)
    {
        if (string.IsNullOrWhiteSpace(spend.Party) || Shops.Key(spend.Party, shops) is not { Length: >= 2 } shop)
            return null;
        var past = history.Where(e => e.Id != spend.Id && e.Kind == EntryKind.Expense && e.Party is not null && !Needs(e) && Shops.Key(e.Party, shops) == shop).ToList();
        if (past.Count == 0)
            return null;
        var groups = past.GroupBy(e => e.Category!.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g => (Name: g.OrderByDescending(e => e.Date).First().Category!.Trim(), Count: g.Count(), Latest: g.Max(e => e.Date)))
            .OrderByDescending(g => g.Count).ThenByDescending(g => g.Latest).ToList();
        var top = groups[0];
        if (groups.Count > 1 && groups[1].Count == top.Count)
            return null;
        var sure = top.Count >= SureAfter && groups.Count == 1 && !top.Name.Equals(Cards.Personal, StringComparison.OrdinalIgnoreCase);
        var name = Shops.Show(spend.Party, shops);
        var why = past.Count == 1
            ? $"{name} was {top.Name} last time"
            : $"{name} has been {top.Name} {top.Count} of {past.Count} times";
        return new CategorySuggestion(top.Name, sure, top.Count, past.Count, why);
    }
}
