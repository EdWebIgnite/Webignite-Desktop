using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Documents;
using Webignite.Core.Layout;
using Webignite.Desktop.Controls;
using Webignite.Desktop.ViewModels;
using Webignite.Desktop.Views;

namespace Webignite.Desktop.Tests;

/// <summary>Small yes-or-no questions asked in a flyout on their button, and how flyouts and menus open.</summary>
public sealed class ConfirmFlyoutTests
{
    private static Button Asking(Action yes, out Window window)
    {
        var button = new Button { Content = "Remove client" };
        ConfirmFlyout.SetQuestion(button, "Remove this client?");
        ConfirmFlyout.SetDetail(button, "Quotes and invoices stay.");
        ConfirmFlyout.SetYes(button, "Yes, remove the client");
        ConfirmFlyout.SetCommand(button, new RelayCommand(yes));
        window = new Window { Width = 600, Height = 400, Content = new StackPanel { Children = { button } } };
        window.Show();
        return button;
    }

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    [Fact]
    public Task Only_the_yes_runs_it_and_then_the_question_closes() => Ui.Run(() =>
    {
        var done = 0;
        var button = Asking(() => done++, out var window);
        var flyout = Assert.IsType<ConfirmFlyout>(button.Flyout);

        flyout.ShowAt(button);
        Dispatcher.UIThread.RunJobs();
        Assert.True(flyout.IsOpen);
        Assert.Equal(0, done);
        Assert.Equal("Yes, remove the client", flyout.YesButton!.Content);
        var words = window.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();
        Assert.Contains("Remove this client?", words);
        Assert.Contains("Quotes and invoices stay.", words);

        Click(flyout.YesButton);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(1, done);
        Assert.False(flyout.IsOpen);
        window.Close();
    });

    [Fact]
    public Task Esc_or_closing_it_any_other_way_does_nothing() => Ui.Run(() =>
    {
        var done = 0;
        var button = Asking(() => done++, out var window);
        var flyout = (ConfirmFlyout)button.Flyout!;

        flyout.ShowAt(button);
        Dispatcher.UIThread.RunJobs();
        var yes = flyout.YesButton!;
        yes.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape, Source = yes });
        Dispatcher.UIThread.RunJobs();
        Assert.False(flyout.IsOpen);

        flyout.ShowAt(button);
        Dispatcher.UIThread.RunJobs();
        flyout.Hide();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(0, done);
        Assert.Null(flyout.YesButton);
        window.Close();
    });

    [Fact]
    public void A_long_question_is_split_at_its_question_mark()
    {
        Assert.Equal(("Void INV-0001?", "It stays in the list marked void."), ConfirmFlyout.Split("Void INV-0001? It stays in the list marked void.", null));
        Assert.Equal(("Remove this client?", "Quotes stay."), ConfirmFlyout.Split("Remove this client?", "Quotes stay."));
        Assert.Equal(("Remove it?", ""), ConfirmFlyout.Split("Remove it?", null));
    }

    [Fact]
    public Task Void_needs_the_yes_in_its_flyout() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        app.Services.Settings.Documents = app.Services.Settings.Documents with { MakeInWebignite = true };
        var editor = new DocumentEditorViewModel(DocumentKind.Invoice, app.Services, () => { });
        editor.CustomerName = "Bosveld Builders";
        editor.Lines[0].Description = "Website";
        editor.Lines[0].Price = "1000";
        await editor.IssueOnlyCommand.ExecuteAsync(null);
        var window = new Window { Width = 1280, Height = 900, Content = new DocumentEditorView { DataContext = editor } };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        Settlement? Settled() => app.Services.Documents.List(DocumentKind.Invoice).Single().Settled?.As;

        var voidButton = window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "VoidButton");
        Assert.Null(voidButton.Command);
        var flyout = Assert.IsType<ConfirmFlyout>(voidButton.Flyout);
        flyout.ShowAt(voidButton);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Yes, void it", flyout.YesButton!.Content);
        flyout.Hide();
        Dispatcher.UIThread.RunJobs();
        Assert.Null(Settled());

        flyout.ShowAt(voidButton);
        Dispatcher.UIThread.RunJobs();
        Click(flyout.YesButton!);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(Settlement.Voided, Settled());
        window.Close();
    });

    [Fact]
    public Task A_menu_opens_away_from_its_button_and_slides_only_with_full_motion() => Ui.Run(() =>
    {
        var button = new Button { Content = "More", Flyout = new MenuFlyout { Placement = PlacementMode.Top, Items = { new MenuItem { Header = "Open" } } } };
        var window = new Window { Width = 600, Height = 400, Content = new StackPanel { Margin = new Avalonia.Thickness(0, 200, 0, 0), Children = { button } } };
        window.Show();
        // Set here, not through the setting: that follows Windows, which may have animations switched off.
        Moves(window, true);
        button.Flyout!.ShowAt(button);
        Dispatcher.UIThread.RunJobs();
        var menu = window.GetVisualDescendants().OfType<MenuFlyoutPresenter>().Single();
        Assert.Contains("opens-up", menu.Classes);
        Assert.IsType<Avalonia.Media.TranslateTransform>(menu.RenderTransform);
        Assert.DoesNotContain("glass", menu.Classes);
        button.Flyout.Hide();

        var still = new Button { Content = "Still", Flyout = new Flyout { Content = new TextBlock { Text = "Hello" } } };
        var quiet = new Window { Content = still };
        quiet.Show();
        Moves(quiet, false);
        still.Flyout!.ShowAt(still);
        Dispatcher.UIThread.RunJobs();
        var presenter = quiet.GetVisualDescendants().OfType<FlyoutPresenter>().Single();
        Assert.Contains("opens-down", presenter.Classes);
        Assert.Null(presenter.RenderTransform);
        still.Flyout.Hide();
        window.Close();
        quiet.Close();
    });

    private static void Moves(Window window, bool full)
    {
        window.Classes.Set("motion-full", full);
        window.Classes.Set("motion-reduced", false);
    }

    [Fact]
    public void Away_from_Windows_glass_is_never_asked_for()
    {
        if (!OperatingSystem.IsWindows())
            Assert.False(PopupGlass.Ask(WindowsGlass.Conditions()));
    }

    [Fact]
    public void A_menu_line_shows_its_shortcut()
    {
        var items = Menus.Build([new MenuLine("Open", () => { }) { Shortcut = "Enter" }, new MenuLine("Copy", () => { })]);
        Assert.Equal(new KeyGesture(Key.Enter), ((MenuItem)items[0]).InputGesture);
        Assert.Null(((MenuItem)items[1]).InputGesture);
        Assert.Equal("Enter", new ShortcutText().Convert(new KeyGesture(Key.Enter), typeof(string), null, System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal("Ctrl+A", new ShortcutText().Convert(KeyGesture.Parse("Ctrl+A"), typeof(string), null, System.Globalization.CultureInfo.InvariantCulture));
    }
    [Fact]
    public Task More_options_opens_the_whole_menu_when_the_row_was_right_clicked_on_its_text() => Ui.Run(() =>
    {
        var text = new TextBlock { Text = "QU-1022" };
        var menu = new ContextMenu();
        Menus.SetShort(menu, true);
        menu.Items.Add(new MenuItem { Header = "Open" });
        menu.Items.Add(new MenuItem { Header = "Make a copy", Classes = { "extra" } });
        var row = new Button { Content = text, ContextMenu = menu };
        var window = new Window { Width = 600, Height = 400, Content = new StackPanel { Children = { row } } };
        window.Show();

        // A right-click lands on the text, so Avalonia places the menu there and not on the row.
        text.RaiseEvent(new ContextRequestedEventArgs());
        Dispatcher.UIThread.RunJobs();
        Assert.True(menu.IsOpen);
        Assert.Same(row, Menus.AttachedTo(menu));
        var more = menu.Items.OfType<MenuItem>().Single(i => (i.Header as string) == Menus.MoreOptions);

        // A real click closes the menu before More options opens it again.
        more.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        menu.Close();
        Dispatcher.UIThread.RunJobs();

        Assert.True(menu.IsOpen);
        Assert.Equal(["Open", "Make a copy"], menu.Items.OfType<MenuItem>().Select(i => i.Header as string));
        menu.Close();
        window.Close();
    });
}
