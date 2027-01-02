using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Webignite.Core.Layout;
using Webignite.Desktop.ViewModels;
using Webignite.Desktop.Views;

namespace Webignite.Desktop.Tests;

/// <summary>What My pages on the top bar opens: one page to a row, the one on screen marked, and New page always in view.</summary>
public sealed class MyPagesMenuTests
{
    [Fact]
    public Task Many_pages_scroll_down_and_new_page_stays_in_view() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var client = app.Services.Clients.Add("Fairfield Physio");
        app.Services.Settings.MyPages =
        [
            .. Enumerable.Range(1, 20).Select(i => new MyPage { Id = $"p{i}", Name = $"Page {i} with quite a long name to it" }),
            new MyPage { Id = "f", Name = "Fairfield", ClientId = client.Id },
        ];
        var main = new MainViewModel(app.Services);
        main.OpenMyPage("p18");
        var closed = 0;
        var menu = main.MyPagesMenu(() => closed++);
        Assert.Equal("Page 18 with quite a long name to it", Assert.Single(menu.Rows.OfType<DrawerItem>(), r => r.IsCurrent).Title);
        Assert.Equal(["Fairfield Physio", "Fairfield"], menu.Rows.TakeLast(2).Select(r => r as string ?? ((DrawerItem)r).Title));

        var view = new MyPagesMenuView { DataContext = menu };
        var window = new Window { Content = view, Width = 500, Height = 600 };
        window.Show();
        window.UpdateLayout();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        var scroller = view.GetVisualDescendants().OfType<ScrollViewer>().First();
        Assert.True(scroller.Extent.Height > scroller.Viewport.Height);
        Assert.Equal(scroller.Viewport.Width, scroller.Extent.Width);
        Assert.True(scroller.Offset.Y > 0); // scrolled to the page on screen
        var add = view.GetVisualDescendants().OfType<Button>().Single(b => b.Command == menu.New.OpenCommand);
        Assert.True(add.TranslatePoint(new(0, add.Bounds.Height), view)!.Value.Y <= view.Bounds.Height);

        menu.Rows.OfType<DrawerItem>().Last().OpenCommand.Execute(null);
        Assert.Equal(1, closed);
        Assert.Equal("f", ((MyPagesViewModel)main.Current.Page).Showing);
        window.Close();
    });
}
