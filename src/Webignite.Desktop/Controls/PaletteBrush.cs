using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Webignite.Desktop.Controls;

/// <summary>
/// Colours an icon with a palette brush named by its view model (e.g. "FileIconPdf"), kept in step with the
/// palette as a DynamicResource is, so a row's icon changes colour when the look changes. Null or empty clears it.
/// </summary>
public static class PaletteBrush
{
    public static readonly AttachedProperty<string?> StrokeProperty =
        AvaloniaProperty.RegisterAttached<Icon, string?>("Stroke", typeof(PaletteBrush));

    public static readonly AttachedProperty<string?> FillProperty =
        AvaloniaProperty.RegisterAttached<Icon, string?>("Fill", typeof(PaletteBrush));

    static PaletteBrush()
    {
        StrokeProperty.Changed.AddClassHandler<Icon>((icon, e) => Follow(icon, Icon.ForegroundProperty, e.NewValue as string));
        FillProperty.Changed.AddClassHandler<Icon>((icon, e) => Follow(icon, Icon.FillProperty, e.NewValue as string));
    }

    public static string? GetStroke(Icon icon) => icon.GetValue(StrokeProperty);
    public static void SetStroke(Icon icon, string? value) => icon.SetValue(StrokeProperty, value);
    public static string? GetFill(Icon icon) => icon.GetValue(FillProperty);
    public static void SetFill(Icon icon, string? value) => icon.SetValue(FillProperty, value);

    private static void Follow(Icon icon, StyledProperty<IBrush?> property, string? key)
    {
        if (string.IsNullOrEmpty(key))
        {
            icon.ClearValue(property);
            return;
        }
        icon[!property] = icon.GetResourceObservable(key).ToBinding();
    }
}
