using System.Globalization;
using Avalonia.Controls.Converters;
using Avalonia.Data.Converters;
using Avalonia.Input;

namespace Webignite.Desktop.Controls;

/// <summary>
/// A menu line's shortcut as Windows writes it ("Ctrl+A", "Enter"), for the grey column on the right of a menu.
/// Avalonia's own text calls Enter "Return", as a Mac does.
/// </summary>
public sealed class ShortcutText : IValueConverter
{
    private static readonly PlatformKeyGestureConverter Platform = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is KeyGesture gesture && Platform.Convert(gesture, targetType, parameter, culture) is string text
            ? (OperatingSystem.IsMacOS() ? text : text.Replace("Return", "Enter", StringComparison.Ordinal))
            : null;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}
