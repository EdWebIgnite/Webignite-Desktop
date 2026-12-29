namespace Webignite.Phone.Tests;

public sealed class PhoneMailPageTests
{
    private const string Fits = "width=device-width";

    [Fact]
    public void A_mail_is_laid_out_at_the_phones_width_with_its_pictures_and_tables_held_to_the_screen()
    {
        var page = PhoneMailPage.For("<div>Hi Eddie</div>");

        Assert.Contains(Fits, page, StringComparison.Ordinal);
        Assert.Contains("img{max-width:100%", page, StringComparison.Ordinal);
        Assert.Contains("table{max-width:100%", page, StringComparison.Ordinal);
        Assert.EndsWith("<div>Hi Eddie</div>", page, StringComparison.Ordinal);
    }

    [Fact]
    public void It_goes_inside_the_mails_own_head_before_its_styles_so_those_still_win()
    {
        var page = PhoneMailPage.For("<!DOCTYPE html><HTML lang=\"en\"><Head><style>body{font:12px Arial}</style></head><body>x</body></html>");

        Assert.StartsWith("<!DOCTYPE html><HTML lang=\"en\"><Head><meta name=\"viewport\"", page, StringComparison.Ordinal);
        Assert.True(page.IndexOf(Fits, StringComparison.Ordinal) < page.IndexOf("font:12px Arial", StringComparison.Ordinal));
    }

    [Fact]
    public void A_mail_with_no_head_gets_one_after_its_opening_tag_never_before_a_doctype()
    {
        var page = PhoneMailPage.For("<!doctype html><html><body>x</body></html>");

        Assert.StartsWith("<!doctype html><html><head><meta name=\"viewport\"", page, StringComparison.Ordinal);
        Assert.Contains("</head><body>x</body>", page, StringComparison.Ordinal);
    }
}
