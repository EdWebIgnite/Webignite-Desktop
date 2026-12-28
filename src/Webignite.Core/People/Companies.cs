using Webignite.Core.Projects;

namespace Webignite.Core.People;

/// <summary>
/// One of the companies the assistant works for. Tasks, quotes, invoices, bills and money entries belong to one, and
/// each company bills in its own way: its own Xero organisation, numbering, branding, sending mailbox, currency and
/// VAT (<see cref="Documents.CompanyBilling"/>). Anything left empty falls back to the app-wide setting.
/// </summary>
public sealed record Company(string Id, string Name, string Colour)
{
    /// <summary>The Xero organisation its quotes, invoices and bills go to; null for the one connected in Settings.</summary>
    public string? XeroTenantId { get; init; }
    public string? XeroTenantName { get; init; }

    /// <summary>The currency it bills in (a code from <see cref="Documents.Currencies"/>); null for the one in Settings.</summary>
    public string? Currency { get; init; }

    /// <summary>Whether it is VAT registered, so its quotes and invoices carry VAT at <see cref="VatRate"/>.</summary>
    public bool VatRegistered { get; init; }

    /// <summary>The day its VAT registration took effect; documents dated before it carry no VAT. Null for always.</summary>
    public DateOnly? VatFrom { get; init; }

    /// <summary>The VAT rate in percent: 15, South Africa's, unless changed.</summary>
    public decimal VatRate { get; init; } = 15m;

    /// <summary>Its VAT number, printed on its quotes and invoices.</summary>
    public string? VatNumber { get; init; }

    /// <summary>Xero's tax type for its sales when VAT registered, as its Xero organisation names it.</summary>
    public string XeroTaxType { get; init; } = "OUTPUT2";

    /// <summary>The start of its quote and invoice numbers, e.g. "MS-QU-"; null to use the usual QU- and INV-.</summary>
    public string? QuotePrefix { get; init; }
    public string? InvoicePrefix { get; init; }

    /// <summary>The mail account its quotes and invoices are sent from; null for the invoices mailbox in Settings.</summary>
    public string? MailboxId { get; init; }

    /// <summary>That mailbox's address, which finds it on the other PC, where the same mailbox has another id.</summary>
    public string? MailboxAddress { get; init; }

    /// <summary>The company's own mailbox among the ones on this PC; null when it has none or it isn't here.</summary>
    public Mail.MailAccount? MailboxAmong(IReadOnlyList<Mail.MailAccount> accounts) =>
        MailboxId is null ? null
            : accounts.FirstOrDefault(a => a.Id == MailboxId)
                ?? accounts.FirstOrDefault(a => MailboxAddress is not null && string.Equals(a.Address, MailboxAddress, StringComparison.OrdinalIgnoreCase));

    /// <summary>Its accountant, who the month-end pack goes to (a draft, never sent by itself).</summary>
    public string? AccountantName { get; init; }
    public string? AccountantEmail { get; init; }

    /// <summary>
    /// Its own folder as earlier versions kept it, shared with the other PC. A folder picked now is kept on its own PC
    /// (<c>AppSettings.FolderOf</c>); this one counts only where it exists.
    /// </summary>
    public string? Folder { get; init; }
}

public sealed record CompanySettings
{
    public IReadOnlyList<Company> Companies { get; init; } = [];
}

/// <summary>
/// The people and companies on tasks: their names and colours, what a filter keeps, and the choices offered.
/// </summary>
public static class WhoFor
{
    /// <summary>The colours offered for a person or company: the mail category colours, which are the person's own pick.</summary>
    public static readonly IReadOnlyList<string> Colours = ["blue", "green", "purple", "orange", "pink", "teal", "indigo", "yellow", "brown", "grey"];

    public static string NewId(string name)
    {
        var key = new string([.. name.ToLowerInvariant().Where(char.IsLetterOrDigit)]);
        return key.Length > 0 ? key : "id" + Guid.NewGuid().ToString("N")[..6];
    }

    /// <summary>An id not used yet: "sam", then "sam2".</summary>
    public static string FreeId(string name, IEnumerable<string> taken)
    {
        var used = new HashSet<string>(taken, StringComparer.Ordinal);
        var id = NewId(name);
        var free = id;
        for (var n = 2; used.Contains(free); n++)
            free = id + n;
        return free;
    }

    /// <summary>The next colour not yet used, going round when all are.</summary>
    public static string NextColour(IEnumerable<string> used)
    {
        var taken = used.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return Colours.FirstOrDefault(c => !taken.Contains(c)) ?? Colours[taken.Count % Colours.Count];
    }

    /// <summary>
    /// Whether a task passes the For and Company filters: null lets everything through; <see cref="Nobody"/> keeps
    /// only those with none.
    /// </summary>
    public static bool Passes(string? taskFor, string? taskCompany, string? filterFor, string? filterCompany) =>
        Pass(taskFor, filterFor) && Pass(taskCompany, filterCompany);

    /// <summary>The filter value for "for nobody" or "no company".</summary>
    public const string Nobody = "";

    private static bool Pass(string? value, string? filter) =>
        filter is null || (filter == Nobody ? value is null : value == filter);

    public static Principal? Person(TeamSettings team, string? id) => id is null ? null : team.People.FirstOrDefault(p => p.Id == id);

    /// <summary>
    /// The companies something on <paramref name="current"/> could be moved to: every other one, once there are two or
    /// more; none while there is only one company or none.
    /// </summary>
    public static IReadOnlyList<Company> MoveTargets(CompanySettings companies, string? current) =>
        companies.Companies.Count < 2 ? [] : [.. companies.Companies.Where(c => c.Id != current)];

    public static Company? Of(CompanySettings companies, string? id) => id is null ? null : companies.Companies.FirstOrDefault(c => c.Id == id);
}
