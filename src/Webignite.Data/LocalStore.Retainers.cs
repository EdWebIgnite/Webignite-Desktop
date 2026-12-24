using Webignite.Core.Renewals;
using Webignite.Core.Retainers;

namespace Webignite.Data;

/// <summary>Retainers and renewals (domains, hosting, licences). Everything but the id is encrypted.</summary>
public sealed partial class LocalStore
{
    private const string RetainerContext = "retainer:";
    private const string RenewalContext = "renewal:";

    /// <summary>Saves a retainer changed on this PC, stamped so the change wins when the PCs sync.</summary>
    public Retainer SaveRetainer(Retainer retainer)
    {
        MarkStillHere("retainer", retainer.Id);
        return Told(Put("retainers", RetainerContext, retainer.Id, retainer with { Changed = clock.GetUtcNow() }));
    }

    /// <summary>A retainer as it came from the other PC, keeping its time.</summary>
    public Retainer PutRetainerAsSynced(Retainer retainer) => Put("retainers", RetainerContext, retainer.Id, retainer);

    public Retainer? GetRetainer(string id) => Find<Retainer>("retainers", RetainerContext, id);

    /// <summary>Stops a retainer. Invoices it already drafted stay.</summary>
    public void DeleteRetainer(string id)
    {
        Remove("retainers", id);
        MarkGone("retainer", id);
    }

    public IReadOnlyList<Retainer> ListRetainers() =>
        ReadAll<Retainer>(RetainerContext, "SELECT id, payload FROM retainers")
            .OrderBy(r => r.ClientName, StringComparer.OrdinalIgnoreCase).ThenBy(r => r.Title, StringComparer.OrdinalIgnoreCase).ToList();

    public Renewal SaveRenewal(Renewal renewal) => Put("renewals", RenewalContext, renewal.Id, renewal);

    public void DeleteRenewal(string id) => Remove("renewals", id);

    /// <summary>All renewals, soonest first.</summary>
    public IReadOnlyList<Renewal> ListRenewals() =>
        ReadAll<Renewal>(RenewalContext, "SELECT id, payload FROM renewals")
            .OrderBy(r => r.RenewsOn).ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToList();
}
