using Webignite.Core;

namespace Webignite.Tests;

public sealed class WhatsNewTests
{
    [Fact]
    public void The_newest_note_shows_once()
    {
        Assert.Same(WhatsNew.Newest, WhatsNew.ToShow("an-older-note", freshInstall: false));
        Assert.Same(WhatsNew.Newest, WhatsNew.ToShow(null, freshInstall: false));
        Assert.Null(WhatsNew.ToShow(WhatsNew.Newest.Id, freshInstall: false));
    }

    [Fact]
    public void A_fresh_install_has_nothing_new_to_it()
    {
        Assert.Null(WhatsNew.ToShow(null, freshInstall: true));
        Assert.Same(WhatsNew.Newest, WhatsNew.ToShow("an-older-note", freshInstall: true));
    }

    [Fact]
    public void Fixes_are_said_by_area()
    {
        Assert.Equal("", new WhatsNewNote("a", ["x"], []).Fixes);
        Assert.Equal("Fixes for Mail.", new WhatsNewNote("a", [], [WhatsNew.Mail]).Fixes);
        Assert.Equal("Fixes for Mail, Clients and Quotes and invoices.", new WhatsNewNote("a", [], [WhatsNew.Mail, WhatsNew.Clients, WhatsNew.Billing]).Fixes);
    }

    [Fact]
    public void Notes_have_their_own_ids_and_plain_words()
    {
        Assert.Equal(WhatsNew.Notes.Count, WhatsNew.Notes.Select(n => n.Id).Distinct().Count());
        foreach (var line in WhatsNew.Notes.SelectMany(n => n.Added))
        {
            Assert.DoesNotContain('—', line);
            Assert.EndsWith(".", line, StringComparison.Ordinal);
        }
    }
}
