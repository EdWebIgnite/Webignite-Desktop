using System.Text.Json;
using System.Text.Json.Nodes;

namespace Webignite.Core.Sync;

/// <summary>
/// Settings that belong to the business, not to one PC, so both of you have the same: how long quotes and invoices
/// run, the email wording, the price list, project templates, the income plan, how quotes and invoices are laid out, and the Xero app with its sales account
/// and branding theme, and the companies with their own billing and branding. Each Xero sign-in stays on its own PC (in Credential Manager), as do mail, looks and layout.
/// </summary>
public static class SharedSettings
{
    public static readonly IReadOnlyList<string> Names = ["documents", "email-templates", Projects.ProjectMails.SettingName, "price-list", "project-templates", "income-plan", "xero", "mail-brand", "companies", "company-brands", "document-designs", "triage-learned", "triage-groups", "money-sort", "cards", "shops", "colours", "colour-coding", "file-clearing", "xero-left-out", "features", Letters.LetterSettings.SettingName, Books.BookExport.OpeningSetting];

    /// <summary>The setting that holds when each shared setting was last changed on this PC or arrived.</summary>
    public const string StampsName = "shared-settings-changed";

    public static bool IsShared(string name) => Names.Contains(name, StringComparer.Ordinal);

    /// <summary>
    /// Whether a setting arriving from the other PC replaces this PC's: the later change wins. Settings changed before
    /// they synced carry no time; then the workspace owner's copy wins, so a partner joining gets the owner's setup.
    /// </summary>
    public static bool TakeArriving(DateTimeOffset? here, DateTimeOffset arriving, bool ownerHere) =>
        here is not { } mine || arriving > mine || arriving == mine && !ownerHere;

    // A clearing is one decision: from when, on which day, by whom.
    private static readonly HashSet<string> Whole = new(StringComparer.Ordinal) { FileClearingRules.SettingName };

    /// <summary>
    /// A setting changed on both PCs since both had the same copy, made into one: the invoice days one changed and the
    /// quote days the other changed are both kept, and lists (companies, prices, learned senders) are gone through one
    /// by one. Only where both changed the same thing does the later one win.
    /// </summary>
    public static JsonElement Merge(string name, JsonElement agreed, JsonElement older, JsonElement newer)
    {
        var (was, first, last) = (Node(agreed), Node(older), Node(newer));
        if (Whole.Contains(name))
            return newer;
        // Another Xero organisation has its own accounts and themes, so they go with whoever picked it.
        if (name == "xero" && !JsonNode.DeepEquals(first?["tenant_id"], last?["tenant_id"]))
            return JsonNode.DeepEquals(last?["tenant_id"], was?["tenant_id"]) ? older : newer;
        return ThreeWay.MergeDeep(was, first, last) is { } merged ? JsonSerializer.SerializeToElement(merged) : newer;
    }

    private static JsonNode? Node(JsonElement value) => JsonSerializer.SerializeToNode(value);
}

/// <summary>A shared setting as it travels: its name, its value as the PC keeps it, and when it was last changed.</summary>
public sealed record SharedSetting(string Name, JsonElement Value, DateTimeOffset Updated);
