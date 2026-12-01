using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace Webignite.Desktop.Controls;

/// <summary>
/// Enter saves and Esc cancels in a small form on a page: set <c>c:FormKeys.Enter="{Binding SaveCommand}"</c> and
/// <c>c:FormKeys.Escape="{Binding CancelCommand}"</c> on the panel holding the form. Only keys pressed inside that
/// panel count, so unlike a button's IsDefault (which hears Enter anywhere in the window) two forms on one page don't
/// catch each other's keys. A box that takes several lines keeps Enter for a new line, a focused button keeps Enter
/// for itself, and an open drop-down keeps both keys.
/// </summary>
public static class FormKeys
{
    public static readonly AttachedProperty<ICommand?> EnterProperty =
        AvaloniaProperty.RegisterAttached<Control, ICommand?>("Enter", typeof(FormKeys));

    public static readonly AttachedProperty<ICommand?> EscapeProperty =
        AvaloniaProperty.RegisterAttached<Control, ICommand?>("Escape", typeof(FormKeys));

    public static ICommand? GetEnter(Control control) => control.GetValue(EnterProperty);
    public static void SetEnter(Control control, ICommand? value) => control.SetValue(EnterProperty, value);
    public static ICommand? GetEscape(Control control) => control.GetValue(EscapeProperty);
    public static void SetEscape(Control control, ICommand? value) => control.SetValue(EscapeProperty, value);

    // Whether the panel already listens, so a panel with both keys listens once.
    private static readonly AttachedProperty<bool> ListeningProperty =
        AvaloniaProperty.RegisterAttached<Control, bool>("Listening", typeof(FormKeys));

    static FormKeys()
    {
        EnterProperty.Changed.AddClassHandler<Control>((control, _) => Listen(control));
        EscapeProperty.Changed.AddClassHandler<Control>((control, _) => Listen(control));
    }

    private static void Listen(Control control)
    {
        if (control.GetValue(ListeningProperty))
            return;
        control.SetValue(ListeningProperty, true);
        control.AddHandler(InputElement.KeyDownEvent, Pressed, RoutingStrategies.Bubble);
    }

    private static void Pressed(object? sender, KeyEventArgs e)
    {
        if (e.Handled || sender is not Control panel || e.KeyModifiers != KeyModifiers.None)
            return;
        var command = e.Key switch
        {
            Key.Enter when Keeps(e.Source) => null,
            Key.Enter => GetEnter(panel),
            Key.Escape when DropDownOpen(e.Source) => null,
            Key.Escape => GetEscape(panel),
            _ => null,
        };
        if (command is null)
            return;
        e.Handled = true;
        if (command.CanExecute(null))
            command.Execute(null);
    }

    // A box of several lines, a button or link (Enter presses it), or a drop-down that is open keeps Enter.
    private static bool Keeps(object? source) => source is TextBox { AcceptsReturn: true } or Button || DropDownOpen(source);

    // The box typed in can be inside a suggestion box, whose list is what Enter and Esc are for while it shows.
    private static bool DropDownOpen(object? source) => source is ComboBox { IsDropDownOpen: true }
        || (source as Control)?.FindAncestorOfType<AutoCompleteBox>(includeSelf: true) is { IsDropDownOpen: true };
}
