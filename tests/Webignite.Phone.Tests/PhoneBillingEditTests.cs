using Webignite.Core.Documents;
using Webignite.Core.People;
using Webignite.Phone.ViewModels;

namespace Webignite.Phone.Tests;

/// <summary>Changing a draft quote or invoice on the phone: its figures stay what they were unless they were typed over.</summary>
public sealed class PhoneBillingEditTests : IAsyncDisposable
{
    private readonly StandInPhone phone = new();
    private readonly PhoneShell shell;

    public PhoneBillingEditTests()
    {
        shell = new PhoneShell(new PhoneServices(phone) { FetchReleases = _ => Task.FromResult("[]") }) { Wait = (_, cancel) => Task.Delay(Timeout.Infinite, cancel) };
        shell.Start();
    }

    public async ValueTask DisposeAsync()
    {
        await shell.DisposeAsync();
        phone.Dispose();
    }

    private StoredDocument Draft(Document document) =>
        shell.Services.Store.Save(new StoredDocument { Id = StoredDocument.NewId(), Document = shell.Services.Billing.Complete(document) });

    private static Document Invoice(params Line[] lines) => new()
    {
        Kind = DocumentKind.Invoice, Origin = DocumentOrigin.New, Customer = new Customer { Name = "Karoo Coffee Roasters" }, Lines = lines,
    };

    private DocumentEditViewModel Change(StoredDocument draft)
    {
        var edit = new DocumentEditViewModel(shell, draft, isNew: false);
        shell.Go(edit);
        return edit;
    }

    [Fact] // B1
    public void A_change_to_the_reference_leaves_quantities_and_prices_with_more_than_two_decimals_as_they_were()
    {
        var draft = Draft(Invoice(new Line { Description = "Design, hours", Quantity = 1.125m, UnitPrice = 650m },
            new Line { Description = "Prints", Quantity = 1000m, UnitPrice = 0.08505m }));
        var edit = Change(draft);
        Assert.Equal("1.125", edit.Lines[0].Quantity);
        Assert.Equal("0.0851", edit.Lines[1].Price);

        edit.Reference = "PO 4411";
        edit.SaveCommand.Execute(null);

        var kept = shell.Services.Store.Get(draft.Id)!.Document;
        Assert.Equal("PO 4411", kept.Reference);
        Assert.Equal(1.125m, kept.Lines[0].Quantity);
        Assert.Equal(0.08505m, kept.Lines[1].UnitPrice);
        Assert.Equal(draft.Document.Total, kept.Total);
        Assert.Equal(816.30m, kept.Total);
    }

    [Fact] // B1
    public void What_is_typed_is_kept_to_four_decimals_as_the_pc_keeps_it()
    {
        var edit = Change(Draft(Invoice(new Line { Description = "Design, hours", Quantity = 1m, UnitPrice = 650m })));
        edit.Lines[0].Quantity = "20/60";
        edit.Lines[0].Price = "650.12345";
        var line = edit.Lines[0].ToLine()!;
        Assert.Equal(0.3333m, line.Quantity);
        Assert.Equal(650.1235m, line.UnitPrice);
    }

    [Fact] // B2
    public void Another_company_picked_for_a_draft_brings_its_own_currency()
    {
        var (rand, pounds) = (new Company("za", "Webignite", "#111111"), new Company("uk", "Mercer Studio", "#222222") { Currency = "GBP" });
        shell.Services.Store.SetSetting("companies", new CompanySettings { Companies = [rand, pounds] });
        var draft = Draft(Invoice(new Line { Description = "Website care", Quantity = 1m, UnitPrice = 950m }) with { CompanyId = "za" });
        Assert.Equal("ZAR", draft.Document.Currency);

        var edit = Change(draft);
        Assert.Equal(rand, edit.PickedCompany);
        edit.PickedCompany = edit.Companies.Single(c => c.Id == "uk");
        Assert.StartsWith("£", edit.Total, StringComparison.Ordinal);
        edit.SaveCommand.Execute(null);

        var kept = shell.Services.Store.Get(draft.Id)!.Document;
        Assert.Equal("uk", kept.CompanyId);
        Assert.Equal("GBP", kept.Currency);
    }

    [Fact] // B2
    public void A_draft_left_with_its_company_keeps_the_currency_it_was_made_in()
    {
        shell.Services.Store.SetSetting("companies", new CompanySettings { Companies = [new Company("uk", "Mercer Studio", "#222222") { Currency = "GBP" }] });
        var draft = Draft(Invoice(new Line { Description = "Website care", Quantity = 1m, UnitPrice = 950m }) with { CompanyId = "uk", Currency = "USD" });
        var edit = Change(draft);
        edit.Reference = "PO 1";
        edit.SaveCommand.Execute(null);
        Assert.Equal("USD", shell.Services.Store.Get(draft.Id)!.Document.Currency);
    }

    [Fact] // B3
    public void A_draft_brought_in_from_a_spreadsheet_keeps_its_totals_when_it_is_changed()
    {
        var draft = shell.Services.Store.Save(new StoredDocument
        {
            Id = StoredDocument.NewId(),
            Document = Invoice(new Line { Description = "Hosting, a year", Quantity = 1m, UnitPrice = 1800m, SourceLineTotal = 1800m }) with
            {
                Origin = DocumentOrigin.Import, Number = "INV-0042", Date = new DateOnly(2026, 11, 3), Currency = "ZAR", Subtotal = 1800m, TaxTotal = 0m, Total = 1800m,
            },
        });
        var edit = Change(draft);
        Assert.Equal(Money.Show(1800m, "ZAR"), edit.Total);

        edit.Reference = "Renewal";
        edit.SaveCommand.Execute(null);

        var kept = shell.Services.Store.Get(draft.Id)!.Document;
        Assert.Equal(1800m, kept.Total);
        Assert.Equal(1800m, kept.Subtotal);
        Assert.Equal(DocumentOrigin.New, kept.Origin);
        Assert.Empty(DocumentValidator.Validate(kept));
    }

    [Fact] // B10
    public void Back_on_the_question_leaves_a_new_one_unsaved_as_Leave_does()
    {
        var edit = DocumentEditViewModel.New(shell, DocumentKind.Invoice);
        shell.Go(edit);
        edit.ClientName = "Karoo Coffee Roasters";
        edit.Lines[0].Description = "Website care";
        edit.Lines[0].Price = "950";

        Assert.True(shell.Back());
        Assert.True(edit.AskingToLeave);
        Assert.Same(edit, shell.Current);
        Assert.True(shell.Back());

        Assert.NotSame(edit, shell.Current);
        Assert.False(shell.Has(edit));
        Assert.Empty(shell.Services.Store.List());
    }

    [Fact] // B10
    public void Back_on_the_question_leaves_a_draft_as_it_was()
    {
        var draft = Draft(Invoice(new Line { Description = "Website care", Quantity = 1m, UnitPrice = 950m }) with { Reference = "As it was" });
        var edit = Change(draft);
        edit.Reference = "Typed and then left";
        Assert.True(shell.Back());
        Assert.True(shell.Back());
        Assert.False(shell.Has(edit));
        Assert.Equal("As it was", shell.Services.Store.Get(draft.Id)!.Document.Reference);
    }

    [Fact] // B13
    public async Task A_discount_typed_as_a_percentage_shows_in_the_totals()
    {
        var draft = Draft(Invoice(new Line { Description = "Website", Quantity = 1m, UnitPrice = 1000m }) with { DocumentDiscountPercent = 10m });
        var page = new DocumentViewModel(shell, draft.Id);
        shell.Go(page);
        await page.Reading;
        var discount = Assert.Single(page.Totals, t => t.Label.StartsWith("Discount", StringComparison.Ordinal));
        Assert.Equal("Discount (10%)", discount.Label);
        Assert.Equal(Money.Show(-100m, "ZAR"), discount.Amount);
        Assert.Equal(Money.Show(900m, "ZAR"), page.Total);
    }

    [Fact]
    public async Task A_pdf_no_app_on_the_phone_opens_says_so_plainly()
    {
        var draft = Draft(Invoice(new Line { Description = "Website", Quantity = 1m, UnitPrice = 1000m }));
        var page = new DocumentViewModel(shell, draft.Id);
        shell.Go(page);
        await page.Reading;
        Assert.True(page.HasPdf);
        phone.OpensFiles = false;
        await page.OpenPdfCommand.ExecuteAsync(null);
        Assert.Equal("Nothing on this phone opened the PDF. Save it and open it from Files.", shell.Note!.Text);
        Assert.True(shell.Note.IsProblem);
    }

    [Fact] // B13
    public void A_lines_amount_is_in_the_documents_currency()
    {
        var draft = Draft(Invoice(new Line { Description = "Website", Quantity = 2m, UnitPrice = 500m }) with { Currency = "USD" });
        var edit = Change(draft);
        Assert.Equal(Money.Show(1000m, "USD"), edit.Lines[0].Amount);
        edit.AddLineCommand.Execute(null);
        edit.Lines[1].Price = "20";
        Assert.Equal(Money.Show(20m, "USD"), edit.Lines[1].Amount);
    }
}
