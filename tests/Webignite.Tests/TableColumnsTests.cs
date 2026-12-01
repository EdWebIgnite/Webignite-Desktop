using Webignite.Core.Layout;

namespace Webignite.Tests;

public sealed class TableColumnsTests
{
    // The invoice list: number, customer (the share), date, status, total, and a chevron that keeps its width.
    private const string Invoices = "150,*,130,130,140,=28";

    [Fact]
    public void A_spec_reads_pixels_shares_fixed_columns_and_least_widths()
    {
        var columns = TableColumns.Parse("150, 2*>200, =28, 40");
        Assert.Equal(new TableColumn(150, false, TableColumns.LeastFixed, true), columns[0]);
        Assert.Equal(new TableColumn(2, true, 200, true), columns[1]);
        Assert.Equal(new TableColumn(28, false, 28, false), columns[2]);
        Assert.Equal(40, columns[3].Least);
    }

    [Fact]
    public void Shares_split_what_the_pixel_columns_leave_by_weight()
    {
        var widths = TableColumns.Widths(TableColumns.Parse("100,*,2*"), 700);
        Assert.Equal([100, 200, 400], widths);
    }

    [Fact]
    public void A_share_is_never_squeezed_below_its_least()
    {
        var widths = TableColumns.Widths(TableColumns.Parse("300,*>150,3*"), 600);
        Assert.Equal(150, widths[1]);
        Assert.Equal(150, widths[2]);
    }

    [Fact]
    public void With_no_width_to_go_on_each_share_takes_its_least()
    {
        var widths = TableColumns.Widths(TableColumns.Parse("100,*"), double.PositiveInfinity);
        Assert.Equal([100, TableColumns.LeastShare], widths);
        Assert.Equal(100 + TableColumns.LeastShare, TableColumns.LeastWidth(TableColumns.Parse("100,*")));
    }

    [Fact]
    public void Dragging_a_pixel_column_wider_takes_the_room_from_the_share()
    {
        var columns = TableColumns.Resize(TableColumns.Parse(Invoices), 2, 180, 1000);
        var widths = TableColumns.Widths(columns, 1000);
        Assert.Equal(180, widths[2]);
        Assert.Equal(1000 - 150 - 180 - 130 - 140 - 28, widths[1]);
    }

    [Fact]
    public void A_pixel_column_stops_where_the_share_would_go_below_its_least()
    {
        var columns = TableColumns.Resize(TableColumns.Parse("100,*"), 0, 900, 400);
        Assert.Equal(400 - TableColumns.LeastShare, TableColumns.Widths(columns, 400)[0]);
    }

    [Fact]
    public void A_column_is_never_dragged_narrower_than_its_least()
    {
        var columns = TableColumns.Resize(TableColumns.Parse(Invoices), 0, 5, 1000);
        Assert.Equal(TableColumns.LeastFixed, columns[0].Size);
    }

    [Fact]
    public void The_only_share_moves_its_divider_by_giving_way_to_the_column_on_its_right()
    {
        var before = TableColumns.Widths(TableColumns.Parse(Invoices), 1000);
        var columns = TableColumns.Resize(TableColumns.Parse(Invoices), 1, before[1] + 40, 1000);
        var after = TableColumns.Widths(columns, 1000);
        Assert.Equal(before[1] + 40, after[1], 3);
        Assert.Equal(before[2] - 40, after[2], 3);
    }

    [Fact]
    public void The_only_share_gives_way_past_a_column_that_keeps_its_width()
    {
        // Expenses: date, paid to (the share), a receipt clip that keeps its width, the amount.
        var spec = TableColumns.Parse("80,*,=110,120,=44");
        var before = TableColumns.Widths(spec, 800);
        var after = TableColumns.Widths(TableColumns.Resize(spec, 1, before[1] + 30, 800), 800);
        Assert.Equal(before[1] + 30, after[1], 3);
        Assert.Equal(110, after[2]);
        Assert.Equal(before[3] - 30, after[3], 3);
    }

    [Fact]
    public void Two_shares_trade_width_between_them()
    {
        var spec = TableColumns.Parse("100,*,*");
        var columns = TableColumns.Resize(spec, 1, 500, 900);
        var widths = TableColumns.Widths(columns, 900);
        Assert.Equal(500, widths[1], 3);
        Assert.Equal(300, widths[2], 3);
        // The split holds as the window changes: the same shares of a wider table.
        var wider = TableColumns.Widths(columns, 1700);
        Assert.Equal(1000, wider[1], 3);
        Assert.Equal(600, wider[2], 3);
    }

    [Fact]
    public void A_fixed_column_does_not_move()
    {
        var spec = TableColumns.Parse(Invoices);
        Assert.Same(spec, TableColumns.Resize(spec, 5, 200, 1000));
    }

    [Fact]
    public void Fitting_makes_the_column_as_wide_as_what_is_in_it()
    {
        var columns = TableColumns.Fit(TableColumns.Parse(Invoices), 0, 96.4, 1000);
        Assert.Equal(97, columns[0].Size);
        var spec = TableColumns.Parse(Invoices);
        Assert.Same(spec, TableColumns.Fit(spec, 0, 0, 1000));
    }

    [Fact]
    public void Widths_are_saved_and_read_back_the_same_whatever_the_region()
    {
        var culture = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            // A region that writes a decimal comma must not change what is stored.
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
            var columns = TableColumns.Resize(TableColumns.Parse("100,*,*"), 1, 500.25, 900);
            var saved = TableColumns.Save(columns);
            Assert.Equal("100,500.25*,299.75*", saved);
            Assert.Equal(columns, TableColumns.Restore("100,*,*", saved));
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = culture;
        }
    }

    [Fact]
    public void Saved_widths_from_other_columns_are_let_go()
    {
        var spec = TableColumns.Parse(Invoices);
        Assert.Equal(spec, TableColumns.Restore(Invoices, "150,1*,130"));
        Assert.Equal(spec, TableColumns.Restore(Invoices, "1*,150,130,130,140,28"));
        Assert.Equal(spec, TableColumns.Restore(Invoices, "abc,1*,130,130,140,28"));
        Assert.Equal(spec, TableColumns.Restore(Invoices, null));
    }

    [Fact]
    public void A_saved_width_keeps_to_the_least_and_a_fixed_column_keeps_its_own()
    {
        var columns = TableColumns.Restore(Invoices, "10,1*,130,130,140,300");
        Assert.Equal(TableColumns.LeastFixed, columns[0].Size);
        Assert.Equal(28, columns[5].Size);
    }
}
