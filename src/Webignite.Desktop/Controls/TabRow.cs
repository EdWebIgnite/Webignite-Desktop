using Avalonia.Controls;

namespace Webignite.Desktop.Controls;

/// <summary>
/// A row of tabs inside a page (Styles/Tabs.axaml), with the class "tabs-card" or "tabs-line". A Border of its own
/// type, so the tab styles are only tried on the buttons inside a row of tabs: written for any Border with the
/// class, every button in the app carried a record of each of them, wanted or not.
/// </summary>
public sealed class TabRow : Border;
