using Webignite.Core.Clients;
using Webignite.Core.Documents;
using Webignite.Core.Letters;
using Webignite.Core.Writing;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Tests;

/// <summary>Letters as the person writes them: started for a client, kept as typed, saved as a PDF, deleted and put back.</summary>
public sealed class LettersToolTests
{
    private static readonly Client Karoo = new() { Id = "k", Name = "Karoo Lodge", ContactPerson = "Anna Botha", Address = "12 Main Road" };
    private static readonly Client Deli = new() { Id = "d", Name = "Cape Deli", ContactPerson = "Ben Louw", Address = "3 Loop Street" };

    private static TestApp App()
    {
        var app = new TestApp();
        app.Store.SaveClient(Karoo);
        app.Store.SaveClient(Deli);
        return app;
    }

    private static string Text(LettersToolViewModel tool) => RichText.ToText(tool.Document!);

    [Fact]
    public Task A_letter_for_a_client_has_their_details_and_is_kept() => Ui.Run(() =>
    {
        using var app = App();
        using (var tool = new LettersToolViewModel(app.Services))
        {
            Assert.True(tool.NoOpen);
            tool.StartFor("k");
            Assert.Equal("Karoo Lodge\nAttention: Anna Botha\n12 Main Road", tool.To);
            Assert.StartsWith("Dear Anna,", Text(tool), StringComparison.Ordinal);

            // Another client while nothing is typed: the address and the greeting follow.
            tool.ClientPicked(tool.Clients.Single(c => c.Id == "d"));
            Assert.StartsWith("Cape Deli", tool.To, StringComparison.Ordinal);
            Assert.StartsWith("Dear Ben,", Text(tool), StringComparison.Ordinal);

            tool.Subject = "Opening hours";
            ((TextBlock)tool.Document!.Blocks[0]).Insert(0, "Typed: ", default);
            tool.Revision++;
            tool.ClientPicked(tool.Clients.Single(c => c.Id == "k"));
            Assert.StartsWith("Typed: Dear Ben,", Text(tool), StringComparison.Ordinal);
        }
        // Closing the window kept it.
        using var again = new LettersToolViewModel(app.Services);
        Assert.Equal("Opening hours", Assert.Single(again.Rows).Subject);
        Assert.StartsWith("Typed: Dear Ben,", Text(again), StringComparison.Ordinal);
        Assert.Equal("k", again.OpenClient?.Id);
    });

    [Fact]
    public Task Looking_at_a_start_leaves_nothing_behind_and_delete_can_be_undone() => Ui.Run(() =>
    {
        using var app = App();
        using var tool = new LettersToolViewModel(app.Services);
        tool.NewCommand.Execute(tool.Templates.Single(t => t.Template.Id == "price"));
        Assert.True(tool.HasGaps);
        tool.Keep();
        Assert.Empty(app.Store.ListLetters());

        tool.Subject = "New prices";
        tool.Keep();
        Assert.Single(app.Store.ListLetters());
        tool.DeleteCommand.Execute(null);
        Assert.Empty(app.Store.ListLetters());
        Assert.True(app.Services.UndoLast());
        Assert.Single(app.Store.ListLetters());
        Assert.Equal("New prices", tool.Subject);
    });

    [Fact]
    public Task The_pdf_is_saved_and_the_letterhead_choice_kept() => Ui.Run(async () =>
    {
        using var app = App();
        app.Services.Settings.MailBrand = new MailBrand { CompanyName = "Trading Co" };
        using var tool = new LettersToolViewModel(app.Services);
        tool.StartFor("k");
        tool.Subject = "Thanks";
        tool.IsCentred = true;
        Assert.Equal(LetterheadStyle.Centred, app.Services.Settings.Letters.PaperFor(null).Style);
        Assert.EndsWith(" Thanks - Karoo Lodge.pdf", tool.SaveAs().Name, StringComparison.Ordinal);
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".pdf");
        try
        {
            await tool.SavePdfAsync(path);
            Assert.False(tool.IsProblem);
            Assert.True(new FileInfo(path).Length > 1000);
        }
        finally
        {
            File.Delete(path);
        }
    });

    [Fact]
    public Task Kept_as_a_start_it_is_under_New_letter() => Ui.Run(() =>
    {
        using var app = App();
        using var tool = new LettersToolViewModel(app.Services);
        tool.StartFor("k");
        tool.Subject = "Welcome";
        tool.NameTemplateCommand.Execute(null);
        Assert.Equal("Welcome", tool.TemplateName);
        tool.SaveTemplateCommand.Execute(null);
        var own = tool.Templates.Single(t => t.IsOwn);
        Assert.Equal(1, tool.Templates.IndexOf(own));
        tool.NewCommand.Execute(own);
        tool.ClientPicked(tool.Clients.Single(c => c.Id == "d"));
        Assert.StartsWith("Dear Ben,", Text(tool), StringComparison.Ordinal);
        tool.RemoveTemplateCommand.Execute(own);
        Assert.DoesNotContain(tool.Templates, t => t.IsOwn);
    });
}
