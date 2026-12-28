namespace Webignite.Core.Web;

/// <summary>
/// A page asked for a window of its own: a link meant for a new tab, or a sign-in that opens in a small window and
/// goes back to the page when it is done. The new window has to be handed to the page that asked (each browser does
/// that its own way), or the two can't talk to each other.
/// </summary>
public abstract class WantedWindow(Uri? address)
{
    /// <summary>What it will show. Null or about:blank when the page fills it in itself.</summary>
    public Uri? Address { get; } = address;

    /// <summary>No window is coming. Does nothing once one was given.</summary>
    public abstract void Refuse();
}

/// <summary>What can go wrong with a page after it opened.</summary>
public enum PageTrouble
{
    /// <summary>The page's own process ended. Loading it again starts another.</summary>
    Stopped,

    /// <summary>The page is busy and answers nothing.</summary>
    NotAnswering,

    /// <summary>The whole browser ended, and every tab with it. It has to be started again.</summary>
    BrowserGone,
}
