using Avalonia.Input;

namespace Webignite.Phone.Controls;

/// <summary>
/// Keeps a finger from what scrolls or pulls down around a control, while it isn't clear yet that the finger is swiping
/// and while it is. Avalonia has only the one call for that, and it holds until the finger is lifted: a finger that turns
/// out to go up or down has to be given back, or nothing scrolls for it.
/// </summary>
internal static class ScrollHold
{
    public static void Keep(PointerEventArgs e) => e.PreventGestureRecognition();

    /// <summary>From this very movement on, the list and the pull-down see the finger again.</summary>
    public static void GiveBack(PointerEventArgs e)
    {
        if (e.Pointer is Pointer finger)
            finger.IsGestureRecognitionSkipped = false;
    }
}
