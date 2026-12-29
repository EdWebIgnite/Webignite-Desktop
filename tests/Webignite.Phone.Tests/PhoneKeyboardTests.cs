using System.Runtime.CompilerServices;
using System.Xml.Linq;

namespace Webignite.Phone.Tests;

/// <summary>
/// What the boxes for a mailbox and for the PC's code tell the phone's keyboard, read from the screens as written: with
/// nothing said, a keyboard corrects an address as if it were a word, offers a password again later, and shows letters
/// for a port.
/// </summary>
public class PhoneKeyboardTests
{
    private static XElement Box(string view, string bound, [CallerFilePath] string here = "")
    {
        var root = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));
        return XDocument.Load(Path.Combine(root, "src", "Webignite.Phone", "Views", view + ".axaml")).Descendants()
            .Single(e => e.Name.LocalName == "TextBox" && (string?)e.Attribute("Text") == "{Binding " + bound + "}");
    }

    private static string? Hint(XElement box, string name) => (string?)box.Attribute("TextInputOptions." + name);

    [Theory]
    [InlineData("Address", "Email")]
    [InlineData("DisplayName", "Name")]
    [InlineData("Password", "Password")]
    [InlineData("ImapHost", "Url")]
    [InlineData("SmtpHost", "Url")]
    [InlineData("ImapPort", "Digits")]
    [InlineData("SmtpPort", "Digits")]
    public void Typing_in_a_mailbox_each_box_says_what_goes_in_it(string bound, string kind) =>
        Assert.Equal(kind, Hint(Box("TypeMailboxView", bound), "ContentType"));

    [Fact]
    public void An_address_and_a_server_are_never_corrected_like_words()
    {
        foreach (var bound in (string[])["Address", "ImapHost", "SmtpHost"])
            Assert.Equal("False", Hint(Box("TypeMailboxView", bound), "ShowSuggestions"));
    }

    [Fact]
    public void A_password_is_neither_offered_again_nor_learnt_by_the_keyboard()
    {
        var box = Box("TypeMailboxView", "Password");
        Assert.Equal("True", Hint(box, "IsSensitive"));
        Assert.Equal("False", Hint(box, "ShowSuggestions"));
        Assert.NotNull(box.Attribute("PasswordChar"));
    }

    [Theory]
    [InlineData("ScanSignInView")]
    [InlineData("ScanMailboxView")]
    public void The_pcs_code_is_typed_in_capitals_with_nothing_offered(string view)
    {
        var box = Box(view, "Code");
        Assert.Equal("True", Hint(box, "Uppercase"));
        Assert.Equal("False", Hint(box, "ShowSuggestions"));
    }
}
