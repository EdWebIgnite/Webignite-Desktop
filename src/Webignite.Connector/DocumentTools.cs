using System.ComponentModel;
using System.Text.Json;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using Webignite.Core.Documents;
using Webignite.Data;

namespace Webignite.Connector;

/// <summary>
/// Quote and invoice tools for Claude and ChatGPT. They can look documents up, prepare new ones, which wait
/// under To approve, and change one that has not reached Xero yet. Nothing reaches Xero or a customer until
/// Eddie approves it in the app.
/// </summary>
[McpServerToolType]
public sealed class DocumentTools(AssistantDocuments documents)
{
    [McpServerTool(Name = "list_documents", Title = "List quotes and invoices", ReadOnly = true, OpenWorld = false)]
    [Description("Lists quotes and invoices kept in Ignis, newest first, with their id, lines (item, description, quantity, unit_price), "
        + "notes, discount, totals, due or expiry date, amount_due on an unpaid invoice, and where they stand (waiting for the user, draft, made final in "
        + "Ignis, in Xero, emailed, paid, void, accepted, declined). can_change is true for one still a draft: change_document can adjust that "
        + "one, so a new one needn't be made. To bill the same again or turn a quote into an invoice, use copy_document.")]
    public string ListDocuments(
        [Description("quote or invoice. Leave out for both.")] string? kind = null,
        [Description("Part of the customer's name, e.g. Karoo.")] string? customer = null,
        [Description("How many to return, 1 to 100. Default 20.")] int limit = 20) =>
        Json(documents.List(kind, customer, limit));

    [McpServerTool(Name = "list_price_list", Title = "The price list", ReadOnly = true, OpenWorld = false)]
    [Description("The user's standard packages and items, each with its usual lines (description, quantity, unit price in the app's currency). "
        + "Use these lines and prices when preparing a quote for one of these packages, unless the user says otherwise.")]
    public string ListPriceList() =>
        Json(documents.Prices().Select(p => new
        {
            p.Name,
            Total = p.Total,
            Lines = p.Lines.Select(l => new { l.Description, l.Quantity, UnitPrice = l.UnitPrice }),
        }));

    [McpServerTool(Name = "prepare_document", Title = "Prepare a quote or invoice", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [Description("Prepares a quote or invoice for the user to check under To approve in Ignis. It does not go to Xero and is not "
        + "sent to the customer; the user approves it in the app. Amounts are before VAT, in the company's currency (usually Rand, ZAR); "
        + "a VAT registered company's VAT is added by the app. When more than one company is set up, say which it is from. "
        + "The date and due or expiry date are set from the user's settings. Call it once per document; calling again makes another. "
        + "To adjust one already prepared, use change_document, never a second prepare_document.")]
    public string PrepareDocument(
        [Description("quote or invoice.")] string kind,
        [Description("The client's name as saved in Ignis, e.g. Karoo Coffee Roasters. Part of the name finds the client when only one fits; a name that fits none starts a new customer.")] string customer,
        [Description("The lines. Each has a short item name (e.g. WordPress setup), a description of what's included, and for priced lines a quantity and unit_price in the app's currency, without VAT. A line with no price is a heading or note.")] DraftLineInput[] lines,
        [Description("The customer's email address, if known. A client with one saved keeps theirs; this is used for a new customer or a client with none.")] string? customer_email = null,
        [Description("Reference shown on the document, e.g. Website November.")] string? reference = null,
        [Description("The project it's for, e.g. the end client's site on white-label work. Printed on the document.")] string? project = null,
        [Description("Notes for the client printed on the document.")] string? notes = null,
        [Description("A discount on the whole document as a percentage, e.g. 10. Shown as a discount line before the total. Leave out for none.")] decimal? discount_percent = null,
        [Description("A discount on the whole document in the app's currency, e.g. 1000, instead of a percentage. Leave out for none.")] decimal? discount_amount = null,
        [Description("The company it is from, by name, e.g. Mercer Studio Ltd. Needed when more than one company is set up.")] string? company = null,
        [Description("When an invoice is due or a quote expires, as yyyy-MM-dd, e.g. 2026-12-25. Leave out for the usual days from Settings.")] string? due_or_expiry = null,
        McpServer? server = null)
    {
        try
        {
            return Json(documents.Draft(kind, customer,
                lines.Select(l => new AssistantDocuments.DraftLine(l.Description, l.Quantity, l.UnitPrice, l.Item)).ToList(),
                Source(server), customer_email, reference, notes, discount_percent, discount_amount, project, company, due_or_expiry));
        }
        catch (ArgumentException e)
        {
            throw new McpException(e.Message);
        }
    }

    [McpServerTool(Name = "change_document", Title = "Change a quote or invoice", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Changes a quote or invoice in place (can_change is true in list_documents): its lines, reference, project, notes or discount. "
        + "Use this when the user wants one adjusted, in place of preparing another. Leave out whatever should stay as it is. "
        + "When lines are given they replace all the lines, so send every line the document should end up with: read them from "
        + "list_documents first and change only what the user asked for. The customer can't be changed here. "
        + "It works on one not in Xero yet, and on a draft in Xero nobody has approved or emailed; for a draft in Xero, Xero keeps its copy "
        + "until the user checks the change and clicks Update draft in Xero. Either way it waits under To approve, marked as changed, and "
        + "nothing goes to Xero or the customer from here. One already approved, emailed or made final in Ignis is refused: use copy_document instead.")]
    public string ChangeDocument(
        [Description("The document's id, from list_documents or prepare_document.")] string id,
        [Description("Every line the document should have, replacing the ones it has. Leave out to keep the lines as they are.")] DraftLineInput[]? lines = null,
        [Description("The new reference. Leave out to keep it; an empty string clears it.")] string? reference = null,
        [Description("The project it's for. Leave out to keep it; an empty string clears it.")] string? project = null,
        [Description("The new notes for the client. Leave out to keep them; an empty string clears them.")] string? notes = null,
        [Description("A discount on the whole document as a percentage, e.g. 10; 0 takes the discount off. Leave out to keep it as it is.")] decimal? discount_percent = null,
        [Description("A discount on the whole document in the app's currency, instead of a percentage; 0 takes the discount off. Leave out to keep it as it is.")] decimal? discount_amount = null,
        [Description("A new due date (invoice) or expiry date (quote), as yyyy-MM-dd. Leave out to keep it.")] string? due_or_expiry = null,
        McpServer? server = null)
    {
        try
        {
            return Json(documents.Change(id, Source(server),
                lines?.Select(l => new AssistantDocuments.DraftLine(l.Description, l.Quantity, l.UnitPrice, l.Item)).ToList(),
                reference, notes, discount_percent, discount_amount, project, due_or_expiry));
        }
        catch (ArgumentException e)
        {
            throw new McpException(e.Message);
        }
    }

    [McpServerTool(Name = "copy_document", Title = "Copy a quote or invoice", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [Description("Starts a new draft from an existing quote or invoice: the same again (e.g. last month's invoice for this month), or an invoice "
        + "from a quote the client accepted. The customer, lines, reference, notes and company are kept; it gets today's date and no number. "
        + "It waits under To approve for the user, and nothing goes to Xero or the customer. Change anything that differs with change_document.")]
    public string CopyDocument(
        [Description("The id of the quote or invoice to copy, from list_documents.")] string id,
        [Description("quote or invoice: what the copy should be. Leave out for the same kind. A quote can become an invoice, not the other way.")] string? kind = null,
        McpServer? server = null)
    {
        try
        {
            return Json(documents.Copy(id, kind, Source(server)));
        }
        catch (ArgumentException e)
        {
            throw new McpException(e.Message);
        }
    }

    [McpServerTool(Name = "prepare_import", Title = "Bring in old quotes and invoices from a CSV", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Gets old quotes and invoices ready to bring into Ignis as a record, from CSV text: a heading line, then a row per document "
        + "or per line (rows with the same number are lines of one document). Headings understood: Type (quote or invoice), Number, Client, "
        + "Email, Date, Due date, Reference, Description, Quantity, Unit price, Line amount, Total, Amount paid, Amount due, Paid date, Status "
        + "(Sent, Paid, Accepted, Declined, Invoiced, Void or Draft). Xero and QuickBooks exports work as they are. Dates like 2025-03-01 or "
        + "01/03/2025 (day first). Use this when the user gives you a list or file of old ones to put in. Nothing is added from here: it waits on "
        + "the Quotes and Invoices pages for the user to bring in or throw away, and numbers already in Ignis are left out. Nothing is "
        + "mailed and nothing goes to Xero.")]
    public string PrepareImport(
        [Description("The CSV text, heading line first. Commas or semicolons.")] string csv,
        [Description("quote or invoice, when the rows don't say. Leave out when there is a Type column or the numbers start QU or INV.")] string? kind = null,
        McpServer? server = null)
    {
        try
        {
            return Json(documents.PrepareImport(csv, kind, Source(server)));
        }
        catch (ArgumentException e)
        {
            throw new McpException(e.Message);
        }
    }

    public sealed record DraftLineInput(
        [property: Description("What's included, e.g. WordPress installation, theme setup and essential settings. Don't repeat the item name here.")] string Description,
        [property: Description("How many, e.g. 1 or 3.5 hours. Leave out for a text-only line.")] decimal? Quantity = null,
        // Named as everything else the assistant reads and sends (snake_case): list_price_list gives unit_price.
        [property: Description("Price per unit in the app's currency, without VAT. Leave out for a text-only line.")]
        [property: System.Text.Json.Serialization.JsonPropertyName("unit_price")] decimal? UnitPrice = null,
        [property: Description("A short item name for the line, e.g. WordPress setup or Content population (Xero's Item column when Xero is used). Up to 30 letters reads best.")] string? Item = null);

    private static DocumentSource Source(McpServer? server)
    {
        var name = server?.ClientInfo?.Name ?? "";
        return name.Contains("openai", StringComparison.OrdinalIgnoreCase) || name.Contains("chatgpt", StringComparison.OrdinalIgnoreCase)
            ? DocumentSource.ChatGpt
            : DocumentSource.Claude;
    }

    private static string Json<T>(T value) => JsonSerializer.Serialize(value, DocumentJson.Options);
}
