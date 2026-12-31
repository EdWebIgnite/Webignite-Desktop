using System.Globalization;
using Webignite.Core.Clients;

namespace Webignite.Core.Documents;

/// <summary>One line of a quote or invoice as printed. A line with no amount is words only.</summary>
public sealed record SheetRow(string Description, string? Quantity, string? Price, string? Amount)
{
    /// <summary>The item on its own, for a design with a column for it.</summary>
    public string? Item { get; init; }

    /// <summary>The words without the item in front, when they have one.</summary>
    public string? WithoutItem { get; init; }

    /// <summary>What was taken off the line ("10%"), for a design with a column for it.</summary>
    public string? Discount { get; init; }

    /// <summary>The words for the description column, less what has a column of its own.</summary>
    public string Words(bool hasItem, bool hasDiscount)
    {
        var less = Discount is null ? "" : "\nLess " + Discount;
        var words = hasItem && WithoutItem is not null ? WithoutItem : Description[..^less.Length];
        return hasDiscount ? words : words + less;
    }

    /// <summary>
    /// The words for the item column when there is no description column: the item's name, or the whole description for
    /// a line without one. What was taken off goes with it unless it has a column, so the figures still add up.
    /// </summary>
    public string ItemOnly(bool hasDiscount) => Item is null ? Words(false, hasDiscount) : hasDiscount || Discount is null ? Item : Item + "\nLess " + Discount;
}

/// <summary>A figure under the lines: "Subtotal", "Total".</summary>
public sealed record SheetTotal(string Label, string Value, bool Strong = false);

/// <summary>
/// A quote or invoice as Webignite prints it itself, in words and figures ready to draw: who it's from and to, the
/// lines, the totals, the banking details and the link to pay online. Text a client reads uses
/// <see cref="CultureInfo.InvariantCulture"/>, so it reads the same from any PC.
/// </summary>
public sealed record DocumentSheet
{
    public required string Title { get; init; }
    public required string Number { get; init; }
    public bool IsDraft { get; init; }
    public string? Logo { get; init; }
    public required IReadOnlyList<string> From { get; init; }
    public required IReadOnlyList<string> To { get; init; }
    public required IReadOnlyList<SheetTotal> Facts { get; init; }
    public required IReadOnlyList<SheetRow> Rows { get; init; }
    public required IReadOnlyList<SheetTotal> Totals { get; init; }
    public string? Notes { get; init; }
    public string? Terms { get; init; }
    public IReadOnlyList<string> Bank { get; init; } = [];
    public string? PayLink { get; init; }
    public string? Footer { get; init; }

    /// <summary>"PAID" or "VOID" under the number, for an invoice made in Webignite that has been paid off or voided.</summary>
    public string? Stamp { get; init; }

    /// <summary>What the button on <see cref="PayLink"/> says.</summary>
    public string PayLabel { get; init; } = "Pay now with PayFast";

    /// <summary>How it is laid out; none for the one Ignis comes with.</summary>
    public DocumentDesign? Design { get; init; }

    public string FileName => $"{(Title == "QUOTE" ? "Quote" : "Invoice")} {Number}.pdf";
}

public static class DocumentSheets
{
    /// <summary>
    /// The sheet for a stored quote or invoice. A client known by a company is addressed as the company, attention
    /// the person; otherwise as the customer on the document. Fields of Eddie's own (Project) print after the
    /// reference, unless set up as for us only. <paramref name="design"/> is how it is laid out, and
    /// <paramref name="onlineLink"/> Xero's page to pay on, for an invoice in Xero going out as Ignis prints it.
    /// </summary>
    public static DocumentSheet Build(StoredDocument stored, MailBrand brand, Client? client, string? vatNumber = null, DocumentDesign? design = null, string? onlineLink = null)
    {
        var doc = stored.Document;
        string Show(decimal amount) => Money.Show(amount, doc.Currency);
        var quote = doc.Kind == DocumentKind.Quote;
        // The number it was made final with here comes first: after the two PCs' copies are put together, the
        // document's own number field can be the other PC's. A draft only typed here, not final and not in Xero,
        // is a draft on the page too, whatever number is typed, with no Pay now link.
        var number = First(stored.Own?.Number, stored.Xero.Number, doc.Number);
        var draft = number is null || stored.Own is null && stored.Xero.Id is null && stored.Xero.Number is null && doc.Origin == DocumentOrigin.New
            && stored.Status is DocumentStatus.Draft or DocumentStatus.AwaitingApproval;
        var total = doc.Total ?? Money.Cents(doc.NetSubtotal() + (doc.TaxTotal ?? 0));
        // Made in Webignite: what was paid, credited and is still due are the ones recorded here, so a mail sent again
        // after a part payment asks only for the rest.
        var own = !quote && stored.Own is not null;
        var paid = own ? OwnInvoicing.Paid(stored) : stored.Xero.AmountPaid ?? doc.AmountPaid ?? 0;
        var credited = own ? OwnInvoicing.Credited(stored) : 0;
        var voided = own && stored.Own!.Voided is not null;
        var due = quote || voided ? 0 : own ? OwnInvoicing.Due(stored) : stored.Xero.AmountDue ?? doc.BalanceDue ?? Money.Cents(total - paid);

        var facts = new List<SheetTotal>();
        if (doc.Date is { } date)
            facts.Add(new("Date", Day(date)));
        if (doc.DueOrExpiryDate is { } until)
            facts.Add(new(quote ? "Valid until" : "Due", Day(until)));
        if (!string.IsNullOrWhiteSpace(doc.Reference))
            facts.Add(new("Reference", doc.Reference.Trim()));
        foreach (var field in DocumentFields.Printed(doc))
            facts.Add(new(field.Name, field.Value));

        var totals = new List<SheetTotal>();
        var discount = doc.Discount();
        var tax = doc.TaxTotal ?? 0;
        if (discount != 0 || tax != 0)
            totals.Add(new("Subtotal", Show(doc.Subtotal ?? doc.LinesTotal())));
        if (discount != 0)
            totals.Add(new(DocumentDiscount.Label(doc), Show(-discount)));
        if (tax != 0 || doc.VatRate is not null)
            totals.Add(new(doc.VatRate is { } rate ? $"VAT ({rate.ToString("0.##", CultureInfo.InvariantCulture)}%)" : "VAT", Show(tax)));
        // Once the discount has lapsed, it is added back before what was paid.
        var withdrawn = own && !voided ? ConditionalDiscount.Added(stored) : 0;
        totals.Add(new("Total", Show(total), Strong: quote || paid == 0 && credited == 0 && !voided && withdrawn == 0 && (!own || stored.DepositsTaken.Count == 0)));
        var deposits = own ? stored.DepositsTaken : [];
        if (!quote && (paid != 0 || credited != 0 || voided || withdrawn != 0 || deposits.Count > 0))
        {
            if (withdrawn != 0)
                totals.Add(new("Discount withdrawn", Show(withdrawn)));
            foreach (var deposit in deposits)
                totals.Add(new(Deposits.Label(deposit), Show(-deposit.Amount)));
            if (paid != 0)
                totals.Add(new("Paid", Show(-paid)));
            if (credited != 0)
                totals.Add(new("Credit notes", Show(-credited)));
            totals.Add(new("Amount due", Show(due), Strong: true));
        }
        // The discount holds only if paid by the due date: while it does, what's owed after it.
        if (own && !voided && ConditionalDiscount.IfLate(stored) is { } late)
            totals.Add(new(ConditionalDiscount.IfLateLabel(late.Due), Show(late.Owed)));

        return new DocumentSheet
        {
            Title = quote ? "QUOTE" : "INVOICE",
            Number = number ?? "Draft",
            IsDraft = draft,
            Logo = brand.Logo,
            From = Lines(brand.CompanyName, brand.Address, brand.Phone, brand.Email, brand.Website,
                doc.VatRate is not null && Blank(vatNumber) is { } vat ? "VAT number " + vat : null),
            To = Addressed(doc.Customer, client),
            Facts = facts,
            Rows = [.. doc.Lines.Select(l => Row(l, doc.Currency))],
            Totals = totals,
            Notes = Blank(doc.Notes),
            Terms = DiscountTerms.Terms(doc, Blank(doc.Terms) ?? (Blank(brand.TermsLink) is { } link ? "Terms and conditions: " + link : null)),
            // A quote has them only where its design has a place for them, for a deposit say.
            Bank = quote && design?.Has(DesignBlockKind.Bank) != true ? [] : Lines(brand.BankDetails),
            PayLabel = Blank(onlineLink) is null ? "Pay now with PayFast" : "View and pay online",
            Design = design,
            PayLink = !quote && due > 0 && !draft && Blank(onlineLink) is { } online ? online : quote || due <= 0 || draft || number is null || !PayFast.Takes(doc.Currency) ? null : PayFast.Link(brand.PayFastMerchantId, due, "Invoice " + number, number),
            Footer = Blank(brand.CompanyName) is { } name ? "Thank you for your business. " + name : null,
            Stamp = voided ? "VOID" : own && due <= 0 && (paid > 0 || deposits.Count > 0) ? "PAID" : null,
        };
    }

    /// <summary>Who it's to: the company with "Attention" for the person when the client has both, then the address and their VAT number.</summary>
    public static IReadOnlyList<string> Addressed(Customer customer, Client? client)
    {
        var lines = new List<string>();
        if (client is not null && client.Called != client.Name)
        {
            lines.Add(client.Called);
            lines.Add("Attention: " + client.Name.Trim());
        }
        else
        {
            lines.Add(customer.Name.Trim());
            if (Blank(customer.Attention ?? client?.ContactPerson) is { } person && !string.Equals(person, customer.Name.Trim(), StringComparison.OrdinalIgnoreCase))
                lines.Add("Attention: " + person);
        }
        var address = customer.AddressLines.Where(l => !string.IsNullOrWhiteSpace(l)).Select(l => l.Trim()).ToList();
        if (address.Count == 0 && client is not null)
            address = [.. Lines(client.Address)];
        lines.AddRange(address);
        if (string.Join(" ", new[] { customer.City, customer.Region, customer.PostalCode }.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p!.Trim())) is { Length: > 0 } town)
            lines.Add(town);
        if (Blank(customer.Country) is { } country)
            lines.Add(country);
        if (Blank(customer.VatNumber ?? client?.VatNumber) is { } vat)
            lines.Add("VAT number " + vat);
        return lines;
    }

    private static SheetRow Row(Line line, string? currency)
    {
        var words = Blank(line.Product) is { } product && !line.Description.Trim().StartsWith(product, StringComparison.OrdinalIgnoreCase)
            ? product + "\n" + line.Description.Trim() : line.Description.Trim();
        if (!line.IsPriced)
            return new SheetRow(words, null, null, null);
        string?[] less =
        [
            line.DiscountPercent is { } percent && percent != 0 ? percent.ToString("0.##", CultureInfo.InvariantCulture) + "%" : null,
            line.DiscountAmount is { } off && off != 0 ? Money.Show(off, currency) : null,
        ];
        var discount = Blank(string.Join(" and ", less.OfType<string>()));
        return new SheetRow(discount is null ? words : words + "\nLess " + discount, line.Quantity!.Value.ToString("0.####", CultureInfo.InvariantCulture),
            line.UnitPrice is { } price ? Money.ShowPrice(price, currency) : null, Money.Show(line.Amount(), currency))
        {
            Item = Blank(line.Product),
            WithoutItem = Blank(line.Product) is null ? null : WithoutItem(line.Description.Trim(), line.Product!.Trim()),
            Discount = discount,
        };
    }

    // "Website care: monthly" under the item "Website care" is "monthly".
    private static string WithoutItem(string words, string item) =>
        words.StartsWith(item, StringComparison.OrdinalIgnoreCase) && (words.Length == item.Length || !char.IsLetterOrDigit(words[item.Length]))
            ? words[item.Length..].TrimStart(' ', ':', ',', '-', '\n', '\r') : words;

    private static string Day(DateOnly date) => date.ToString("d MMMM yyyy", CultureInfo.InvariantCulture);

    private static IReadOnlyList<string> Lines(params string?[] blocks) =>
        [.. blocks.Where(b => !string.IsNullOrWhiteSpace(b)).SelectMany(b => b!.Split('\n')).Select(l => l.Trim()).Where(l => l.Length > 0)];

    private static string? First(params string?[] values) => values.Select(Blank).FirstOrDefault(v => v is not null);

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

/// <summary>PayFast's "Pay Now" link: a web address that opens PayFast with the amount and what it's for filled in.</summary>
public static class PayFast
{
    /// <summary>
    /// PayFast takes Rand only, so the link and its setting are only for a document, or a default currency, in Rand.
    /// A document with no currency of its own is in the currency picked in Settings.
    /// </summary>
    public static bool Takes(string? currency) =>
        string.Equals(currency is { Length: 3 } ? currency : Money.Currency, "ZAR", StringComparison.OrdinalIgnoreCase);

    /// <summary>The link, or null without a merchant ID or an amount to pay. The ID is digits only.</summary>
    public static string? Link(string? merchantId, decimal amount, string what, string reference)
    {
        var id = new string([.. (merchantId ?? "").Where(char.IsAsciiDigit)]);
        if (id.Length == 0 || amount <= 0)
            return null;
        return "https://www.payfast.co.za/eng/process?cmd=_paynow"
            + "&receiver=" + id
            + "&item_name=" + Uri.EscapeDataString(what)
            + "&m_payment_id=" + Uri.EscapeDataString(reference)
            + "&amount=" + Money.Cents(amount).ToString("0.00", CultureInfo.InvariantCulture);
    }
}
