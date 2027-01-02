using Webignite.Core.Files;
using Webignite.Core.Mail;
using Webignite.Core.Notes;
using Webignite.Core.Search;
using Webignite.Core.Writing;

namespace Webignite.Tests;

/// <summary>Emoji, which are two characters each, never stop a search and are never cut in half.</summary>
public sealed class EmojiTests
{
    [Fact]
    public void Notes_with_an_emoji_can_be_searched()
    {
        var note = new Note { Id = "n", NotebookId = "b", Text = "🎂 Cake for Léràto\nOrder by Friday", Created = default, Changed = default };
        Assert.Equal("n", Assert.Single(NoteRules.Search([note], "lerato")).Note.Id);
        Assert.Equal("n", Assert.Single(NoteRules.Search([note], "friday")).Note.Id);
    }

    [Fact]
    public void Quick_search_works_with_half_an_emoji_in_a_kept_preview()
    {
        // Previews kept before the cut was put right still end in half of one.
        var mail = new MailSummary { AccountId = "a", Folder = "INBOX", Uid = 1, Subject = "Hello there", Date = DateTimeOffset.Now, Preview = "Thanks \uD83D…" };
        Assert.Single(QuickSearch.Find("hello", new SearchSources { Mail = [mail] }));
    }

    [Fact]
    public void A_cut_goes_round_an_emoji()
    {
        var preview = MailText.Preview(new string('a', 139) + "😀 and more");
        Assert.DoesNotContain(preview, char.IsSurrogate);
        Assert.Equal("ab😀", PlainText.Cut("ab😀c", 4));
        Assert.Equal("ab", PlainText.Cut("ab😀c", 3));
        Assert.Equal("lerato 😀", PlainText.Fold("Léràto 😀"));
        // Found inside a file that isn't really text. .NET won't take accents off a text with it.
        Assert.Equal("lerato \uFFFD", PlainText.Fold("Léràto \uFFFE"));
        Assert.Equal("Lerato \uFFFD", PlainText.PlainLetters("Léràto \uFFFE"));
        Assert.Equal('\uFFFE', PlainText.WithoutAccent('\uFFFE'));
    }

    [Theory]
    [InlineData(@"C:\Projects\a.pdf", DriveType.Fixed, true)]
    [InlineData(@"E:\a.pdf", DriveType.Removable, false)]
    [InlineData(@"Z:\Shared\a.pdf", DriveType.Network, false)]
    [InlineData(@"\\NAS\Shared\a.pdf", DriveType.Fixed, false)]
    public void Only_a_drive_in_the_pc_has_a_recycle_bin(string path, DriveType kind, bool has) =>
        Assert.Equal(has, Deleting.HasBin(path, _ => kind));

    [Fact]
    public void What_is_said_about_a_delete_is_what_happened()
    {
        Assert.Equal("Plan.pdf is in the Recycle Bin.", Deleting.Said("Plan.pdf", 1, Deleted.InBin));
        Assert.Contains("deleted for good", Deleting.Said("Plan.pdf", 1, Deleted.ForGood));
        Assert.Equal("Nothing was deleted.", Deleting.Said("Plan.pdf", 3, Deleted.Kept));
    }
}
