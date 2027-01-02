namespace Webignite.Desktop.ViewModels;

/// <summary>
/// A page where more than one thing can be open, so the back arrow can go back to just that: a client, an invoice, a
/// project's Timeline, a mail. The page says what is open as a short text only it reads; "" is the page with nothing
/// open. What is open inside something else is named after it with a slash ("client/quote"). The trail itself is kept by
/// the main window (<see cref="MainViewModel.StepBack"/>), which looks again whenever the page says something changed.
/// </summary>
public interface IHasSpot
{
    string Spot { get; }

    /// <summary>
    /// Shows it again, keeping what was typed in whatever is open now. False when it can't: it was deleted, or was
    /// never saved.
    /// </summary>
    bool ShowSpot(string spot);
}
