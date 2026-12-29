using Avalonia.Controls;
using Webignite.Core.Web;
using Webignite.Tools.Web;

namespace Webignite.Desktop.Web;

/// <summary>
/// A browser a web tool draws pages with, alive only while that tool's window is open. On Windows it is the
/// WebView2 the PC already has (<see cref="WebView2Engine"/>), on a Mac its own WebKit (<see cref="MacWebEngine"/>); the screenshot tool, which runs on Linux, hands
/// in a stand-in. Disposing it must shut the browser down and leave no process behind. It is declared here, not
/// in Webignite.Tools, so AppServices can offer one without that library being read at start-up.
/// </summary>
public interface IWebEngine : IDisposable
{
    /// <summary>What the tool's window shows: the page itself.</summary>
    Control View { get; }

    /// <summary>Starts the browser once <see cref="View"/> is in a window. Throws <see cref="WebEngineException"/> in plain words when it can't.</summary>
    Task StartAsync();

    /// <summary>Starts opening a page. <see cref="Opened"/> says how it went.</summary>
    void Open(Uri address);

    /// <summary>A page started loading, from <see cref="Open"/> or a link clicked in the page.</summary>
    event Action<Uri>? Loading;

    /// <summary>A page finished loading, or failed to.</summary>
    event Action<PageOpened>? Opened;

    /// <summary>Calls one of the browser's developer tools methods with its parameters as JSON, and gives its JSON answer.</summary>
    Task<string> DevToolsAsync(string method, string parametersJson);

    /// <summary>Saves the open page as a PDF. False when the browser couldn't.</summary>
    Task<bool> SavePdfAsync(string path, PdfChoices choices);

    /// <summary>The page's title, as soon as it has one. A stand-in may never say.</summary>
    event Action<string>? Titled
    {
        add { }
        remove { }
    }

    /// <summary>A browser shortcut pressed inside the page, such as "Ctrl+W" (<see cref="WebView2Core.Shortcut"/>). A stand-in may never say.</summary>
    event Action<string>? Shortcut
    {
        add { }
        remove { }
    }

    /// <summary>The page went to another address without loading, as sites that are one long script do. A stand-in may never say.</summary>
    event Action<Uri>? Moved
    {
        add { }
        remove { }
    }

    /// <summary>
    /// A page wants a window of its own. Listened for before <see cref="StartAsync"/>; with nobody listening such links
    /// open in the page itself.
    /// </summary>
    event Action<WantedWindow>? WindowWanted
    {
        add { }
        remove { }
    }

    /// <summary>The page is done with the window it asked for, as a sign-in is once it worked.</summary>
    event Action? CloseWanted
    {
        add { }
        remove { }
    }

    /// <summary>A file started downloading, with its name and the page that stays on screen meanwhile.</summary>
    event Action<string, Uri?>? Downloading
    {
        add { }
        remove { }
    }

    /// <summary>A download ended, with where the file is, or null when it didn't work. Only said where the browser doesn't show it itself.</summary>
    event Action<string?>? Downloaded
    {
        add { }
        remove { }
    }

    /// <summary>The page or the whole browser stopped working.</summary>
    event Action<PageTrouble>? Trouble
    {
        add { }
        remove { }
    }

    /// <summary>This one is to be the window a page asked for. Said before <see cref="View"/> is shown; it is refused if that never happens.</summary>
    void BeFor(WantedWindow wanted) => wanted.Refuse();

    /// <summary>Clears what sites kept (cookies, sign-ins, cache), and the passwords it fills in when asked. False when this browser can't.</summary>
    Task<bool> ForgetAsync(bool passwords) => Task.FromResult(false);

    /// <summary>
    /// A step back (-1) or forward (1) through the browser's own history, done straight away. False when this
    /// browser can't, or is at the end, so the caller can go through <see cref="DevToolsAsync"/> instead.
    /// </summary>
    bool Step(int by) => false;

    /// <summary>Loads the page again straight away. False when this browser can't, so the caller can go another way.</summary>
    bool Reload() => false;

    /// <summary>It shows pages but can't save them as a PDF or a picture, so those buttons are left out.</summary>
    bool OnlyShows => false;

    /// <summary>
    /// Shows the page as a device (null for none), drawn at <paramref name="fit"/>. False when this browser is told
    /// through <see cref="DevToolsAsync"/> instead.
    /// </summary>
    bool ShowAs(Device? device, bool sideways, double fit) => false;
}
