namespace Webignite.Desktop.ViewModels;

/// <summary>
/// A page with screens inside it to go back from: a quote open over the list, a client, Mail rules, a Settings
/// section. The back arrow (on the top bar, the side menu or the dock), Esc and the mouse's back button go back from
/// the one open, keeping what was typed the way its own Back or Done does. Only within the page: going back never
/// takes the person to another page. The page says when <see cref="CanGoBack"/> changes, with PropertyChanged.
/// </summary>
public interface IGoesBack
{
    /// <summary>Whether there is somewhere to go back to on the page; the arrow is greyed out when there isn't.</summary>
    bool CanGoBack { get; }

    /// <summary>Goes back one step, saving what was typed first.</summary>
    void GoBack();
}
