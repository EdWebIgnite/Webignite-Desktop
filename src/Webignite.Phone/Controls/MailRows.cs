using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Webignite.Phone.ViewModels;

namespace Webignite.Phone.Controls;

/// <summary>
/// The rows of a mail list. An ordinary list builds a row anew for every mail that scrolls into view; here a row that
/// has scrolled off is given the next mail instead, so a scroll makes nothing new.
/// </summary>
public sealed class MailRows : ItemsControl
{
    public static readonly StyledProperty<ICommand?> OpenProperty = AvaloniaProperty.Register<MailRows, ICommand?>(nameof(Open));
    public static readonly StyledProperty<ICommand?> SwipedRightProperty = AvaloniaProperty.Register<MailRows, ICommand?>(nameof(SwipedRight));
    public static readonly StyledProperty<ICommand?> SwipedLeftProperty = AvaloniaProperty.Register<MailRows, ICommand?>(nameof(SwipedLeft));

    public ICommand? Open { get => GetValue(OpenProperty); set => SetValue(OpenProperty, value); }
    public ICommand? SwipedRight { get => GetValue(SwipedRightProperty); set => SetValue(SwipedRightProperty, value); }
    public ICommand? SwipedLeft { get => GetValue(SwipedLeftProperty); set => SetValue(SwipedLeftProperty, value); }

    protected override Type StyleKeyOverride => typeof(ItemsControl);

    protected override bool NeedsContainerOverride(object? item, int index, out object? recycleKey)
    {
        recycleKey = typeof(SwipeRow);
        return true;
    }

    protected override Control CreateContainerForItemOverride(object? item, int index, object? recycleKey)
    {
        var line = new MailLine();
        var row = new SwipeRow { Child = line };
        line.Bind(MailLine.IsPressedProperty, row.GetObservable(SwipeRow.IsPressedProperty));
        row.Bind(SwipeRow.TapCommandProperty, this.GetObservable(OpenProperty));
        row.Bind(SwipeRow.SwipedRightProperty, this.GetObservable(SwipedRightProperty));
        row.Bind(SwipeRow.SwipedLeftProperty, this.GetObservable(SwipedLeftProperty));
        return row;
    }

    protected override void PrepareContainerForItemOverride(Control container, object? item, int index)
    {
        if (container is not SwipeRow { Child: MailLine line } row)
            return;
        // Also puts a row back that was still aside from a swipe.
        row.DataContext = item;
        row.Parameter = item;
        line.Row = item as MailRow;
    }

    protected override void ClearContainerForItemOverride(Control container)
    {
        if (container is not SwipeRow { Child: MailLine line } row)
            return;
        row.DataContext = null;
        row.Parameter = null;
        line.Row = null;
    }
}
