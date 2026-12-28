using Webignite.Core.Mail;

namespace Webignite.Tests;

/// <summary>Mail laid out the way mail builders do it, made into rows and cells the viewer draws.</summary>
public class MailBoxesTests
{
    private const string TableCell = "display:table-cell";

    private static int Count(string html, string part) => html.Split(part).Length - 1;

    [Fact]
    public void A_box_dressed_as_a_table_gets_the_row_its_cells_were_missing()
    {
        // The viewer looks for rows, found none, and drew nothing: the mail was blank.
        var tidy = MailTidy.Tidy("<div style=\"display:table;width:100%\"><div style=\"display:table-cell\">Hello</div></div>");
        Assert.Equal("<div style=\"width:100%;display:table\"><div style=\"display:table-row\"><div style=\"display:table-cell;vertical-align:top\">Hello</div></div></div>", tidy);
        Assert.Contains("display:table-row", MailTidy.Tidy("<div><div style=\"display:table-cell\">Alone</div></div>"));
    }

    [Fact]
    public void Columns_side_by_side_become_one_row()
    {
        const string column = "<div class=\"half\" style=\"display:inline-block;width:100%\"><table><tr><td>Words</td></tr></table></div>";
        const string sheet = "<style>@media only screen and (min-width:480px){.half{width:50% !important}}</style>";
        var tidy = MailTidy.Tidy(sheet + "<div style=\"font-size:0\">" + column + column + "</div>");
        Assert.Equal(1, Count(tidy, "display:table-row"));
        Assert.Equal(2, Count(tidy, TableCell));
        Assert.Equal(2, Count(tidy, "width:50%"));
        Assert.DoesNotContain("inline-block", tidy);
        // On its own each is as wide as the mail, so they stay under each other.
        Assert.DoesNotContain("table-row", MailTidy.Tidy("<div>" + column + column + "</div>"));
    }

    [Theory]
    [InlineData("<table align=\"left\" width=\"300\"><tr><td>One</td></tr></table><table align=\"right\" width=\"300\"><tr><td>Two</td></tr></table>")]
    [InlineData("<div style=\"float:right\">Two</div><div style=\"float:left\">One</div>")]
    [InlineData("<div style=\"display:flex;justify-content:space-between\"><span>One</span><b>Two</b></div>")]
    public void Other_ways_of_standing_beside_each_other_become_a_row_too(string html)
    {
        var tidy = MailTidy.Tidy("<div>" + html + "</div>");
        Assert.Contains(TableCell, tidy);
        Assert.True(tidy.IndexOf("One", StringComparison.Ordinal) < tidy.IndexOf("Two", StringComparison.Ordinal));
        Assert.DoesNotContain("float", tidy);
        Assert.DoesNotContain("flex", tidy);
    }

    [Fact]
    public void A_table_floated_right_is_a_column_and_is_never_pushed_out_of_its_cell()
    {
        const string html = "<div><table style=\"float:left\"><tr><td>One</td></tr></table><table style=\"float:right\"><tr><td>Two</td></tr></table></div>";
        Assert.DoesNotContain("text-align:right", MailTidy.Tidy(html));
        Assert.Contains("text-align:right", MailTidy.Tidy(html.Replace("table", "div", StringComparison.Ordinal).Replace("<tr><td>", "", StringComparison.Ordinal).Replace("</td></tr>", "", StringComparison.Ordinal)));
    }

    [Fact]
    public void A_card_held_to_a_width_stands_in_the_middle_and_keeps_its_words_to_the_left()
    {
        var tidy = MailTidy.Tidy("<div style=\"max-width:500px;margin:0 auto;background-color:#ffffff\">Card</div>");
        Assert.Contains("max-width:500px", tidy);
        Assert.Contains("text-align:center", tidy);
        Assert.Contains("text-align:left\">Card", tidy);
    }

    [Fact]
    public void A_small_box_in_a_line_of_words_stays_in_the_line()
    {
        const string html = "<div>Pay <div style=\"display:inline-block\">now</div> please</div>";
        Assert.Equal(html, MailTidy.Tidy(html));
    }

    [Fact]
    public void Rules_for_a_phone_or_a_dark_screen_are_not_followed()
    {
        var tidy = MailTidy.Tidy("<style>p{color:#111111}@media (max-width:600px){.d{display:none !important}}@media (prefers-color-scheme:dark){p{color:#ffffff}}</style><p class=\"d\">Shown</p>");
        Assert.Equal("<p class=\"d\" style=\"color:#111111\">Shown</p>", tidy);
    }

    [Fact]
    public void The_look_that_counts_is_the_one_a_browser_would_pick()
    {
        var tidy = MailTidy.Tidy("<style>#a{color:#010101}.b{color:#020202}p{color:#030303;margin:0 !important}td > p{font-size:9px}p:hover{color:#040404}[title=x]{padding:1px}</style>"
            + "<p id=\"a\" class=\"b\" title=\"x\" style=\"margin:4px\">x</p><p class=\"b\" style=\"color:#050505\">y</p>");
        Assert.Contains("padding:1px;color:#010101;margin:0\">x", tidy);
        Assert.Contains("color:#050505;margin:0\">y", tidy);
        Assert.DoesNotContain("font-size", tidy);
    }

    [Theory]
    [InlineData("<div style=\"display:none\">Preview</div>")]
    [InlineData("<div style=\"max-height:0;overflow:hidden\">Preview</div>")]
    [InlineData("<div style=\"font-size:1px;color:#ffffff\">Preview</div>")]
    [InlineData("<span style=\"opacity:0\">Preview</span>")]
    public void The_hidden_preview_line_stays_hidden(string hidden)
    {
        var tidy = MailTidy.Tidy(hidden + "<p>Hello</p>");
        Assert.DoesNotContain("Preview", tidy);
        Assert.Contains("Hello", tidy);
    }

    [Fact]
    public void Words_inside_a_box_with_no_size_of_letters_still_show_when_they_have_their_own() =>
        Assert.Contains("Hello", MailTidy.Tidy("<div style=\"font-size:0\"><span style=\"font-size:14px\">Hello</span></div>"));

    [Fact]
    public void A_long_address_can_break_and_reads_the_same()
    {
        const string address = "https://example.com/invite/abcdefghijklmnopqrstuvwxyz?a=1&amp;b=2";
        var tidy = MailTidy.Tidy("<p>Go to " + address + " now</p>");
        Assert.Equal("<p>Go to <span style=\"word-break:break-all\">" + address + "</span> now</p>", tidy);
    }

    [Theory]
    [InlineData("rgba(0,0,0,0.5)", "#808080")]
    [InlineData("rgba(255, 255, 255, 0)", "transparent")]
    [InlineData("hsl(0,100%,50%)", "#ff0000")]
    [InlineData("rgb(200 0 0)", "#c80000")]
    [InlineData("#00000080", "#7f7f7f")]
    public void Colours_the_viewer_doesnt_know_become_plain_ones(string colour, string plain) => Assert.Equal(plain, MailCssColour(colour));

    private static string MailCssColour(string colour)
    {
        var tidy = MailTidy.Tidy($"<p style=\"color:{colour}\">x</p>");
        return tidy["<p style=\"color:".Length..tidy.IndexOf("\">", StringComparison.Ordinal)];
    }

    [Fact]
    public void Lengths_and_named_values_the_viewer_doesnt_know_become_plain_ones()
    {
        var tidy = MailTidy.Tidy("<style>:root{--ink:#123456}</style><p style=\"color:var(--ink);background-color:var(--none,#abcdef);font-size:1.5rem;padding:calc(10px + 5px);font-weight:400\">x</p>");
        Assert.Equal("<p style=\"color:#123456;background-color:#abcdef;font-size:24px;padding:15px;font-weight:normal\">x</p>", tidy);
    }

    [Fact]
    public void Cells_left_open_and_stray_closing_tags_are_read_as_a_browser_does()
    {
        var tidy = MailTidy.Tidy("<table><tr><td>One<td>Two</div></table><p>a<p>b < c");
        Assert.Equal("<table><tr><td>One</td><td>Two</td></tr></table><p>a</p><p>b &lt; c</p>", tidy);
    }

    [Fact]
    public void A_mail_nested_past_following_is_left_as_it_came()
    {
        var html = string.Concat(Enumerable.Repeat("<div>", 5000)) + "Hello";
        Assert.Equal(html, MailTidy.Tidy(html));
    }

    [Fact]
    public void A_box_opened_between_notes_to_Outlook_is_kept()
    {
        var tidy = MailTidy.Tidy("<!--[if !((mso)|(IE))]><!-- --><div class=\"c\"><!--<![endif]-->Hello</div>");
        Assert.Equal("<div class=\"c\">Hello</div>", tidy);
    }
}
