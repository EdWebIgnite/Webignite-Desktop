using Webignite.Core.Mail;

namespace Webignite.Tests;

/// <summary>Undo after Archive, Delete and Move in Mail: each mail goes back to the folder it came from.</summary>
public sealed class MailMovesTests
{
    private static MailSummary Mail(string folder, uint uid, string account = "work") => new() { AccountId = account, Folder = folder, Uid = uid };

    [Fact]
    public void Moved_mail_takes_the_number_the_server_gave_it_and_mail_without_one_is_left_out()
    {
        var mail = new[] { Mail("INBOX", 4), Mail("INBOX", 9), Mail("Clients", 2) };
        var numbers = new Dictionary<(string Folder, uint Uid), uint> { [("INBOX", 4)] = 101, [("Clients", 2)] = 102 };

        var moved = MailMoves.Moved(mail, "Archive", numbers);

        Assert.Equal(2, moved.Count);
        Assert.Equal(("Archive", 101u), (moved[0].Now.Folder, moved[0].Now.Uid));
        Assert.Equal(("INBOX", 4u), (moved[0].Was.Folder, moved[0].Was.Uid));
        Assert.DoesNotContain(moved, m => m.Was.Uid == 9);
    }

    [Fact]
    public void Putting_back_groups_the_mail_as_it_is_now_by_the_folder_it_left()
    {
        var moved = new[]
        {
            new MailMoved(Mail("INBOX", 4), Mail("Trash", 101)),
            new MailMoved(Mail("Clients", 2), Mail("Trash", 102)),
            new MailMoved(Mail("INBOX", 5), Mail("Trash", 103)),
            new MailMoved(Mail("INBOX", 1, "home"), Mail("Trash", 7, "home")),
        };

        var back = MailMoves.PutBack(moved);

        Assert.Equal(3, back.Count);
        var inbox = back.Single(b => b.AccountId == "work" && b.Folder == "INBOX");
        Assert.Equal([101u, 103u], inbox.Mail.Select(m => m.Uid));
        Assert.All(inbox.Mail, m => Assert.Equal("Trash", m.Folder));
        Assert.Contains(back, b => b.AccountId == "home" && b.Folder == "INBOX");
    }

    [Fact]
    public void The_note_says_what_was_done_and_how_many()
    {
        Assert.Equal("Archived 3 messages", MailMoves.Said("Archived", 3));
        Assert.Equal("Moved 1 message to Receipts", MailMoves.Said("Moved", 1, "Receipts"));
    }
}
