using System.Text.Json;
using Webignite.Core.Documents;
using Webignite.Data;
using Webignite.Tools;

namespace Webignite.Tests;

public class DocumentDesignTests
{
    private static readonly DateOnly Today = new(2026, 12, 28);

    private static DocumentDesign Classic(DocumentKind kind = DocumentKind.Invoice) => DesignPresets.Classic(kind);

    private static string Shape(DocumentDesign design) =>
        string.Join(" / ", design.Rows.Select(r => string.Join(" | ", r.Cells.Select(c => string.Join("+", c.Blocks.Select(b => b.Id))))));

    private static DesignPlaces Places(DocumentDesign design, DocumentKind kind = DocumentKind.Invoice, bool runsOver = false) =>
        DocumentPdfMaker.Draw(DesignSample.Sheet(kind, new MailBrand(), design, Today, runsOver), 0.5).Places;

    [Fact]
    public void A_block_moves_into_another_column_and_its_empty_column_closes()
    {
        var moved = DesignEditing.Move(Classic(), "to", new DesignSpot(1, 0, 1));

        Assert.Equal("from+to | facts", Shape(moved).Split(" / ")[1]);
    }

    [Fact]
    public void A_block_gets_a_column_or_a_row_of_its_own()
    {
        Assert.StartsWith("logo | terms | title+number", Shape(DesignEditing.Move(Classic(), "terms", DesignSpot.OwnColumn(0, 1))), StringComparison.Ordinal);
        Assert.StartsWith("logo | number / title / from", Shape(DesignEditing.Move(Classic(), "title", DesignSpot.OwnRow(1))), StringComparison.Ordinal);
    }

    [Fact]
    public void Moving_within_a_column_changes_the_order()
    {
        Assert.StartsWith("logo | number+title", Shape(DesignEditing.Move(Classic(), "title", new DesignSpot(0, 1, 2))), StringComparison.Ordinal);
    }

    [Fact]
    public void Dropping_a_block_where_it_is_changes_nothing()
    {
        var design = Classic();

        Assert.Same(design, DesignEditing.Move(design, "logo", new DesignSpot(0, 0, 1)));
        Assert.Same(design, DesignEditing.Move(design, "notes", DesignSpot.OwnRow(5)));
        Assert.Same(design, DesignEditing.Move(design, "from", DesignSpot.OwnColumn(1, 1)));
    }

    [Fact]
    public void Nothing_shares_a_row_with_the_lines_and_a_row_takes_four_columns_at_most()
    {
        Assert.Contains("facts / logo / lines / ", Shape(DesignEditing.Move(Classic(), "logo", new DesignSpot(2, 0, 0))), StringComparison.Ordinal);

        var four = DesignEditing.Move(Classic(), "notes", DesignSpot.OwnColumn(1, 0));
        Assert.Same(four, DesignEditing.Move(four, "terms", DesignSpot.OwnColumn(1, 0)));
    }

    [Fact]
    public void The_number_lines_and_totals_cannot_come_off()
    {
        var design = Classic();
        foreach (var id in new[] { "number", "lines", "totals" })
            Assert.Same(design, DesignEditing.Remove(design, id));
        Assert.False(DesignEditing.Remove(design, "logo").Has(DesignBlockKind.Logo));
    }

    [Fact]
    public void Taking_a_block_off_offers_it_again()
    {
        Assert.DoesNotContain(DesignBlockKind.Logo, DesignEditing.CanAdd(Classic(), DocumentKind.Invoice));
        Assert.Contains(DesignBlockKind.Logo, DesignEditing.CanAdd(DesignEditing.Remove(Classic(), "logo"), DocumentKind.Invoice));
        Assert.DoesNotContain(DesignBlockKind.PayButton, DesignEditing.CanAdd(Classic(DocumentKind.Quote), DocumentKind.Quote));
    }

    [Fact]
    public void Dragging_an_edge_changes_only_the_two_columns_beside_it()
    {
        var row = DesignEditing.Resize(Classic(), "people", 0, 0.5).Rows[1];

        Assert.Equal(row.Cells[0].Share, row.Cells[1].Share);
        Assert.Equal(116, row.Cells[2].Share);
        Assert.True(DesignEditing.Resize(Classic(), "people", 0, -3).Rows[1].Cells[0].Share > 20);
    }

    [Fact]
    public void Table_columns_show_hide_and_move_but_one_with_words_stays()
    {
        static string Kinds(DocumentDesign d) => string.Join(",", d.Table.Columns.Select(c => c.Kind));
        var more = DesignEditing.ShowColumn(DesignEditing.ShowColumn(Classic(), DesignColumnKind.Item, true), DesignColumnKind.Discount, true);

        Assert.Equal("Item,Description,Quantity,Price,Discount,Amount", Kinds(more));
        Assert.Equal("Description,Item,Quantity,Price,Discount,Amount", Kinds(DesignEditing.MoveColumn(more, DesignColumnKind.Item, 1)));
        var design = Classic();
        Assert.Same(design, DesignEditing.ShowColumn(design, DesignColumnKind.Description, false));
    }

    [Fact]
    public void A_design_reads_back_as_it_was_kept_with_no_colour_staying_none()
    {
        foreach (var preset in DesignPresets.All)
        {
            var designs = new DocumentDesigns { InsteadOfXero = true }.With(DocumentKind.Invoice, "co", preset.Make(DocumentKind.Invoice));

            var back = JsonSerializer.Deserialize<DocumentDesigns>(JsonSerializer.Serialize(designs, StoredJson.Options), StoredJson.Options)!;

            Assert.True(back.InsteadOfXero);
            Assert.Equal(JsonSerializer.Serialize(designs, StoredJson.Options), JsonSerializer.Serialize(back, StoredJson.Options));
            Assert.Equal(preset.Make(DocumentKind.Invoice).Table.HeadFill, back.For(DocumentKind.Invoice, "co").Table.HeadFill);
            Assert.Equal(preset.Make(DocumentKind.Invoice).TotalFill, back.For(DocumentKind.Invoice, "co").TotalFill);
        }
    }

    [Fact]
    public void A_company_uses_the_shared_design_until_it_has_its_own()
    {
        var designs = new DocumentDesigns().With(DocumentKind.Invoice, null, Classic() with { Accent = "#112233" });

        Assert.Equal("#112233", designs.For(DocumentKind.Invoice, "co").Accent);
        Assert.Equal("#445566", designs.With(DocumentKind.Invoice, "co", Classic() with { Accent = "#445566" }).For(DocumentKind.Invoice, "co").Accent);
        Assert.Equal(Classic().Accent, designs.For(DocumentKind.Quote).Accent);
    }

    [Fact]
    public void A_broken_design_is_put_right()
    {
        var broken = new DocumentDesign
        {
            Accent = "nonsense",
            TextSize = 400,
            Rows =
            [
                new DesignRow { Id = "a", Cells = [new DesignCell { Share = -1, Blocks = [new() { Id = "x", Kind = DesignBlockKind.Logo }, new() { Id = "x", Kind = DesignBlockKind.Lines }] }] },
                new DesignRow { Id = "a", Cells = [new DesignCell { Blocks = [new() { Id = "y", Kind = DesignBlockKind.Logo }] }] },
            ],
            Table = new DesignTable { Columns = [] },
        };

        var tidy = DesignEditing.Tidy(broken, DocumentKind.Invoice);

        Assert.Single(tidy.Blocks, b => b.Kind == DesignBlockKind.Logo);
        Assert.All([DesignBlockKind.Number, DesignBlockKind.Lines, DesignBlockKind.Totals], k => Assert.True(tidy.Has(k)));
        Assert.Equal(tidy.Blocks.Count(), tidy.Blocks.Select(b => b.Id).Distinct().Count());
        Assert.Equal(tidy.Rows.Count, tidy.Rows.Select(r => r.Id).Distinct().Count());
        Assert.Single(tidy.RowOf(tidy.Blocks.First(b => b.Kind == DesignBlockKind.Lines).Id)!.Cells);
        Assert.Equal("#1C1D21", tidy.Accent);
        Assert.Equal(14, tidy.TextSize);
        Assert.NotEmpty(tidy.Table.Columns);
        Assert.NotEmpty(DocumentPdfMaker.Make(DesignSample.Sheet(DocumentKind.Invoice, new MailBrand(), broken, Today)));
    }

    [Fact]
    public void An_invoice_design_becomes_a_quote_one_and_back()
    {
        foreach (var preset in DesignPresets.All)
        {
            var quote = DesignEditing.TurnedInto(preset.Make(DocumentKind.Invoice), DocumentKind.Quote);
            Assert.False(quote.Has(DesignBlockKind.Bank) || quote.Has(DesignBlockKind.PayButton));
            Assert.All(quote.Rows, r => Assert.Contains(r.Cells.SelectMany(c => c.Blocks), b => b.Kind != DesignBlockKind.Space));

            var invoice = DesignEditing.TurnedInto(quote, DocumentKind.Invoice);
            Assert.True(invoice.Has(DesignBlockKind.Bank) && invoice.Has(DesignBlockKind.PayButton));
        }
    }

    [Fact]
    public void Banking_details_show_on_a_quote_only_where_its_design_has_them()
    {
        var brand = new MailBrand { BankDetails = "FNB" };
        var quote = DesignSample.Document(DocumentKind.Quote, Today);

        Assert.Empty(DocumentSheets.Build(quote, brand, null, null, Classic(DocumentKind.Quote)).Bank);
        Assert.Equal(["FNB"], DocumentSheets.Build(quote, brand, null, null, DesignEditing.Add(Classic(DocumentKind.Quote), DesignBlockKind.Bank, DesignSpot.OwnRow(3), "bank")).Bank);
    }

    [Fact]
    public void A_line_leaves_out_what_has_a_column_of_its_own()
    {
        var row = DesignSample.Sheet(DocumentKind.Invoice, new MailBrand(), Classic(), Today).Rows[1];

        Assert.Equal("Hosting\nOne year, with daily backups.\nLess 10%", row.Words(hasItem: false, hasDiscount: false));
        Assert.Equal("One year, with daily backups.", row.Words(hasItem: true, hasDiscount: true));
        Assert.Equal("Hosting", row.Item);
        Assert.Equal("10%", row.Discount);
    }

    [Fact]
    public void Xeros_page_to_pay_is_used_when_there_is_one()
    {
        var sheet = DocumentSheets.Build(DesignSample.Document(DocumentKind.Invoice, Today), new MailBrand(), null, null, null, "https://in.xero.com/abc");

        Assert.Equal("https://in.xero.com/abc", sheet.PayLink);
        Assert.Equal("View and pay online", sheet.PayLabel);
    }

    [Fact]
    public void Every_preset_draws_every_block_once_on_the_paper_and_clear_of_the_others()
    {
        foreach (var kind in new[] { DocumentKind.Invoice, DocumentKind.Quote })
            foreach (var preset in DesignPresets.All)
            {
                var design = preset.Make(kind);
                var blocks = Places(design, kind).Blocks;

                Assert.Equal(design.Blocks.Select(b => b.Id).Order(), blocks.Select(b => b.Id).Order());
                Assert.All(blocks, b => Assert.True(b.Box.X >= 0 && b.Box.Right <= 595.5 && b.Box.Y >= 0 && b.Box.Bottom <= 842, $"{preset.Name} {b}"));
                foreach (var a in blocks)
                    foreach (var b in blocks.Where(b => b != a))
                        Assert.False(a.Box.X < b.Box.Right - 0.5 && b.Box.X < a.Box.Right - 0.5 && a.Box.Y < b.Box.Bottom - 0.5 && b.Box.Y < a.Box.Bottom - 0.5, $"{preset.Name}: {a} over {b}");
            }
    }

    [Fact]
    public void Many_lines_run_onto_a_second_page_and_nothing_is_lost()
    {
        var places = Places(Classic(), runsOver: true);

        Assert.True(places.Tables.Count >= 2);
        Assert.Contains(places.Blocks, b => b.Id == "totals" && b.Page > 0);
    }

    [Fact]
    public void Terms_longer_than_a_page_and_a_line_longer_than_a_page_run_on()
    {
        var sheet = DesignSample.Sheet(DocumentKind.Invoice, new MailBrand(), DesignEditing.Move(Classic(), "terms", DesignSpot.OwnColumn(5, 1)), Today);
        var words = string.Join("\n", Enumerable.Range(1, 200).Select(n => "Line " + n));

        var (pages, places) = DocumentPdfMaker.Draw(sheet with { Terms = words, Rows = [sheet.Rows[0] with { Description = words }] }, 0.3);

        Assert.True(pages.Count >= 6);
        Assert.True(places.Blocks.Count(b => b.Id == "terms") >= 3);
        Assert.All(places.Blocks, b => Assert.True(b.Box.Bottom <= 842 - 48));
    }

    [Fact]
    public void Where_the_pointer_is_says_where_a_block_would_land()
    {
        var design = Classic();
        var places = Places(design);
        var people = places.Rows.First(r => r.Row == 1);
        var (left, width) = people.Cells[1];
        var middle = people.Box.Y + people.Box.Height / 2;

        Assert.Equal(DesignSpot.OwnRow(1), places.SpotAt(design, DesignBlockKind.Logo, 0, left + width / 2, people.Box.Y + 2));
        Assert.Equal(DesignSpot.OwnRow(2), places.SpotAt(design, DesignBlockKind.Logo, 0, left + width / 2, people.Box.Bottom + 3));
        Assert.Equal(DesignSpot.OwnColumn(1, 1), places.SpotAt(design, DesignBlockKind.Logo, 0, left + 3, middle));
        Assert.Equal(new DesignSpot(1, 1, 1), places.SpotAt(design, DesignBlockKind.Logo, 0, left + width / 2, people.Box.Bottom - 12));
        Assert.True(places.SpotAt(design, DesignBlockKind.Lines, 0, left + width / 2, middle).NewRow);
        Assert.NotNull(places.LineFor(design, DesignSpot.OwnColumn(1, 3), 0));
        Assert.Equal((1, 0), places.EdgeAt(design, 0, DesignPlaces.Middle(people, 0), middle));
        Assert.Equal(((int?)null, 0), places.EdgeAt(design, 0, DesignPlaces.ColumnEdges(design, places.Tables[0].Box)[0], places.Tables[0].Box.Y + 5));
    }

    [Fact]
    public void What_a_client_would_miss_is_said()
    {
        Assert.Empty(DesignEditing.Missing(Classic(), DocumentKind.Invoice));
        Assert.Contains("banking details", Assert.Single(DesignEditing.Missing(DesignEditing.Remove(Classic(), "bank"), DocumentKind.Invoice)), StringComparison.Ordinal);
    }
}
