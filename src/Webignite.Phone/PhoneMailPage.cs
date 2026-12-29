using System.Text.RegularExpressions;

namespace Webignite.Phone;

/// <summary>
/// A mail as the phone's viewer is given it: laid out at the phone's own width with writing of a size to read, as Gmail
/// and Outlook show mail on a phone, instead of as a desktop page made small. Pictures and tables wider than the screen
/// are brought in to fit; a mail that still doesn't fit is shown whole and can be pinched larger.
/// </summary>
public static partial class PhoneMailPage
{
    // Before the mail's own styles, so a mail that sets its own writing keeps it. Pictures and tables are held to the
    // screen whatever the mail says, as a newsletter's 600 dots would otherwise run off the side.
    private const string Head =
        "<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">" +
        "<style>" +
        "html{-webkit-text-size-adjust:100%}" +
        "body{margin:0;padding:12px 14px;font:16px/1.45 system-ui,Roboto,sans-serif;overflow-wrap:anywhere}" +
        "img{max-width:100%!important;height:auto!important}" +
        "table{max-width:100%!important}" +
        "pre{white-space:pre-wrap;font:inherit}" +
        // A mail that locks its page (overflow hidden, a fixed height or place) can't be scrolled at all; Gmail takes no
        // notice of that either. The odd selectors outweigh the mail's own rules, which come after these.
        "html:root:not(#ignis),html:root:not(#ignis) body:not(#ignis){overflow:visible!important;height:auto!important;" +
        "max-height:none!important;position:static!important}" +
        "html:root:not(#ignis),html:root:not(#ignis) *{touch-action:auto!important}" +
        "blockquote{margin:8px 0 8px 4px;padding-left:10px;border-left:3px solid #9aa0a6}" +
        "</style>";

    public static string For(string html)
    {
        ArgumentNullException.ThrowIfNull(html);
        // Inside the mail's own head when it has one, else right after its opening tag, so nothing comes before a doctype.
        if (HeadTag().Match(html) is { Success: true } head)
            return html.Insert(head.Index + head.Length, Head);
        if (HtmlTag().Match(html) is { Success: true } start)
            return html.Insert(start.Index + start.Length, "<head>" + Head + "</head>");
        return Head + html;
    }

    [GeneratedRegex(@"<head(\s[^>]*)?>", RegexOptions.IgnoreCase)]
    private static partial Regex HeadTag();

    [GeneratedRegex(@"<html(\s[^>]*)?>", RegexOptions.IgnoreCase)]
    private static partial Regex HtmlTag();
}
