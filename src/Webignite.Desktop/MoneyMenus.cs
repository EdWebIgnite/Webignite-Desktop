using Webignite.Core.Documents;
using Webignite.Core.Finance;
using Webignite.Core.People;

namespace Webignite.Desktop;

/// <summary>
/// What Money's rows and the card spends share on their right-click menus: moving a spend to the other company (as
/// the Cards tab's Move it does), with Undo, and finding its mail.
/// </summary>
public static class MoneyMenus
{
    /// <summary>"Move to Northfield Homes Ltd" for each other company, once there are two; nothing otherwise.</summary>
    public static IEnumerable<MenuLine> MoveLines(AppServices services, MoneyEntry entry, Action refresh) =>
        WhoFor.MoveTargets(services.Settings.Companies, entry.CompanyId)
            .Select(company => new MenuLine($"Move to {company.Name}", () => Move(services, entry, company.Id, refresh)));

    /// <summary>Puts a spend or payment on another company, on the entry as stored now; Undo puts it back.</summary>
    public static void Move(AppServices services, MoneyEntry entry, string companyId, Action refresh)
    {
        var before = services.Store.ListEntries(entry.Date, entry.Date).FirstOrDefault(e => e.Id == entry.Id) ?? entry;
        services.Store.SaveEntry(before with { CompanyId = companyId });
        refresh();
        services.OfferUndo($"Moved {before.Party ?? Money.Show(before.Amount)} to {WhoFor.Of(services.Settings.Companies, companyId)?.Name}", () =>
        {
            if (services.Store.ListEntries(before.Date, before.Date).FirstOrDefault(e => e.Id == before.Id) is { } now)
                services.Store.SaveEntry(now with { CompanyId = before.CompanyId });
            refresh();
        });
    }

    /// <summary>Find it in Mail: Mail searched for who was paid, when there is a name to search for.</summary>
    public static MenuLine? FindMail(AppServices services, string? party, string header = "Find it in Mail") =>
        string.IsNullOrWhiteSpace(party) ? null : new MenuLine(header, () => services.Go.MailSearch(party.Trim()));
}
