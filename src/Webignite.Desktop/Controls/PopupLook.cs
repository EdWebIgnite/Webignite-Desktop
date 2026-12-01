using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Styling;
using Webignite.Core.Layout;

namespace Webignite.Desktop.Controls;

/// <summary>
/// What every flyout and menu does as it opens, as WinUI 3's do (styles in Styles/Flyouts.axaml set
/// <c>c:PopupLook.Opens="True"</c> on FlyoutPresenter, MenuFlyoutPresenter and ContextMenu):
/// <list type="bullet">
/// <item>It is marked with the side it opens towards (<c>opens-down</c>, <c>opens-up</c>, <c>opens-right</c>,
/// <c>opens-left</c>), so the styles leave room for its shadow away from the button and only a small gap next to it.</item>
/// <item>It fades in and slides 8 pixels away from the button over 200 ms with WinUI's decelerate curve; with
/// reduced motion it only fades, quicker, and with motion off it simply appears.</item>
/// <item>On Windows 11, with Transparency effects on, its window asks for acrylic blur and, only if Windows grants
/// it, takes the class <c>glass</c> (a see-through tint over the blur) and Windows' own rounded corners and
/// shadow. Anywhere else, or if the blur isn't granted, it keeps the solid surface.</item>
/// </list>
/// Nothing runs until the first pop-up opens: the handler is set up then, by the style.
/// </summary>
public static class PopupLook
{
    public static readonly AttachedProperty<bool> OpensProperty =
        AvaloniaProperty.RegisterAttached<Control, bool>("Opens", typeof(PopupLook));

    private static readonly string[] Sides = ["opens-down", "opens-up", "opens-right", "opens-left"];

    /// <summary>WinUI's decelerate curve for things coming on screen.</summary>
    private static readonly SplineEasing Decelerate = new(0.1, 0.9, 0.2, 1);

    static PopupLook() => OpensProperty.Changed.AddClassHandler<Control>((control, e) =>
    {
        control.AttachedToVisualTree -= Opened;
        if (e.NewValue is true)
            control.AttachedToVisualTree += Opened;
    });

    public static bool GetOpens(Control control) => control.GetValue(OpensProperty);

    public static void SetOpens(Control control, bool value) => control.SetValue(OpensProperty, value);

    /// <summary>The side a pop-up placed this way opens towards, away from what it hangs from.</summary>
    public static string Side(PlacementMode placement) => placement switch
    {
        PlacementMode.Top or PlacementMode.TopEdgeAlignedLeft or PlacementMode.TopEdgeAlignedRight => "opens-up",
        PlacementMode.Right or PlacementMode.RightEdgeAlignedTop or PlacementMode.RightEdgeAlignedBottom => "opens-right",
        PlacementMode.Left or PlacementMode.LeftEdgeAlignedTop or PlacementMode.LeftEdgeAlignedBottom => "opens-left",
        _ => "opens-down",
    };

    private static void Opened(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (sender is not Control control)
            return;
        var popup = control.Parent as Popup ?? control.FindLogicalAncestorOfType<Popup>();
        var placement = popup?.Placement ?? (control as ContextMenu)?.Placement ?? PlacementMode.Bottom;
        var side = Side(placement);
        foreach (var name in Sides)
            control.Classes.Set(name, name == side);
        Glass(control);
        Play(control, side);
    }

    // Fades in and slides from the button's side, as far as the window's Motion setting allows. The popup has a window
    // of its own on Windows, so the setting is read from the window it belongs to.
    private static void Play(Control control, string side)
    {
        var window = control.FindLogicalAncestorOfType<Window>() ?? TopLevel.GetTopLevel(control) as Window;
        if (window is null)
            return;
        var full = window.Classes.Contains("motion-full");
        if (!full && !window.Classes.Contains("motion-reduced"))
            return;
        var animation = new Animation
        {
            Duration = TimeSpan.FromMilliseconds(full ? 200 : 100),
            Easing = Decelerate,
            // The last frame is how the pop-up is anyway, so nothing need hold on once it has run.
            FillMode = FillMode.None,
            Children =
            {
                new KeyFrame { Cue = new Cue(0), Setters = { new Setter(Visual.OpacityProperty, 0d) } },
                new KeyFrame { Cue = new Cue(1), Setters = { new Setter(Visual.OpacityProperty, 1d) } },
            },
        };
        if (full)
        {
            var (property, from) = side switch
            {
                "opens-up" => (TranslateTransform.YProperty, 8d),
                "opens-right" => (TranslateTransform.XProperty, -8d),
                "opens-left" => (TranslateTransform.XProperty, 8d),
                _ => (TranslateTransform.YProperty, -8d),
            };
            control.RenderTransform ??= new TranslateTransform();
            animation.Children[0].Setters.Add(new Setter(property, from));
            animation.Children[1].Setters.Add(new Setter(property, 0d));
        }
        animation.RunAsync(control).Forget("Opening a menu");
    }

    // Frosted glass, only where Windows can draw it well and grants it. A pop-up drawn inside the window (as in
    // Snapshot and the tests) has no window of its own to blur behind, so it keeps the solid surface.
    private static void Glass(Control control)
    {
        control.Classes.Set("glass", false);
        if (control.Classes.Contains("dockpop") || TopLevel.GetTopLevel(control) is not PopupRoot root || !PopupGlass.Ask(WindowsGlass.Conditions()))
            return;
        var before = root.TransparencyLevelHint;
        root.TransparencyLevelHint = [WindowTransparencyLevel.AcrylicBlur];
        if (root.ActualTransparencyLevel != WindowTransparencyLevel.AcrylicBlur)
        {
            root.TransparencyLevelHint = before;
            return;
        }
        root.Background = null;
        WindowsGlass.RoundCorners(root);
        control.Classes.Set("glass", true);
    }
}

/// <summary>Windows' own settings that frosted glass depends on, and its rounded pop-up corners.</summary>
public static class WindowsGlass
{
    private const uint GetPowerSaver = 1;
    private const int CornerPreference = 33;
    private const int Round = 2;

    [StructLayout(LayoutKind.Sequential)]
    private struct PowerStatus
    {
        public byte AcLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public int BatteryLifeTime;
        public int BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemPowerStatus(out PowerStatus status);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    /// <summary>The PC as it is now. Read each time a pop-up opens, so a change in Windows counts at once.</summary>
    public static GlassConditions Conditions()
    {
        if (!OperatingSystem.IsWindows())
            return new GlassConditions(false, 0, false, false, false);
        var contrast = Application.Current?.PlatformSettings?.GetColorValues().ContrastPreference == ColorContrastPreference.High;
        return new GlassConditions(true, Environment.OSVersion.Version.Build, TransparencyEffects(), EnergySaver(), contrast);
    }

    // Personalisation, Colours, Transparency effects. Missing means on, as Windows starts.
    private static bool TransparencyEffects()
    {
        if (!OperatingSystem.IsWindows())
            return false;
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("EnableTransparency") is not int value || value != 0;
        }
        catch (System.Security.SecurityException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool EnergySaver() => GetSystemPowerStatus(out var status) && status.SystemStatusFlag == GetPowerSaver;

    /// <summary>Asks Windows 11 to round the pop-up's window, which also gives it Windows' own border and shadow.</summary>
    public static void RoundCorners(TopLevel popup)
    {
        if (!OperatingSystem.IsWindows() || popup.TryGetPlatformHandle()?.Handle is not { } handle || handle == IntPtr.Zero)
            return;
        var round = Round;
        if (DwmSetWindowAttribute(handle, CornerPreference, ref round, sizeof(int)) != 0)
            Webignite.Data.AppLog.Write("Windows didn't round a menu's corners.");
    }
}
