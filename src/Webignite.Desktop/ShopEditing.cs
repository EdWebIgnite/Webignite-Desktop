using Webignite.Core.Finance;

namespace Webignite.Desktop;

/// <summary>
/// Changing the shops (<see cref="Shops"/>): the Settings section and the "This is the same shop as…" menu both save
/// through here, so each change has Undo and the week's Friday reconcile looks at its spends again with the shops as
/// they are now. Only the setting changes: the spends keep the bank's own text, and show it again once a shop or
/// spelling goes.
/// </summary>
public static class ShopEditing
{
    /// <summary>Saves the shops, offers Undo (which takes back this change only) and looks at the week again.</summary>
    public static void Save(AppServices services, ShopSettings changed, string what, Action? refresh = null)
    {
        var before = services.Settings.Shops;
        services.Settings.Shops = changed;
        Changed(services, refresh);
        services.OfferUndo(what, () =>
        {
            services.Settings.Shops = Shops.TakeBack(services.Settings.Shops, before, changed);
            Changed(services, refresh);
        });
    }

    /// <summary>"This is the same shop as Pret A Manger": the spend's text, up to its first number, as one more spelling.</summary>
    public static void SameAs(AppServices services, string raw, string shop, Action? refresh = null) =>
        Save(services, Shops.Add(services.Settings.Shops, shop, [Shops.SpellingFrom(raw)]), $"Counted {raw.Trim()} as {shop}", refresh);

    /// <summary>
    /// The right-click lines for a spend: "This is the same shop as…" with each shop, and New shop name… (which asks
    /// for the name through <paramref name="askName"/>, given the cleaned text to start from). None for a spend with no text.
    /// </summary>
    public static IEnumerable<MenuLine> MenuLines(AppServices services, string? raw, Action refresh, Func<string, Task<string?>>? askName)
    {
        if (string.IsNullOrWhiteSpace(raw))
            yield break;
        var shops = services.Settings.Shops;
        var current = Shops.NameFor(raw, shops);
        var items = shops.Shops.Where(s => !string.Equals(s.Name, current, StringComparison.OrdinalIgnoreCase))
            .OrderBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(s => new MenuLine(s.Name, () => SameAs(services, raw, s.Name, refresh))).ToList();
        if (askName is not null)
        {
            if (items.Count > 0)
                items.Add(MenuLine.Separator);
            items.Add(new MenuLine("New shop name…", () => NewShop(services, raw, refresh, askName).Forget("Naming a shop", tell: true))
            {
                Tip = "Give the shop a name; this spend's text becomes one of its spellings",
            });
        }
        yield return MenuLine.Sub("This is the same shop as…", items, "No shops named yet");
    }

    private static async Task NewShop(AppServices services, string raw, Action refresh, Func<string, Task<string?>> askName)
    {
        if (await askName(Shops.NameFrom(raw)) is { } name && name.Trim().Length > 0)
            SameAs(services, raw, name.Trim(), refresh);
    }

    private static void Changed(AppServices services, Action? refresh)
    {
        refresh?.Invoke();
        services.FridayReconcile.RematchAsync().Forget("Matching the week's spends to the shops again");
    }
}
