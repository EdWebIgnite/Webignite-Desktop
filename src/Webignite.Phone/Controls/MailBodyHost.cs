using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Webignite.Core.Mail;

namespace Webignite.Phone.Controls;

/// <summary>
/// Where a mail's HTML is shown: the phone's built-in viewer (<see cref="IMailViewer"/>), made when this is put on
/// the screen and freed when it leaves. Without a phone (screenshots, tests) the mail's words are shown instead.
/// </summary>
public sealed class MailBodyHost : ContentControl
{
    public static readonly StyledProperty<string?> HtmlProperty = AvaloniaProperty.Register<MailBodyHost, string?>(nameof(Html));

    /// <summary>The person asked for this mail's pictures. Without it the viewer is kept off the network altogether.</summary>
    public static readonly StyledProperty<bool> PicturesProperty = AvaloniaProperty.Register<MailBodyHost, bool>(nameof(Pictures));

    public bool Pictures { get => GetValue(PicturesProperty); set => SetValue(PicturesProperty, value); }

    /// <summary>Set by the app when it starts: what the phone shows HTML in. Null in screenshots and tests.</summary>
    public static Func<IMailViewer>? Viewers { get; set; }

    private IMailViewer? viewer;

    public string? Html { get => GetValue(HtmlProperty); set => SetValue(HtmlProperty, value); }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (Viewers is { } make)
        {
            viewer = make();
            Content = viewer.View;
            Follow();
        }
        Show();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Content = null;
        viewer?.Dispose();
        viewer = null;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == HtmlProperty || change.Property == PicturesProperty)
            Show();
        else if (change.Property == PageHost.MoveProperty)
            Follow();
    }

    // The viewer is painted over Ignis, not by it, so it does itself what its screen is doing.
    private void Follow()
    {
        if (viewer is null)
            return;
        switch (PageHost.GetMove(this))
        {
            case { Arriving: true } move:
                viewer.Arrive(move.X, move.Takes);
                break;
            case { } move:
                viewer.Leave(move.X, move.Takes);
                break;
            default:
                viewer.Rest();
                break;
        }
    }

    private void Show()
    {
        if (Html is not { } html)
            return;
        if (viewer is not null)
            viewer.Show(html, Pictures);
        else if (VisualRoot is not null)
            Content = new SelectableTextBlock { Text = MailHtml.ToText(html), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(16) };
    }
}
