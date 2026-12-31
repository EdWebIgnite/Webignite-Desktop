using System.Security.Cryptography;
using Webignite.Core.Clients;
using Webignite.Core.Documents;
using Webignite.Data;

namespace Webignite.Tests;

/// <summary>Claude and ChatGPT making quotes and invoices: what the review before leaving Xero found.</summary>
public sealed class AssistantDocumentFixesTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("webignite-").FullName;
    private readonly LocalStore store;
    private readonly AssistantDocuments documents;

    public AssistantDocumentFixesTests()
    {
        store = new LocalStore(Path.Combine(folder, "test.db"), new Vault(RandomNumberGenerator.GetBytes(32)));
        documents = new AssistantDocuments(store);
    }

    public void Dispose()
    {
        store.Dispose();
        try { Directory.Delete(folder, recursive: true); } catch (IOException) { }
    }

    [Fact]
    public void Part_of_a_clients_name_finds_the_client_instead_of_a_new_customer()
    {
        store.SaveClient(new Client { Id = "c", Name = "Karoo Coffee Roasters", Email = "accounts@karoocoffee.co.za" });
        var prepared = documents.Draft("quote", "Karoo", [new("Hosting", 1, 1800m)], DocumentSource.Claude);
        Assert.Equal("Karoo Coffee Roasters", prepared.Customer);
        Assert.Contains("It's for the client Karoo Coffee Roasters.", prepared.Message, StringComparison.Ordinal);
        Assert.Equal("accounts@karoocoffee.co.za", store.Get(prepared.Id)!.Document.Customer.Email);
    }

    [Fact]
    public void Two_clients_that_fit_come_back_as_a_question()
    {
        store.SaveClient(new Client { Id = "a", Name = "Karoo Coffee Roasters" });
        store.SaveClient(new Client { Id = "b", Name = "Karoo Tours" });
        var e = Assert.Throws<ArgumentException>(() => documents.Draft("quote", "Karoo", [new("Hosting", 1, 1800m)], DocumentSource.Claude));
        Assert.Contains("More than one client", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_new_customer_is_said_to_be_new_and_a_client_with_no_address_takes_the_one_given()
    {
        var fresh = documents.Draft("quote", "Blue Crane Studio", [new("Logo", 1, 2500m)], DocumentSource.Claude, customerEmail: "hi@bluecrane.co.za");
        Assert.Contains("isn't a client in Ignis yet", fresh.Message, StringComparison.Ordinal);

        store.SaveClient(new Client { Id = "c", Name = "Sea Point Dental" });
        var known = documents.Draft("invoice", "Sea Point Dental", [new("Hosting", 1, 450m)], DocumentSource.Claude, customerEmail: "admin@seapointdental.co.za");
        Assert.Equal("admin@seapointdental.co.za", store.Get(known.Id)!.Document.Customer.Email);
    }

    [Fact]
    public void A_saved_address_is_kept_and_the_assistant_is_told()
    {
        store.SaveClient(new Client { Id = "c", Name = "Sea Point Dental", Email = "accounts@seapointdental.co.za" });
        var made = documents.Draft("invoice", "Sea Point Dental", [new("Hosting", 1, 450m)], DocumentSource.Claude, customerEmail: "someone@else.com");
        Assert.Equal("accounts@seapointdental.co.za", store.Get(made.Id)!.Document.Customer.Email);
        Assert.Contains("is used, not someone@else.com", made.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_due_date_can_be_set_and_changed()
    {
        var day = DateOnly.FromDateTime(DateTime.Today).AddDays(20);
        var made = documents.Draft("invoice", "Blue Crane Studio", [new("Logo", 1, 2500m)], DocumentSource.Claude, dueOrExpiry: day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(day, store.Get(made.Id)!.Document.DueOrExpiryDate);
        documents.Change(made.Id, DocumentSource.Claude, dueOrExpiry: day.AddDays(5).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(day.AddDays(5), store.Get(made.Id)!.Document.DueOrExpiryDate);
        Assert.Throws<ArgumentException>(() => documents.Change(made.Id, DocumentSource.Claude, dueOrExpiry: "25/12/2026"));
    }

    [Fact]
    public void Sending_the_lines_back_keeps_a_line_discount_the_assistant_cant_see()
    {
        var made = documents.Draft("quote", "Blue Crane Studio", [new("Logo", 1, 2500m), new("Business cards", 1, 900m)], DocumentSource.Claude);
        var stored = store.Get(made.Id)!;
        store.Save(stored with { Document = stored.Document with { Lines = [stored.Document.Lines[0] with { DiscountPercent = 10m, ItemCode = "LOGO" }, stored.Document.Lines[1]] } });

        documents.Change(made.Id, DocumentSource.Claude, [new("Logo", 1, 2800m), new("Business cards", 1, 900m)]);

        var line = store.Get(made.Id)!.Document.Lines[0];
        Assert.Equal((2800m, 10m, "LOGO"), (line.UnitPrice!.Value, line.DiscountPercent!.Value, line.ItemCode));
    }

    [Fact] // X90
    public void A_line_discount_goes_with_its_line_when_another_is_taken_out_or_put_in()
    {
        var made = documents.Draft("quote", "Blue Crane Studio", [new("Logo", 1, 2500m), new("Business cards", 1, 900m), new("Hosting", 1, 450m), new("Hosting", 1, 450m)], DocumentSource.Claude);
        var stored = store.Get(made.Id)!;
        var lines = stored.Document.Lines;
        store.Save(stored with { Document = stored.Document with { Lines = [lines[0], lines[1] with { DiscountPercent = 10m, ItemCode = "CARDS" }, lines[2], lines[3] with { DiscountPercent = 50m }] } });

        documents.Change(made.Id, DocumentSource.Claude, [new("Business cards", 1, 900m), new("Flyers", 1, 300m), new("Hosting", 1, 450m), new("Hosting", 1, 450m)]);
        Assert.Equal([10m, null, null, 50m], store.Get(made.Id)!.Document.Lines.Select(l => l.DiscountPercent));
        Assert.Equal("CARDS", store.Get(made.Id)!.Document.Lines[0].ItemCode);
    }

    [Fact]
    public void A_listed_invoice_made_final_here_says_so_with_what_is_owed_and_lines_as_fields()
    {
        var made = documents.Draft("invoice", "Blue Crane Studio", [new("Design (hours)", 3.333m, 650m)], DocumentSource.Claude);
        store.Update(made.Id, s => OwnInvoicing.Issue(s with { Status = DocumentStatus.Draft }, [], DateTimeOffset.Now));

        var listed = Assert.Single(documents.List("invoice"));
        Assert.Equal("made final in Ignis, not emailed yet", listed.Status);
        Assert.False(listed.CanChange);
        Assert.NotNull(listed.AmountDue);
        Assert.Equal(3.333m, Assert.Single(listed.Lines).Quantity);
    }

    [Fact]
    public void A_quote_copies_to_an_invoice_that_waits_for_Eddie()
    {
        var quote = documents.Draft("quote", "Blue Crane Studio", [new("Logo", 1, 2500m)], DocumentSource.Claude);
        var invoice = documents.Copy(quote.Id, "invoice", DocumentSource.ChatGpt);
        var stored = store.Get(invoice.Id)!;
        Assert.Equal((DocumentKind.Invoice, DocumentStatus.AwaitingApproval, DocumentSource.ChatGpt), (stored.Document.Kind, stored.Status, stored.Source));
        Assert.Equal(2500m, stored.Document.Total);
        Assert.Throws<ArgumentException>(() => documents.Copy(invoice.Id, "quote", DocumentSource.Claude));
    }

    [Fact]
    public void What_an_assistant_does_with_documents_is_listed_for_Eddie()
    {
        var made = documents.Draft("quote", "Blue Crane Studio", [new("Logo", 1, 2500m)], DocumentSource.Claude);
        documents.Change(made.Id, DocumentSource.Claude, notes: "Valid for 14 days.");
        Assert.Equal(2, AssistantLog.List(store).Count(e => e.Area == "documents" && e.RecordId == made.Id));
    }
}
