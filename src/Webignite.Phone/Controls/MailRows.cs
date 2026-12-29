using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Webignite.Phone.ViewModels;

namespace Webignite.Phone.Controls;

/// <summary>
/// The rows of a mail list. An ordinary list builds a row anew for every mail that scrolls into view; here a row that
/// has scrolled off is given the next mail instead, so a scroll makes nothing new.
/// </summary>
public sealed class MailRows : ItemsControl
{
    public static readonly StyledProperty<ICommand?> OpenProperty = AvaloniaProperty.Register<MailRows, ICommand?>(nameof(Open));
    public static readonly StyledProperty<ICommand?> PickProperty = AvaloniaProperty.Register<MailRows, ICommand?>(nameof(Pick));
    public static readonly StyledProperty<bool> IsPickingProperty = AvaloniaProperty.Register<MailRows, bool>(nameof(IsPicking));
    public static readonly StyledProperty<ICommand?> SwipedRightProperty = AvaloniaProperty.Register<MailRows, ICommand?>(nameof(SwipedRight));
    public static readonly StyledProperty<ICommand?> SwipedLeftProperty = AvaloniaProperty.Register<MailRows, ICommand?>(nameof(SwipedLeft));
    public static readonly StyledProperty<SwipeDoes> RightDoesProperty = AvaloniaProperty.Register<MailRows, SwipeDoes>(nameof(RightDoes));
    public static readonly StyledProperty<SwipeDoes> LeftDoesProperty = AvaloniaProperty.Register<MailRows, SwipeDoes>(nameof(LeftDoes), SwipeDoes.Trash);

    public ICommand? Open { get => GetValue(OpenProperty); set => SetValue(OpenProperty, value); }
    public ICommand? Pick { get => GetValue(PickProperty); set => SetValue(PickProperty, value); }
    public bool IsPicking { get => GetValue(IsPickingProperty); set => SetValue(IsPickingProperty, value); }
    public ICommand? SwipedRight { get => GetValue(SwipedRightProperty); set => SetValue(SwipedRightProperty, value); }
    public ICommand? SwipedLeft { get => GetValue(SwipedLeftProperty); set => SetValue(SwipedLeftProperty, value); }
    public SwipeDoes RightDoes { get => GetValue(RightDoesProperty); set => SetValue(RightDoesProperty, value); }
    public SwipeDoes LeftDoes { get => GetValue(LeftDoesProperty); set => SetValue(LeftDoesProperty, value); }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == OpenProperty || change.Property == PickProperty || change.Property == IsPickingProperty
            || change.Property == SwipedRightProperty || change.Property == SwipedLeftProperty
            || change.Property == RightDoesProperty || change.Property == LeftDoesProperty)
            foreach (var row in GetRealizedContainers().OfType<SwipeRow>())
                Dress(row);
    }

    // What a tap, a hold and a swipe each way do on a row, and what shows under it. While mails are picked rows don't swipe.
    private void Dress(SwipeRow row)
    {
        row.TapCommand = Open;
        row.HoldCommand = Pick;
        row.HoldEdge = 64;
        row.SwipedRight = IsPicking || RightDoes == SwipeDoes.Nothing ? null : SwipedRight;
        row.SwipedLeft = IsPicking || LeftDoes == SwipeDoes.Nothing ? null : SwipedLeft;
        (row.RightStays, row.LeftStays) = (PhoneSwipes.Stays(RightDoes), PhoneSwipes.Stays(LeftDoes));
        var (text, icon, fill) = Look(RightDoes);
        row.RightText = text;
        row.RightIcon = this.FindResource(icon) as Geometry;
        row.Bind(SwipeRow.RightFillProperty, this.GetResourceObservable(fill));
        (text, icon, fill) = Look(LeftDoes);
        row.LeftText = text;
        row.LeftIcon = this.FindResource(icon) as Geometry;
        row.Bind(SwipeRow.LeftFillProperty, this.GetResourceObservable(fill));
    }

    private static (string Text, string Icon, string Fill) Look(SwipeDoes does) => does switch
    {
        SwipeDoes.Archive => ("Archive", "Icon.Archive", "SwipeArchive"),
        SwipeDoes.Trash => ("Trash", "Icon.Trash", "SwipeTrash"),
        SwipeDoes.Read => ("Read or unread", "Icon.MailOpen", "SwipeArchive"),
        SwipeDoes.Flag => ("Flag", "Icon.Flag", "PersonOrange"),
        _ => ("", "Icon.Close", "SwipeTrash"),
    };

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
        Dress(row);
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
