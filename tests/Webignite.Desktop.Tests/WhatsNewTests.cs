using Webignite.Core;
using Webignite.Core.Documents;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Tests;

/// <summary>What's new after an update: shown once on a PC with something in it, never on a fresh install.</summary>
public sealed class WhatsNewTests
{
    [Fact]
    public Task The_note_shows_once_after_an_update_and_not_on_a_fresh_install() => Ui.Run(() =>
    {
        using var fresh = new TestApp();
        var nothing = new MainWhatsNewPart(fresh.Services);
        nothing.Offer();
        Assert.False(nothing.Showing);
        Assert.Equal(WhatsNew.Newest.Id, fresh.Services.Settings.WhatsNewSeen);

        using var app = new TestApp();
        app.Add(DocumentKind.Invoice, "Karoo Coffee Roasters", "Website hosting", 450m);
        var part = new MainWhatsNewPart(app.Services);
        part.Offer();
        Assert.True(part.Showing);
        part.CloseCommand.Execute(null);
        Assert.False(part.Showing);

        var again = new MainWhatsNewPart(app.Services);
        again.Offer();
        Assert.False(again.Showing);
    });
}
