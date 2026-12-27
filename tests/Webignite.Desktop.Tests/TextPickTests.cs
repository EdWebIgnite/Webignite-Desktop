using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Webignite.Desktop.Controls;

namespace Webignite.Desktop.Tests;

public sealed class TextPickTests
{
    private static Window Show(params Control[] parts)
    {
        var list = new StackPanel { Margin = new Thickness(20), Spacing = 10, Background = Brushes.Transparent };
        list.Children.AddRange(parts);
        var window = new Window { Width = 600, Height = 400, Content = list };
        window.Show();
        Settle(window);
        return window;
    }

    private static void Settle(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
    }

    // Just inside the text's left edge, a number of pixels along.
    private static Point In(Control text, double x) => text.TranslatePoint(new Point(x, text.Bounds.Height / 2), TopLevel.GetTopLevel(text)!)!.Value;

    private static void Drag(Window window, Point from, Point to)
    {
        window.MouseMove(from);
        window.MouseDown(from, MouseButton.Left);
        for (var step = 1; step <= 5; step++)
            window.MouseMove(from + (to - from) * (step / 5.0), RawInputModifiers.LeftMouseButton);
        window.MouseUp(to, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    private static string? Copied(Window window)
    {
        window.KeyPress(Key.C, Here.IsMac ? RawInputModifiers.Meta : RawInputModifiers.Control, PhysicalKey.C, "c");
        Dispatcher.UIThread.RunJobs();
        return window.Clipboard!.TryGetTextAsync().GetAwaiter().GetResult();
    }

    [Fact]
    public async Task Dragging_over_a_text_picks_it_and_Ctrl_C_copies_it()
    {
        await Ui.Run(() =>
        {
            var subject = new TextBlock { Text = "Re: Quote QU-1022", HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left };
            var window = Show(subject);
            Drag(window, In(subject, 1), In(subject, subject.Bounds.Width - 1));
            Assert.Equal("Re: Quote QU-1022", TextPick.Picked);
            Assert.Equal("Re: Quote QU-1022", Copied(window));

            // A press elsewhere lets it go.
            window.MouseDown(new Point(300, 300), MouseButton.Left);
            window.MouseUp(new Point(300, 300), MouseButton.Left);
            Assert.Equal("", TextPick.Picked);
            window.Close();
        });
    }

    [Fact]
    public async Task Two_clicks_pick_a_word_and_three_all_of_it()
    {
        await Ui.Run(() =>
        {
            var subject = new TextBlock { Text = "QU-1022 for Bosveld", HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left };
            var window = Show(subject);
            var at = In(subject, 6);
            void Click()
            {
                window.MouseDown(at, MouseButton.Left);
                window.MouseUp(at, MouseButton.Left);
            }
            Click();
            Assert.Equal("", TextPick.Picked);
            Click();
            Assert.Equal("QU-1022", TextPick.Picked);
            Click();
            Assert.Equal("QU-1022 for Bosveld", TextPick.Picked);
            window.Close();
        });
    }

    [Fact]
    public async Task A_text_cut_short_with_dots_copies_whole()
    {
        await Ui.Run(() =>
        {
            const string words = "A long subject about the new website, the hosting and the two domains that go with it";
            var subject = new TextBlock { Text = words, Width = 160, TextTrimming = TextTrimming.CharacterEllipsis, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left };
            var window = Show(subject);
            Drag(window, In(subject, 1), In(subject, 159));
            Assert.Equal(words, TextPick.Picked);
            window.Close();
        });
    }

    [Fact]
    public async Task A_row_still_opens_with_a_click_and_a_drag_only_picks_its_words()
    {
        await Ui.Run(() =>
        {
            var opened = 0;
            var name = new TextBlock { Text = "Bosveld Builders" };
            var row = new Button { Classes = { "trow" }, Content = name };
            row.Click += (_, _) => opened++;
            var window = Show(row);
            Drag(window, In(name, 1), In(name, name.Bounds.Width - 1));
            Assert.Equal("Bosveld Builders", TextPick.Picked);
            Assert.Equal(0, opened);

            window.MouseDown(In(name, 20), MouseButton.Left);
            window.MouseUp(In(name, 20), MouseButton.Left);
            Assert.Equal(1, opened);
            Assert.Equal("", TextPick.Picked);
            window.Close();
        });
    }

    [Fact]
    public async Task The_words_of_buttons_tick_boxes_menus_and_choices_are_left_alone()
    {
        await Ui.Run(() =>
        {
            var clicks = 0;
            var button = new Button { Content = new TextBlock { Text = "Send the invoice" } };
            button.Click += (_, _) => clicks++;
            var tick = new CheckBox { Content = new TextBlock { Text = "Remember this" } };
            var choice = new ListBox { ItemsSource = Enumerable.Range(1, 2) };
            var off = new TextBlock { Text = "Dragged by hand" };
            TextPick.SetOff(off, true);
            var window = Show(button, tick, choice, off);
            foreach (var text in window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).ToList())
            {
                Assert.False(TextPick.Look(text).Can, text.Text);
                Drag(window, In(text, 1), In(text, text.Bounds.Width - 1));
                Assert.Equal("", TextPick.Picked);
            }
            Assert.Equal(1, clicks);
            window.Close();
        });
    }

    [Fact]
    public async Task A_right_click_on_picked_words_is_for_copying_them_and_elsewhere_for_the_page()
    {
        await Ui.Run(() =>
        {
            var asked = 0;
            var subject = new TextBlock { Text = "Re: Quote QU-1022", HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left };
            var window = Show(subject);
            // As the mail's header, which has a menu of its own.
            ((StackPanel)window.Content!).ContextRequested += (_, e) =>
            {
                asked++;
                e.Handled = true;
            };
            void RightClick()
            {
                window.MouseDown(In(subject, 5), MouseButton.Right);
                window.MouseUp(In(subject, 5), MouseButton.Right);
                Dispatcher.UIThread.RunJobs();
            }
            RightClick();
            Assert.Equal(1, asked);
            TextPick.PickAll(subject);
            RightClick();
            Assert.Equal(1, asked);
            Assert.Equal("Re: Quote QU-1022", TextPick.Picked);
            window.Close();
        });
    }

    [Fact]
    public async Task What_was_picked_goes_when_the_text_changes_or_leaves()
    {
        await Ui.Run(() =>
        {
            var subject = new TextBlock { Text = "First mail" };
            var window = Show(subject);
            TextPick.PickAll(subject);
            Assert.Equal("First mail", TextPick.Picked);
            subject.Text = "Second mail";
            Assert.Equal("", TextPick.Picked);
            TextPick.PickAll(subject);
            ((StackPanel)window.Content!).Children.Clear();
            Settle(window);
            Assert.Equal("", TextPick.Picked);
            window.Close();
        });
    }
}
