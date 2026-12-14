using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Webignite.Desktop.Controls;

/// <summary>
/// A small yes-or-no question asked in a flyout on the button that needs it, as WinUI does ("Empty cart": "All items
/// will be removed. Do you want to continue?" "Yes, empty my cart"). Put it on the button instead of a Command:
/// <code>
/// &lt;Button Content="Remove client"
///         c:ConfirmFlyout.Question="Remove this client?"
///         c:ConfirmFlyout.Detail="Quotes and invoices stay."
///         c:ConfirmFlyout.Yes="Yes, remove the client"
///         c:ConfirmFlyout.Command="{Binding DeleteCommand}" /&gt;
/// </code>
/// Clicking the button opens the question; only the "Yes, ..." button runs the command. Esc, a click anywhere else or
/// the button again closes it and nothing happens. The question is made each time it opens, from what is bound then,
/// so nothing is held while it is shut.
/// </summary>
public sealed class ConfirmFlyout : Flyout
{
    public static readonly AttachedProperty<string?> QuestionProperty =
        AvaloniaProperty.RegisterAttached<Button, string?>("Question", typeof(ConfirmFlyout));

    public static readonly AttachedProperty<string?> DetailProperty =
        AvaloniaProperty.RegisterAttached<Button, string?>("Detail", typeof(ConfirmFlyout));

    public static readonly AttachedProperty<string?> YesProperty =
        AvaloniaProperty.RegisterAttached<Button, string?>("Yes", typeof(ConfirmFlyout));

    public static readonly AttachedProperty<ICommand?> CommandProperty =
        AvaloniaProperty.RegisterAttached<Button, ICommand?>("Command", typeof(ConfirmFlyout));

    public static readonly AttachedProperty<object?> CommandParameterProperty =
        AvaloniaProperty.RegisterAttached<Button, object?>("CommandParameter", typeof(ConfirmFlyout));

    static ConfirmFlyout() => CommandProperty.Changed.AddClassHandler<Button>((button, e) =>
    {
        if (e.NewValue is not null && button.Flyout is not ConfirmFlyout)
            button.Flyout = new ConfirmFlyout();
    });

    public static string? GetQuestion(Button button) => button.GetValue(QuestionProperty);
    public static void SetQuestion(Button button, string? value) => button.SetValue(QuestionProperty, value);
    public static string? GetDetail(Button button) => button.GetValue(DetailProperty);
    public static void SetDetail(Button button, string? value) => button.SetValue(DetailProperty, value);
    public static string? GetYes(Button button) => button.GetValue(YesProperty);
    public static void SetYes(Button button, string? value) => button.SetValue(YesProperty, value);
    public static ICommand? GetCommand(Button button) => button.GetValue(CommandProperty);
    public static void SetCommand(Button button, ICommand? value) => button.SetValue(CommandProperty, value);
    public static object? GetCommandParameter(Button button) => button.GetValue(CommandParameterProperty);
    public static void SetCommandParameter(Button button, object? value) => button.SetValue(CommandParameterProperty, value);

    /// <summary>The "Yes, ..." button while the question is open, for the tests and Snapshot.</summary>
    public Button? YesButton { get; private set; }

    public ConfirmFlyout()
    {
        Placement = PlacementMode.BottomEdgeAlignedLeft;
        Opened += (_, _) => YesButton?.Focus();
        Closed += (_, _) =>
        {
            Content = null;
            YesButton = null;
        };
    }

    // Set by Ask: the question for one showing, where there is no button to carry it (a right-click menu's item).
    private (string Question, string? Detail, string Yes, ICommand Command, object? Parameter)? given;

    /// <summary>
    /// Asks the question beside <paramref name="target"/>, for a menu item that needs a yes (its menu has closed by
    /// then, so the question can't sit on it). Only the yes runs <paramref name="command"/>.
    /// </summary>
    public static void Ask(Control target, string question, string yes, ICommand command, object? parameter, string? detail = null) =>
        new ConfirmFlyout { given = (question, detail, yes, command, parameter) }.ShowAt(target);

    protected override bool ShowAtCore(Control placementTarget, bool showAtPointer = false)
    {
        var ask = given ?? (placementTarget is Button button && GetCommand(button) is { } command
            ? (GetQuestion(button) ?? "", GetDetail(button), GetYes(button) ?? "Yes", command, GetCommandParameter(button))
            : null);
        if (ask is not { } it)
            return false;
        var yes = new Button { Classes = { "primary" }, Content = it.Yes, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left };
        yes.Click += (_, e) => Answer(e, it.Command, it.Parameter);
        var (asked, detail) = Split(it.Question, it.Detail);
        var question = new StackPanel { Classes = { "confirm" } };
        question.Children.Add(new TextBlock { Classes = { "question" }, Text = asked });
        if (detail.Length > 0)
            question.Children.Add(new TextBlock { Classes = { "detail" }, Text = detail });
        question.Children.Add(yes);
        YesButton = yes;
        Content = question;
        return base.ShowAtCore(placementTarget, showAtPointer);
    }

    /// <summary>
    /// The question in bold and what follows it in grey: the detail given, or else whatever comes after the first
    /// question mark ("Void INV-0107? It stays in Xero marked void..." asks "Void INV-0107?").
    /// </summary>
    public static (string Question, string Detail) Split(string question, string? detail)
    {
        if (detail is not null)
            return (question, detail);
        var at = question.IndexOf("? ", StringComparison.Ordinal);
        return at > 0 ? (question[..(at + 1)], question[(at + 2)..].Trim()) : (question, "");
    }

    // The yes: the question closes first, so whatever the command shows next isn't behind it.
    private void Answer(RoutedEventArgs e, ICommand command, object? parameter)
    {
        e.Handled = true;
        Hide();
        if (command.CanExecute(parameter))
            command.Execute(parameter);
    }
}
