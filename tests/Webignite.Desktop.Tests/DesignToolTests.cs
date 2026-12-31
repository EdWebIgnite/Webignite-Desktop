using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Webignite.Core.People;
using Webignite.Desktop.Controls;
using Webignite.Desktop.ViewModels;
using Webignite.Desktop.Views;

namespace Webignite.Desktop.Tests;

/// <summary>The tool that lays out quotes and invoices: what is dragged, picked, undone and saved.</summary>
public sealed class DesignToolTests
{
    private static string Kinds(DesignToolViewModel tool, int row) =>
        string.Join(" | ", tool.Design.Rows[row].Cells.Select(c => string.Join("+", c.Blocks.Select(b => b.Kind))));

    private static (ToolWindow Window, DesignToolViewModel Tool, DesignCanvas Page) Open(TestApp app)
    {
        var window = new ToolWindow(ToolKind.Design, new ToolsViewModel(app.Services));
        window.Show();
        Settle();
        return (window, window.Tools.Design, window.GetVisualDescendants().OfType<DesignCanvas>().Single());
    }

    private static void Settle()
    {
        for (var i = 0; i < 4; i++)
            Dispatcher.UIThread.RunJobs();
    }

    private static Point On(Window window, DesignCanvas page, string block, double dx = 0, double dy = 0) =>
        page.TranslatePoint(page.MiddleOf(block)!.Value + new Point(dx, dy), window)!.Value;

    private static void Drag(Window window, Point from, Point to)
    {
        window.MouseMove(from);
        window.MouseDown(from, MouseButton.Left);
        window.MouseMove(from + new Point(8, 8), RawInputModifiers.LeftMouseButton);
        window.MouseMove(to, RawInputModifiers.LeftMouseButton);
        window.MouseUp(to, MouseButton.Left);
        Settle();
    }

    [Fact]
    public Task Dragging_a_block_with_the_mouse_moves_it() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var (window, tool, page) = Open(app);

        Drag(window, On(window, page, "logo"), On(window, page, "to", dy: 6));

        Assert.Equal("Title+Number", Kinds(tool, 0));
        Assert.Equal("From | To+Logo | Facts", Kinds(tool, 1));
        Assert.Equal(DesignBlockKind.Logo, tool.Selected?.Kind);
        Assert.False(page.IsDragging);

        tool.UndoCommand.Execute(null);
        Assert.Equal("Logo | Title+Number", Kinds(tool, 0));
        window.Close();
    });

    [Fact]
    public Task Something_new_is_dragged_from_the_list_onto_the_page() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var (window, tool, page) = Open(app);
        var words = window.GetVisualDescendants().OfType<Button>().Single(b => b.DataContext is DesignPart { Kind: DesignBlockKind.Text });

        Drag(window, words.TranslatePoint(new Point(20, 10), window)!.Value, On(window, page, "from", dy: 20));

        Assert.Single(tool.Design.Blocks, b => b.Kind == DesignBlockKind.Text);
        Assert.Equal("From+Text | To | Facts", Kinds(tool, 1));
        window.Close();
    });

    [Fact]
    public Task Dragging_the_edge_between_two_columns_makes_one_wider_in_one_step() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var (window, tool, page) = Open(app);
        tool.Pick("from");
        Settle();
        var before = tool.Design.Rows[1].Cells[0].Share;
        var row = tool.Places.Rows.First(r => r.Row == 1);
        var perPoint = page.MiddleOf("to")!.Value.X - page.MiddleOf("from")!.Value.X;
        var points = tool.Places.Blocks.First(b => b.Id == "to").Box is var to && tool.Places.Blocks.First(b => b.Id == "from").Box is var from
            ? to.X + to.Width / 2 - from.X - from.Width / 2 : 1;
        var edge = On(window, page, "from", dx: (DesignPlaces.Middle(row, 0) - from.X - from.Width / 2) * perPoint / points);

        Drag(window, edge, edge - new Point(60, 0));

        Assert.True(tool.Design.Rows[1].Cells[0].Share < before - 20);
        tool.UndoCommand.Execute(null);
        Assert.Equal(before, tool.Design.Rows[1].Cells[0].Share);
        window.Close();
    });

    [Fact]
    public Task Nothing_is_used_until_it_is_saved_and_closing_keeps_the_changes() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var (window, tool, _) = Open(app);
        tool.PageColours[0].PickCommand.Execute("#AA5500");
        window.Close();
        Assert.NotEqual("#AA5500", app.Services.Settings.DocumentDesigns.For(DocumentKind.Invoice).Accent);

        var again = new DesignToolViewModel(app.Services);
        Assert.True(again.HasChanges);
        Assert.Equal("#AA5500", again.Design.Accent);
        again.SaveCommand.Execute(null);

        Assert.False(again.HasChanges);
        Assert.Empty(app.Services.Settings.DesignDrafts);
        var invoice = app.Add(DocumentKind.Invoice, "Karoo Coffee Roasters", "Website hosting", 450m);
        Assert.Equal("#AA5500", app.Services.SheetOf(invoice).Design!.Accent);
        Assert.NotEqual("#AA5500", app.Services.SheetOf(app.Add(DocumentKind.Quote, "Karoo Coffee Roasters", "Website", 450m)).Design!.Accent);
    });

    [Fact] // B86
    public Task Undoing_back_to_the_saved_design_leaves_nothing_to_save() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var (window, tool, _) = Open(app);
        Assert.False(tool.HasChanges);
        foreach (var block in tool.Design.Blocks.Select(b => b.Id).ToList())
        {
            tool.Pick(block);
            Settle();
        }
        Assert.False(tool.HasChanges); // picking a block changes nothing, whatever its sliders allow
        Assert.False(tool.UndoCommand.CanExecute(null));

        tool.PageColours[0].PickCommand.Execute("#AA5500");
        Assert.True(tool.HasChanges);
        tool.UndoCommand.Execute(null);
        Assert.False(tool.HasChanges);
        Assert.Empty(app.Services.Settings.DesignDrafts);
        window.Close();
    });

    [Fact] // B106
    public Task Esc_puts_back_the_edge_being_dragged() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var (window, tool, page) = Open(app);
        tool.Pick("from");
        Settle();
        var before = tool.Design.Rows[1].Cells[0].Share;
        var row = tool.Places.Rows.First(r => r.Row == 1);
        var (from, to) = (tool.Places.Blocks.First(b => b.Id == "from").Box, tool.Places.Blocks.First(b => b.Id == "to").Box);
        var perPoint = (page.MiddleOf("to")!.Value.X - page.MiddleOf("from")!.Value.X) / (to.X + to.Width / 2 - from.X - from.Width / 2);
        var edge = On(window, page, "from", dx: (DesignPlaces.Middle(row, 0) - from.X - from.Width / 2) * perPoint);
        window.MouseMove(edge);
        window.MouseDown(edge, MouseButton.Left);
        window.MouseMove(edge - new Point(60, 0), RawInputModifiers.LeftMouseButton);
        Assert.True(tool.Design.Rows[1].Cells[0].Share < before - 20);
        window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        window.MouseUp(edge - new Point(60, 0), MouseButton.Left);
        Settle();
        Assert.Equal(before, tool.Design.Rows[1].Cells[0].Share);
        Assert.False(tool.HasChanges);
        window.Close();
    });

    [Fact] // B107
    public Task A_company_lets_go_of_its_own_design() => Ui.Run(() =>
    {
        using var app = new TestApp();
        app.Services.Settings.Companies = new CompanySettings { Companies = [new Company("za", "Karoo Studio", "blue"), new Company("us", "Karoo Inc", "green")] };
        using var tool = new DesignToolViewModel(app.Services);
        tool.Company = tool.Companies.First(c => c.Value == "za");
        Assert.False(tool.HasOwnDesign);
        tool.PageColours[0].PickCommand.Execute("#AA5500");
        tool.SaveCommand.Execute(null);
        Assert.True(tool.HasOwnDesign);
        tool.UseSharedCommand.Execute(null);
        Assert.False(tool.HasOwnDesign || tool.HasChanges);
        Assert.NotEqual("#AA5500", app.Services.Settings.DocumentDesigns.For(DocumentKind.Invoice, "za").Accent);
        tool.UndoCommand.Execute(null);
        Assert.Equal("#AA5500", tool.Design.Accent);
        Assert.True(tool.HasChanges);
    });

    [Fact]
    public Task Typing_is_one_step_to_undo_and_what_is_needed_stays() => Ui.Run(() =>
    {
        using var app = new TestApp();
        using var tool = new DesignToolViewModel(app.Services);
        tool.Pick("title");
        tool.BlockText = "TAX";
        tool.BlockText = "TAX INVOICE";
        tool.UndoCommand.Execute(null);
        Assert.Null(tool.Design.Block("title")!.Text);

        tool.Pick("totals");
        tool.RemoveCommand.Execute(null);
        Assert.True(tool.Design.Has(DesignBlockKind.Totals));
        Assert.Contains("can't come off", tool.Message, StringComparison.Ordinal);
    });

    [Fact]
    public Task A_heading_being_typed_keeps_its_box_and_colours_go_on_and_off() => Ui.Run(() =>
    {
        using var app = new TestApp();
        using var tool = new DesignToolViewModel(app.Services);
        tool.Pick("lines");
        var row = tool.Columns.First(c => c.Kind == DesignColumnKind.Quantity);
        row.Heading = "HOURS";
        Assert.Same(row, tool.Columns.First(c => c.Kind == DesignColumnKind.Quantity));
        Assert.Equal("HOURS", tool.Design.Table.Columns.First(c => c.Kind == DesignColumnKind.Quantity).Heading);

        tool.TableColours[0].IsOn = false;
        Assert.Null(tool.Design.Table.HeadFill);
        tool.TableColours[0].IsOn = true;
        Assert.NotNull(tool.Design.Table.HeadFill);
    });

    [Fact]
    public Task Xeros_PDF_is_swapped_for_the_design_only_when_ticked() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var invoice = app.Add(DocumentKind.Invoice, "Karoo Coffee Roasters", "Website hosting", 450m);
        byte[] xeros = [1, 2, 3];
        Assert.Same(xeros, await app.Services.PdfForXero(invoice, xeros, null));

        using var tool = new DesignToolViewModel(app.Services);
        tool.InsteadOfXero = true;

        var pdf = await app.Services.PdfForXero(invoice, xeros, null);
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdf, 0, 4));
    });
}
