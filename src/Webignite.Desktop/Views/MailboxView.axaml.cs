using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Webignite.Desktop.Controls;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Views;

/// <summary>
/// A mailbox on a client's page or on My pages. With room, the open mail stands beside the list; in a narrow place, or
/// inside the client page's folding rows (<see cref="ListOnly"/>), it takes the list's place, with Back above it.
/// </summary>
public partial class MailboxView : UserControl
{
    private const double RoomForBoth = 760;

    /// <summary>The open mail never goes beside the list, however wide the place is.</summary>
    public static readonly StyledProperty<bool> ListOnlyProperty = AvaloniaProperty.Register<MailboxView, bool>(nameof(ListOnly));

    public MailboxView()
    {
        InitializeComponent();
        Looks.Attach(this, "Mail");
        MailList.Attach(Rows, () => Box?.Mail);
        Rows.AddHandler(ScrollViewer.ScrollChangedEvent, Scrolled);
        Rows.Tapped += RowTapped;
        Rows.AddHandler(KeyDownEvent, RowKey, RoutingStrategies.Tunnel);
        var scopes = new FreshMenu { Placement = PlacementMode.BottomEdgeAlignedLeft };
        scopes.Filling += (_, _) =>
        {
            scopes.Items.Clear();
            if (Box?.Picks is { } picks)
                MailMenu.Fill(scopes.Items, picks());
        };
        ScopeButton.Flyout = scopes;
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, MailOver);
        AddHandler(DragDrop.DragLeaveEvent, (_, _) => Over(false));
        AddHandler(DragDrop.DropEvent, MailDropped);
    }

    public bool ListOnly { get => GetValue(ListOnlyProperty); set => SetValue(ListOnlyProperty, value); }

    private MailboxViewModel? Box => DataContext as MailboxViewModel;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (Box is not { } box)
            return;
        MailList.HandIn(this, box.Mail, Rows);
        Arrange(Bounds.Width);
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        Arrange(e.NewSize.Width);
    }

    private void Arrange(double width)
    {
        if (width <= 0)
            return;
        var beside = !ListOnly && width >= RoomForBoth;
        if (Box is { } box)
            box.Beside = beside;
        if (Parts.ColumnDefinitions.Count == (beside ? 2 : 0) && Parts.Tag is not null)
            return;
        Parts.Tag = this; // arranged once
        Parts.ColumnDefinitions = beside ? new ColumnDefinitions("2*,3*") : [];
        Grid.SetColumn(OpenPart, beside ? 1 : 0);
        ListPart.Margin = beside ? new Thickness(0, 0, 12, 0) : default;
        OpenPart.BorderThickness = beside ? new Thickness(1, 0, 0, 0) : default;
        OpenPart.Padding = beside ? new Thickness(12, 0, 0, 0) : default;
    }

    // Near the end of the list, the next part of it is read.
    private void Scrolled(object? sender, ScrollChangedEventArgs e)
    {
        if (e.Source is ScrollViewer { Offset.Y: > 0 } scroll && scroll.Offset.Y + scroll.Viewport.Height > scroll.Extent.Height - 300)
            Box?.More();
    }

    // With no room beside the list, a mail opens on a click let go or Enter, so a drag or a right-click doesn't take the list away.
    private void RowTapped(object? sender, TappedEventArgs e)
    {
        if (e.KeyModifiers == KeyModifiers.None && (e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext is MailRowViewModel row)
            Box?.OpenInPlace(row);
    }

    private void RowKey(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || Box is not { Beside: false } box || box.Mail.PickedRows is not [var row])
            return;
        box.OpenInPlace(row);
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || e.Key != Key.Escape || Box is not { ShowBack: true } box)
            return;
        box.BackCommand.Execute(null);
        Rows.Focus();
        e.Handled = true;
    }

    // Mail dropped on a project's mailbox is filed under the project.

    private void MailOver(object? sender, DragEventArgs e)
    {
        var ok = Box is { TakesDrops: true } && MailList.Dragged(e) is not null;
        if (MailList.Dragged(e) is null)
            return;
        e.DragEffects = ok ? DragDropEffects.Move : DragDropEffects.None;
        Over(ok);
        e.Handled = true;
    }

    private void Over(bool over)
    {
        if (Box is { } box)
            box.IsDropTarget = over;
    }

    private void MailDropped(object? sender, DragEventArgs e)
    {
        Over(false);
        if (Box is not { TakesDrops: true } box || MailList.Dragged(e) is not { } drag)
            return;
        e.Handled = true;
        box.File(drag.Mail).Forget("Filing mail under a project", tell: true);
    }
}
