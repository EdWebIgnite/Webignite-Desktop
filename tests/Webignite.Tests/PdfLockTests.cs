using System.Text;
using Webignite.Core.Tools;
using Webignite.Tools;

namespace Webignite.Tests;

/// <summary>A PDF locked with a password: it opens only with it, and looks and reads as it did.</summary>
public sealed class PdfLockTests
{
    private static byte[] Sample()
    {
        // Made by PDFium itself from a page with words and a picture on it.
        var blank = PdfBlackoutTests.Sample(false, "/Lang (en-ZA)", ["Quote QU-0042 for Lucy", "It has (brackets) and a \\\\ in it"], ["Second page"]);
        return PdfEdit.Build([blank], [new(0, 0), new(0, 1)], [new PdfStamp(0, 0.1, 0.6, 0, 0.02) { Text = "Signed by me" }]);
    }

    [Theory]
    [InlineData("karoo")]
    [InlineData("Kar\u00F6\u00F6 \u20AC 2027, a long one with spaces")]
    public void It_opens_with_its_password_only_and_is_the_same_inside(string password)
    {
        var plain = Sample();
        var locked = PdfLock.Lock(plain, password);
        Assert.True(PdfEdit.IsLocked(locked));
        Assert.False(PdfEdit.IsLocked(plain));
        Assert.Null(PdfEdit.Unlock(locked, password + "x"));
        Assert.DoesNotContain("Lucy", Encoding.Latin1.GetString(locked));
        Assert.DoesNotContain(Convert.ToHexString("en-ZA"u8), Encoding.Latin1.GetString(locked));

        var opened = PdfEdit.Unlock(locked, password)!;
        Assert.False(PdfEdit.IsLocked(opened));
        Assert.Equal(PdfText.Read(plain), PdfText.Read(opened));
        Assert.Equal(PdfEdit.Pictures(plain, 72), PdfEdit.Pictures(opened, 72));
        Assert.Contains(Convert.ToHexString("en-ZA"u8), Encoding.Latin1.GetString(opened));
    }

    [Fact]
    public void One_that_is_locked_already_is_unlocked_first()
    {
        var locked = PdfLock.Lock(Sample(), "one");
        Assert.Throws<InvalidDataException>(() => PdfLock.Lock(locked, "two"));
        Assert.NotNull(PdfEdit.Unlock(PdfLock.Lock(PdfEdit.Unlock(locked, "one")!, "two"), "two"));
    }
}
