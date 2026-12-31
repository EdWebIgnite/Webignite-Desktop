namespace Webignite.Desktop.ViewModels;

/// <summary>
/// A page that can have something open or typed in it (an editor, a mail being written). The app lets an
/// unused page go after a while to free its memory, but never while this says it holds work. A page that
/// needs to tidy up when it is let go (stop a timer, save what was typed) is also IDisposable.
/// </summary>
public interface IHoldsWork
{
    bool HoldsWork { get; }

    /// <summary>
    /// There is something here worth keeping when the page is let go for not being looked at, though it may be closed
    /// without asking: results that take long to find again.
    /// </summary>
    bool WorthKeeping => HoldsWork;

    /// <summary>
    /// Asked when a person closes this tab, window or side: saves what saves itself, as closing the app does. True when
    /// nothing is left that would be lost, so something only open to look at never keeps a tab from closing.
    /// </summary>
    bool ReadyToClose() => !HoldsWork;
}
