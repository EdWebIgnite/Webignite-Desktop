namespace Webignite.Core.Tools;

/// <summary>Which links the app hands to Windows to open.</summary>
public static class WebLinks
{
    /// <summary>
    /// Web pages, mail and phone links, and the Settings pages Ignis itself opens. Anything else (file: and the names
    /// other programs register) could start a program on this PC, and links come from mail and from other PCs too.
    /// </summary>
    public static bool CanOpen(Uri url) => url.IsAbsoluteUri && url.Scheme is "http" or "https" or "mailto" or "tel" or "ms-settings";
}
