using Webignite.Core.Clients;
using Webignite.Core.Documents;
using Webignite.Core.Time;

namespace Webignite.Tests;

/// <summary>A draft invoice from a client's logged time for a month.</summary>
public sealed class TimeInvoiceTests
{
    private static readonly Client Karoo = new()
    {
        Id = "c1", Name = "Karoo Coffee Roasters", Email = "thandi@karoocoffee.co.za", HourlyRate = 600m,
        Projects = [new() { Id = "p1", Name = "New website", HourlyRate = 750m }, new() { Id = "p2", Name = "Logo" }],
    };

    private static readonly Client NoRate = new() { Id = "c2", Name = "Fynbos Physio" };

    private static TimeEntry Entry(int minutes, DateOnly date, string client = "c1", string? project = null) =>
        new() { Id = TimeEntry.NewId(), Date = date, Minutes = minutes, ClientId = client, ProjectId = project };

    private static readonly DateOnly November = new(2026, 11, 1);

    [Fact]
    public void A_line_per_project_then_loose_time_in_hours_at_the_rate()
    {
        TimeEntry[] entries =
        [
            Entry(90, new(2026, 11, 2), project: "p1"), Entry(145, new(2026, 11, 20), project: "p1"),
            Entry(60, new(2026, 11, 3), project: "p2"),
            Entry(20, new(2026, 11, 4)),
            Entry(600, new(2026, 10, 31), project: "p1"), // October
            Entry(60, new(2026, 11, 5), client: "c2"),    // someone else
        ];
        var (lines, unpriced) = TimeInvoice.Lines(entries, Karoo, November);

        Assert.Equal(0, unpriced);
        // Hours to two decimals, and each line comes to what the minutes are worth, as on the Time page.
        Assert.Equal(
        [
            ("Logo, November 2026 (1 h)", 1.00m, 600.00m),
            ("New website, November 2026 (3 h 55 min)", 3.92m, 2937.50m),
            ("Work, November 2026 (20 min)", 0.33m, 200.00m),
        ], lines.Select(l => (l.Description, l.Quantity!.Value, l.Amount())));
        Assert.Equal(600m, lines[0].UnitPrice); // whole hours keep the plain rate
    }

    [Theory]
    [InlineData(235, 750)]
    [InlineData(20, 600)]
    [InlineData(1, 650)]
    [InlineData(6007, 875.50)]
    [InlineData(59, 1234.56)]
    public void A_line_always_comes_to_what_the_minutes_are_worth(int minutes, decimal rate)
    {
        var hours = Math.Round(minutes / 60m, 2, MidpointRounding.AwayFromZero);
        var price = TimeInvoice.PriceFor(hours, TimeRules.Value(minutes, rate), rate);
        Assert.Equal(TimeRules.Value(minutes, rate), new Line { Description = "x", Quantity = hours, UnitPrice = price }.Amount());
        Assert.Equal(price, Math.Round(price, 4));
    }

    [Fact]
    public void Time_with_no_rate_is_left_out_and_counted()
    {
        var (lines, unpriced) = TimeInvoice.Lines([Entry(45, new(2026, 11, 2), client: "c2")], NoRate, November);
        Assert.Empty(lines);
        Assert.Equal(45, unpriced);
        Assert.Null(TimeInvoice.Draft([Entry(45, new(2026, 11, 2), client: "c2")], NoRate, November, Samples.Settings, Samples.Today));
    }

    [Fact]
    public void The_draft_is_an_invoice_to_the_client_with_a_reference_for_the_month()
    {
        var draft = TimeInvoice.Draft([Entry(60, new(2026, 11, 2))], Karoo, November, Samples.Settings, Samples.Today);
        Assert.NotNull(draft);
        Assert.Equal(DocumentKind.Invoice, draft.Kind);
        Assert.Equal("Karoo Coffee Roasters", draft.Customer.Name);
        Assert.Equal("thandi@karoocoffee.co.za", draft.Customer.Email);
        Assert.Equal("Time, November 2026", draft.Reference);
        Assert.Equal(600m, draft.Total);
    }

    private static readonly DocumentSettings Settings = new();

    private static StoredDocument Invoice(string id) =>
        new() { Id = id, Document = new Document { Kind = DocumentKind.Invoice, Origin = DocumentOrigin.New, Customer = new() { Name = "Karoo" }, Lines = [] } };

    [Fact]
    public void Time_billed_on_an_invoice_that_stands_is_not_billed_again()
    {
        var billed = Entry(60, new(2026, 11, 2)) with { InvoiceId = "inv1" };
        var loose = Entry(30, new(2026, 11, 3));
        var docs = new Dictionary<string, StoredDocument> { ["inv1"] = Invoice("inv1") };

        var (draft, covers, _) = TimeInvoice.Bill([billed, loose], docs.GetValueOrDefault, Karoo, DateOnly.MinValue, DateOnly.MaxValue, Settings, new(2026, 12, 3));

        Assert.NotNull(draft);
        Assert.Equal([loose.Id], covers.Select(e => e.Id));
        Assert.Equal(300m, draft.Total);
        Assert.Equal("Time, 3 Nov 2026", draft.Reference);
    }

    [Fact]
    public void Voiding_or_deleting_the_invoice_frees_the_time()
    {
        var entry = Entry(60, new(2026, 11, 2)) with { InvoiceId = "inv1" };
        Assert.False(TimeInvoice.Billed(entry, _ => null));
        Assert.False(TimeInvoice.Billed(entry, _ => Invoice("inv1") with { Settled = new() { On = DateTimeOffset.Now, As = Settlement.Voided } }));
        Assert.False(TimeInvoice.Billed(entry, _ => Invoice("inv1") with { Own = new() { Number = "INV-1", Issued = DateTimeOffset.Now, Voided = DateTimeOffset.Now } }));
        Assert.True(TimeInvoice.Billed(entry, _ => Invoice("inv1")));
        Assert.False(TimeInvoice.Billed(entry with { InvoiceId = null }, _ => Invoice("inv1")));
    }

    [Fact]
    public void Everything_not_billed_spans_months_and_says_the_days()
    {
        TimeEntry[] entries = [Entry(60, new(2026, 10, 5), project: "p1"), Entry(60, new(2026, 11, 20), project: "p1")];
        var (draft, covers, _) = TimeInvoice.Bill(entries, _ => null, Karoo, DateOnly.MinValue, DateOnly.MaxValue, Settings, new(2026, 12, 3));

        Assert.Equal(2, covers.Count);
        Assert.Equal("New website, 5 Oct to 20 Nov 2026 (2 h)", Assert.Single(draft!.Lines).Description);
        Assert.Equal(1500m, draft.Total);
    }

    [Fact]
    public void Marking_puts_the_invoice_on_each_entry()
    {
        var marked = TimeInvoice.Mark([Entry(60, new(2026, 11, 2)), Entry(30, new(2026, 11, 3))], "inv9");
        Assert.All(marked, e => Assert.Equal("inv9", e.InvoiceId));
    }

    [Fact]
    public void A_period_reads_as_the_month_only_when_the_whole_month_was_asked_for()
    {
        Assert.Equal("November 2026", TimeInvoice.Period(new(2026, 11, 3), new(2026, 11, 20), November, new(2026, 11, 30)));
        Assert.Equal("3 Nov to 20 Nov 2026", TimeInvoice.Period(new(2026, 11, 3), new(2026, 11, 20), DateOnly.MinValue, DateOnly.MaxValue));
        Assert.Equal("28 Dec 2025 to 3 Jan 2026", TimeInvoice.Period(new(2025, 12, 28), new(2026, 1, 3), DateOnly.MinValue, DateOnly.MaxValue));
    }
}
