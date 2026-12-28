using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Views;

/// <summary>Lays out quotes and invoices: what can be added on the left, the page in the middle, what is picked on the right.</summary>
public partial class DesignView : UserControl
{
    private DesignPart? held;
    private Point from;

    public DesignView()
    {
        InitializeComponent();
        // A button keeps the pointer to itself, so its press is watched on the way down to it.
        AddHandler(PointerPressedEvent, Held, RoutingStrategies.Tunnel);
        AddHandler(PointerMovedEvent, Dragged, RoutingStrategies.Tunnel);
        AddHandler(PointerReleasedEvent, (_, _) => held = null, RoutingStrategies.Tunnel);
    }

    private void Held(object? sender, PointerPressedEventArgs e)
    {
        held = e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && (e.Source as Visual)?.FindAncestorOfType<Button>(includeSelf: true) is { DataContext: DesignPart part } ? part : null;
        from = e.GetPosition(this);
    }

    private void Dragged(object? sender, PointerEventArgs e)
    {
        if (held is not { } part || Point.Distance(from, e.GetPosition(this)) < 5)
            return;
        held = null;
        // The page takes the pointer over, so letting go of it lands there and the button isn't clicked.
        Page.StartAdding(part.Kind, e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || DataContext is not DesignToolViewModel tool || !e.KeyModifiers.HasFlag(Here.MainKey))
            return;
        var command = e.Key switch
        {
            Key.Z when e.KeyModifiers.HasFlag(KeyModifiers.Shift) => tool.RedoCommand,
            Key.Z => tool.UndoCommand,
            Key.Y => tool.RedoCommand,
            Key.S => (System.Windows.Input.ICommand)tool.SaveCommand,
            _ => null,
        };
        if (command is null)
            return;
        e.Handled = true;
        if (command.CanExecute(null))
            command.Execute(null);
    }
}
