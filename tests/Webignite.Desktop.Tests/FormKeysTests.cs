using Avalonia.Controls;
using Avalonia.Input;
using CommunityToolkit.Mvvm.Input;
using Webignite.Desktop.Controls;
using Webignite.Desktop.ViewModels;
using Webignite.Desktop.Views;

namespace Webignite.Desktop.Tests;

/// <summary>Enter saves and Esc cancels in a small form; Esc closes a tool's window.</summary>
public sealed class FormKeysTests
{
    private static void Press(Control on, Key key) =>
        on.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, Source = on });

    [Fact]
    public Task Enter_in_a_box_saves_Esc_cancels_and_a_box_of_several_lines_keeps_Enter() => Ui.Run(() =>
    {
        var saved = 0;
        var cancelled = 0;
        var name = new TextBox();
        var notes = new TextBox { AcceptsReturn = true };
        var form = new StackPanel { Children = { name, notes } };
        FormKeys.SetEnter(form, new RelayCommand(() => saved++));
        FormKeys.SetEscape(form, new RelayCommand(() => cancelled++));
        var outside = new TextBox();
        var window = new Window { Content = new StackPanel { Children = { form, outside } } };
        window.Show();

        Press(name, Key.Enter);
        Assert.Equal(1, saved);
        Press(notes, Key.Enter);
        Assert.Equal(1, saved);
        Press(name, Key.Escape);
        Assert.Equal(1, cancelled);
        // A box outside the form is not the form's business.
        Press(outside, Key.Enter);
        Assert.Equal(1, saved);
        window.Close();
    });

    [Fact]
    public Task Esc_closes_a_tool_window_but_the_calculator_clears_its_sum_first() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var closed = false;
        var passwords = new ToolWindow(ToolKind.Passwords, new ToolsViewModel(app.Services));
        passwords.Closed += (_, _) => closed = true;
        passwords.Show();
        Press(passwords, Key.Escape);
        Assert.True(closed);

        var tools = new ToolsViewModel(app.Services);
        var calculator = new ToolWindow(ToolKind.Calculator, tools);
        var calculatorClosed = false;
        calculator.Closed += (_, _) => calculatorClosed = true;
        calculator.Show();
        tools.Calculator.Sum = "12 + 30";
        var sum = calculator.View.FindControl<TextBox>("SumBox")!;
        Press(sum, Key.Escape);
        Assert.Equal("", tools.Calculator.Sum);
        Assert.False(calculatorClosed);
        Press(sum, Key.Escape);
        Assert.True(calculatorClosed);
    });
}
