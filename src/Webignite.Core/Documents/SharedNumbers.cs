using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Webignite.Core.Sync;

namespace Webignite.Core.Documents;

/// <summary>
/// Quote, invoice and credit note numbers given by the sync server, so the PCs and the phone in a workspace count in
/// one list each and never give out the same number. The PC works out the number it would give (its prefix, its
/// leading zeros and the lowest it may be, from the highest it knows of, Xero's included, or the start set in
/// Settings), and the server hands back the next free one in that list. Not signed in to sync, there is nobody to
/// clash with and the PC numbers on its own as before.
/// </summary>
public static class SharedNumbers
{
    /// <summary>What to ask the server: the locked list name, and how to write the number it hands back.</summary>
    public sealed record Ask(string List, string For, string Prefix, int Width, long AtLeast)
    {
        public NumberRequest Request => new(List, For, AtLeast);

        /// <summary>The number as shown: the prefix, then the value with its leading zeros (INV-0043).</summary>
        public string Write(long value) => Prefix + value.ToString(CultureInfo.InvariantCulture).PadLeft(Width, '0');
    }

    public const string Quotes = "quote";
    public const string Invoices = "invoice";
    public const string CreditNotes = "credit";

    public static string ListOf(DocumentKind kind) => kind == DocumentKind.Quote ? Quotes : Invoices;

    /// <summary>
    /// The ask for a document's number, from the number it would get here (<paramref name="next"/>, e.g. INV-0043).
    /// Each company's run is its own list, as on the PC. Null when that number doesn't end in digits.
    /// </summary>
    public static Ask? For(string list, string? companyId, string next, string documentId, byte[] workspaceKey)
    {
        var match = OwnInvoicing.Numbered().Match(next.Trim());
        if (!match.Success)
            return null;
        var prefix = match.Groups["prefix"].Value;
        var digits = match.Groups["digits"].Value;
        var value = long.Parse(digits, CultureInfo.InvariantCulture);
        if (!NumberLimits.AtLeastIsFine(value))
            return null;
        return new Ask(ListName(list, companyId, prefix, workspaceKey), Named(documentId), prefix, digits.Length, value);
    }

    /// <summary>
    /// The list's name as the server sees it: locked with the workspace key, so every PC in the workspace names it
    /// alike but the server can't tell a company, a prefix or even quotes from invoices.
    /// </summary>
    public static string ListName(string list, string? companyId, string prefix, byte[] workspaceKey)
    {
        var plain = string.Join('\n', "numbers", list, companyId ?? "", prefix.Trim().ToUpperInvariant());
        return Convert.ToHexStringLower(HMACSHA256.HashData(workspaceKey, Encoding.UTF8.GetBytes(plain)))[..40];
    }

    /// <summary>
    /// The name the server keeps a number under: the document's own id when the server takes it, else its locked
    /// hash. A credit note is named after its invoice and how many credits it has, so asking again gets the same one.
    /// </summary>
    public static string Named(string id) =>
        NumberLimits.NameIsFine(id) ? id : Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(id)))[..40];

    public static string CreditFor(StoredDocument invoice) => $"{invoice.Id}-credit-{(invoice.Own?.Credits.Count ?? 0) + 1}";
}
