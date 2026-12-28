namespace Webignite.Core.Documents;

/// <summary>A made-up quote or invoice with something in every block, to show a design with.</summary>
public static class DesignSample
{
    /// <param name="runsOver">With enough lines to run onto a second page.</param>
    public static StoredDocument Document(DocumentKind kind, DateOnly today, bool runsOver = false)
    {
        var lines = new List<Line>
        {
            new() { Product = "Website design", Description = "Home page and four inner pages, with two rounds of changes.", Quantity = 1, UnitPrice = 12500 },
            new() { Product = "Hosting", Description = "One year, with daily backups.", Quantity = 12, UnitPrice = 180, DiscountPercent = 10 },
            new() { Product = "Extra pages", Description = "Laid out like the rest of the site.", Quantity = 3, UnitPrice = 950 },
        };
        if (runsOver)
            lines.AddRange(Enumerable.Range(1, 24).Select(n => new Line { Product = $"Extra {n}", Description = "One more line, to see how it runs over.", Quantity = 1, UnitPrice = 250 }));
        lines.Add(new Line { Description = "A line with no price is only words, right across." });
        var document = new Document
        {
            Kind = kind,
            Origin = DocumentOrigin.New,
            Number = kind == DocumentKind.Quote ? "QU-1024" : "INV-0112",
            Customer = new Customer { Name = "Karoo Coffee Roasters", Attention = "Thandi Mokoena", AddressLines = ["12 Main Road"], City = "Paarl", PostalCode = "7646" },
            Date = today,
            DueOrExpiryDate = today.AddDays(kind == DocumentKind.Quote ? 30 : 7),
            Reference = "New website",
            Lines = lines,
            Notes = "Notes you type on a quote or invoice show here.",
        };
        return new StoredDocument { Id = "sample", Document = document, Status = DocumentStatus.InXero, Xero = new XeroLink { Number = document.Number } };
    }

    /// <summary>The business's own details, with stand-ins for what hasn't been typed in Settings yet.</summary>
    public static MailBrand Brand(MailBrand own) => own with
    {
        CompanyName = Or(own.CompanyName, "Your business"),
        Address = Or(own.Address, "Your address"),
        Email = Or(own.Email, "you@yourbusiness.co.za"),
        BankDetails = Or(own.BankDetails, "Your bank\nAccount number 000 000 000\nBranch code 000000"),
        TermsLink = Or(own.TermsLink, "https://www.yourbusiness.co.za/terms"),
    };

    /// <summary>The sample as a sheet. The button to pay always shows, so it can be placed.</summary>
    public static DocumentSheet Sheet(DocumentKind kind, MailBrand own, DocumentDesign design, DateOnly today, bool runsOver = false)
    {
        var sheet = DocumentSheets.Build(Document(kind, today, runsOver), Brand(own), null, null, design);
        return kind == DocumentKind.Quote || sheet.PayLink is not null ? sheet : sheet with { PayLink = "https://www.payfast.co.za" };
    }

    private static string Or(string own, string standIn) => string.IsNullOrWhiteSpace(own) ? standIn : own;
}
