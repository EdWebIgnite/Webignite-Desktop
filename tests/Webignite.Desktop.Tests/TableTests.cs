using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Webignite.Desktop.Controls;

namespace Webignite.Desktop.Tests;

public sealed class TableTests
{
    // A table of two columns that change and a chevron that doesn't, as the invoice list is built.
    private static (Window Window, Border Card, TableHead Head, TableRow[] Rows) Build(string columns = "100,*,=44", string? key = null)
    {
        var head = new TableHead
        {
            Children =
            {
                new TextBlock { Text = "Number", [Grid.ColumnProperty] = 0 },
                new TextBlock { Text = "Total", HorizontalAlignment = HorizontalAlignment.Right, [Grid.ColumnProperty] = 1 },
            },
        };
        var rows = Enumerable.Range(0, 3).Select(i => new TableRow
        {
            Children =
            {
                new TextBlock { Text = "INV-" + new string('0', i * 6), [Grid.ColumnProperty] = 0 },
                new TextBlock { Text = "Bosveld Builders", [Grid.ColumnProperty] = 1 },
            },
        }).ToArray();
        var list = new StackPanel { Children = { new Border { Classes = { "tablehead" }, Child = head } } };
        foreach (var row in rows)
            list.Children.Add(new Border { Classes = { "trow" }, Child = row });
        var card = new Border { Child = list };
        Table.SetColumns(card, columns);
        if (key is not null)
            Table.SetKey(card, key);
        var window = new Window { Width = 600, Height = 400, Content = card };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        return (window, card, head, rows);
    }

    private static double Left(Control child) => child.TranslatePoint(new Point(0, 0), TopLevel.GetTopLevel(child)!)!.Value.X;

    [Fact]
    public async Task Titles_and_cells_share_the_columns()
    {
        await Ui.Run(() =>
        {
            var (window, _, head, rows) = Build();
            Assert.Equal(Left(head.Children[0]), Left(rows[0].Children[0]));
            Assert.Equal(4 + Table.CellInset, Left(rows[0].Children[0]));
            // The title on the right keeps to its column's right edge, the chevron's 44 before the end.
            var right = head.Children[1];
            Assert.Equal(600 - 4 - 44 - Table.CellInset, Left(right) + right.Bounds.Width, 1);
            Assert.Equal(100 + 4 + Table.CellInset, Left(rows[1].Children[1]), 1);
            window.Close();
        });
    }

    [Fact]
    public async Task The_heading_looks_as_the_tables_style_says()
    {
        await Ui.Run(() =>
        {
            var (window, _, head, _) = Build();
            Assert.NotNull(head.DividerBrush);
            Assert.Equal(FontWeight.SemiBold, ((TextBlock)head.Children[0]).FontWeight);
            window.Close();
        });
    }

    [Fact]
    public async Task Dragging_a_divider_moves_the_cells_in_every_row()
    {
        await Ui.Run(() =>
        {
            var (window, card, _, rows) = Build();
            var before = Left(rows[2].Children[1]);
            Table.GetState(card)!.Resize(0, 160, 592);
            window.UpdateLayout();
            Assert.Equal(160 + 4 + Table.CellInset, Left(rows[2].Children[1]), 1);
            Assert.NotEqual(before, Left(rows[2].Children[1]));
            window.Close();
        });
    }

    [Fact]
    public async Task Fitting_a_column_makes_it_as_wide_as_its_widest_cell()
    {
        await Ui.Run(() =>
        {
            var (window, card, head, rows) = Build("60,*,=44");
            var state = Table.GetState(card)!;
            var widest = rows.Max(r => { r.Children[0].Measure(Size.Infinity); return r.Children[0].DesiredSize.Width; });
            state.Fit(0, widest + 2 * Table.CellInset, 592);
            window.UpdateLayout();
            Assert.Equal(Math.Ceiling(widest + 2 * Table.CellInset), state.Columns[0].Size);
            Assert.Equal(widest, rows[2].Children[0].Bounds.Width, 0);
            Assert.NotNull(head);
            window.Close();
        });
    }
}
