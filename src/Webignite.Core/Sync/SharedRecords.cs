using Webignite.Core.Clients;
using Webignite.Core.Documents;

namespace Webignite.Core.Sync;

/// <summary>
/// A quote, invoice, client or contact as it travels between the PCs: the record, when it was last changed, and when
/// it was deleted (then the record itself is left out). These don't carry stamps field by field as projects do, so
/// the later copy wins, with the care below so nothing that happened is lost.
/// </summary>
public sealed record Shared<T>(T? Value, DateTimeOffset Updated, DateTimeOffset? Deleted = null) where T : class;

public static class SharedMerge
{
    /// <summary>
    /// Two copies of the same record made into one. A deletion stands unless the other copy was changed after it;
    /// two live copies are combined by <paramref name="both"/>, which gets the older one first.
    /// </summary>
    public static Shared<T> Merge<T>(Shared<T> local, Shared<T> remote, Func<T, T, T> both) where T : class
    {
        var updated = local.Updated > remote.Updated ? local.Updated : remote.Updated;
        return (local, remote) switch
        {
            ({ Deleted: { } l }, { Deleted: { } r }) => new Shared<T>(null, updated, l > r ? l : r),
            ({ Deleted: { } l }, { Value: not null }) => remote.Updated > l ? remote : local,
            ({ Value: not null }, { Deleted: { } r }) => local.Updated > r ? local : remote,
            ({ Value: { } l }, { Value: { } r }) => new Shared<T>(remote.Updated > local.Updated ? both(l, r) : both(r, l), updated),
            _ => remote.Updated > local.Updated ? remote : local,
        };
    }

    /// <summary>
    /// A client: the copy changed later, except for what belongs to this PC: the folder picked by hand and the files
    /// linked where they live, which are paths on this PC.
    /// </summary>
    public static Client Client(Client local, Client older, Client newer) =>
        newer with { Folder = local.Folder, Files = local.Files };

    /// <summary>A contact: the copy changed later.</summary>
    public static Person Contact(Person older, Person newer) => newer;

    /// <summary>
    /// A quote or invoice: the copy changed later, but what happened to it is never undone by an older copy. Once
    /// approved, emailed, chased, settled or taken off To approve on either PC it stays so; the link to Xero keeps
    /// whichever copy got furthest with Xero; credit notes and attachments made on either PC are all kept, and so are
    /// payments recorded on either PC against one made final in Webignite. When <paramref name="combined"/>, the newer
    /// copy already holds what each PC changed (<see cref="ThreeWay"/>), so a payment Xero took back isn't put back here.
    /// </summary>
    public static StoredDocument Document(StoredDocument older, StoredDocument newer, bool combined = false) => OwnInvoicing.Settle(newer with
    {
        // Made final on one of them while the other, not having heard yet, went on changing its draft: what was made
        // final has its number and may be with the client, so its lines and amounts stand. The later copy's are a draft's.
        Document = MadeFinalOnOneOnly(older, newer) && older.Own is not null ? older.Document : newer.Document,
        Delivery = new Delivery
        {
            Approved = Latest(older.Delivery.Approved, newer.Delivery.Approved),
            Emailed = Latest(older.Delivery.Emailed, newer.Delivery.Emailed),
            EmailedTo = (older.Delivery.Emailed ?? DateTimeOffset.MinValue) > (newer.Delivery.Emailed ?? DateTimeOffset.MinValue)
                ? older.Delivery.EmailedTo : newer.Delivery.EmailedTo ?? older.Delivery.EmailedTo,
            Chased = Latest(older.Delivery.Chased, newer.Delivery.Chased),
            ChaseCount = Math.Max(older.Delivery.ChaseCount, newer.Delivery.ChaseCount),
        },
        Settled = combined ? newer.Settled : newer.Settled ?? older.Settled,
        OffApprovals = combined ? newer.OffApprovals : newer.OffApprovals ?? older.OffApprovals,
        Xero = Link(older, newer),
        FromXero = newer.FromXero ?? older.FromXero,
        CreditNotes = [.. newer.CreditNotes.Concat(older.CreditNotes).DistinctBy(c => c.Id, StringComparer.OrdinalIgnoreCase)],
        // Made final in Webignite on either PC: it stays so, with its number, and payments recorded on either PC all kept.
        Status = (newer.Own ?? older.Own) is null ? newer.Status : DocumentStatus.Issued,
        Own = Own(older.Own, newer.Own),
        Attachments = [.. newer.Attachments.Concat(older.Attachments).DistinctBy(a => a.Name, StringComparer.OrdinalIgnoreCase)],
    });

    /// <summary>
    /// One copy was made final in Ignis and the other is still the draft. Such a pair is never put together field by
    /// field (<see cref="ThreeWay"/>), which would give the final one the draft's lines.
    /// </summary>
    public static bool MadeFinalOnOneOnly(StoredDocument one, StoredDocument other)
    {
        ArgumentNullException.ThrowIfNull(one);
        ArgumentNullException.ThrowIfNull(other);
        return (one.Own is null) != (other.Own is null);
    }

    private static OwnIssue? Own(OwnIssue? older, OwnIssue? newer) => (older, newer) switch
    {
        (null, _) => newer,
        (_, null) => older,
        // Payments and credit notes recorded on either PC are all kept, and a void on either stays. Made final on both
        // (each PC before the other's change came), the first number given stays.
        _ => (older.Issued < newer.Issued ? newer with { Number = older.Number, Issued = older.Issued } : newer) with
        {
            // One taken off on either PC is off on both.
            Payments = [.. OnePaidInXero(newer.Payments.Concat(older.Payments).DistinctBy(p => (p.Date, p.Amount, p.Recorded))
                .Where(p => !newer.TakenOff.Concat(older.TakenOff).Any(p.Is))).OrderBy(p => p.Date)],
            TakenOff = [.. newer.TakenOff.Concat(older.TakenOff).DistinctBy(p => (p.Date, p.Amount, p.Recorded))],
            Credits = [.. newer.Credits.Concat(older.Credits).DistinctBy(c => c.Number, StringComparer.OrdinalIgnoreCase).OrderBy(c => c.Date)],
            Voided = Latest(older.Voided, newer.Voided),
            // Void on either, it is owed nothing, so no discount that lapsed adds to it.
            DiscountLapsed = (older.Voided ?? newer.Voided) is not null ? null : newer.DiscountLapsed ?? older.DiscountLapsed,
        },
    };

    // Both PCs took the invoice over from Xero before they had synced: each recorded what had been paid there, which is
    // the same money. The bigger one stays, as the PC that asked Xero last may have seen more come in.
    private static IEnumerable<OwnPayment> OnePaidInXero(IEnumerable<OwnPayment> payments)
    {
        var all = payments.ToList();
        var stays = all.Where(p => p.Note == Xero.XeroSwitch.PaidInXero).OrderByDescending(p => p.Amount).ThenBy(p => p.Recorded).FirstOrDefault();
        return all.Where(p => p.Note != Xero.XeroSwitch.PaidInXero || p == stays);
    }

    private static DateTimeOffset? Latest(DateTimeOffset? a, DateTimeOffset? b) => a is null ? b : b is null ? a : a > b ? a : b;

    // Taken over from Xero on one PC only: that copy's link stands, as Xero was let go there, so the other's old link
    // doesn't tie it to Xero again.
    private static XeroLink Link(StoredDocument older, StoredDocument newer) => (older.FromXero, newer.FromXero) switch
    {
        (null, not null) => newer.Xero,
        (not null, null) => older.Xero,
        _ => Further(older.Xero, newer.Xero),
    };

    // The newer link to Xero, unless the older one got further (it has Xero's id and the newer one doesn't).
    private static XeroLink Further(XeroLink older, XeroLink newer) => newer.Id is null && older.Id is not null ? older : newer;
}
