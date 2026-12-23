using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Webignite.Core.Mail;
using Webignite.Desktop.ViewModels;
using Webignite.Desktop.Views;

namespace Webignite.Desktop.Tests;

/// <summary>
/// Mail's list on the real page, where clicking a row and reading the page again can meet: the row picked is always one
/// in the list, and the client filter stays as it was.
/// </summary>
public sealed class MailListTests
{
    private static (MailViewModel Mail, Window Window, ListBox List) Show(TestApp app, out AppServices demo)
    {
        demo = AppServices.ForDemo(app.Store);
        DemoLoader.LoadIfEmpty(demo, DateOnly.FromDateTime(DateTime.Today));
        demo.ShowNote = (_, _, _) => { };
        demo.Settings.ComposeInWindow = false;
        TestApp.AddsAtOnce(demo);
        var mail = new MailViewModel(demo);
        var window = new Window { Width = 1400, Height = 900, Content = new MailView { DataContext = mail } };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (mail, window, window.GetVisualDescendants().OfType<ListBox>().First(l => l.Name == "MessageList"));
    }

    private static async Task Settle(MailViewModel mail)
    {
        Dispatcher.UIThread.RunJobs();
        for (var i = 0; i < 50 && mail.Reader is { IsLoading: true }; i++)
            await Task.Delay(10);
        Dispatcher.UIThread.RunJobs();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public Task Clicking_a_draft_from_Claude_opens_it_and_the_list_stays_whole(int row) => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var (mail, window, list) = Show(app, out var demo);
        for (uint uid = 1; uid <= 3; uid++)
            AssistantDraftTests.SaveAssistantDraft(demo, reply: false, uid);
        mail.Open(mail.Mailboxes.SelectMany(m => m.Folders)
            .First(f => f.Kind == FolderKind.Folder && f.Mailbox.Id == DemoLoader.MailAccountId && f.Path == "Drafts"));
        await Settle(mail);
        var rows = mail.Messages.Count;
        Assert.True(rows > row);
        var clicked = MailViewModel.Key(mail.Messages[row].Summary);

        list.SelectedIndex = row; // as a click does: the row opens from the list's own selection change
        await Settle(mail);

        Assert.IsType<ComposeViewModel>(mail.Composer);
        Assert.Equal(clicked, MailViewModel.Key(mail.Reader!.Summary));
        Assert.Equal(rows, mail.Messages.Count);
        Assert.Equal([row], mail.Selection.SelectedIndexes);
        Assert.Equal(1, mail.SelectedCount);

        // A mail check after it reads the page again, and nothing is left on the client box.
        mail.Reload();
        await Settle(mail);
        Assert.Equal([row], mail.Selection.SelectedIndexes);
        Assert.DoesNotContain(window.GetVisualDescendants().OfType<ComboBox>(), DataValidationErrors.GetHasErrors);
        window.Close();
        mail.Dispose();
    });

    [Fact]
    public Task Reading_the_page_again_builds_the_list_once_and_keeps_the_client_picked() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var (mail, window, _) = Show(app, out var demo);
        var picked = mail.ClientChoices[1];
        mail.ClientFilter = picked;
        await Settle(mail);
        // The client's details change elsewhere, so the choice on the new list isn't equal to the one picked.
        demo.Clients.Change(picked.Value!.Id, c => c with { Notes = "Changed since" });

        var built = 0;
        mail.PropertyChanged += (_, e) => built += e.PropertyName == nameof(mail.NoMessages) ? 1 : 0;
        mail.Reload();
        await Settle(mail);

        Assert.Equal(1, built);
        Assert.Equal(picked.Value.Id, mail.ClientFilter?.Value?.Id);
        Assert.Equal("Changed since", mail.ClientFilter?.Value?.Notes);
        var box = window.GetVisualDescendants().OfType<ComboBox>().First(c => ReferenceEquals(c.ItemsSource, mail.ClientChoices));
        Assert.Same(mail.ClientFilter, box.SelectedItem);
        window.Close();
        mail.Dispose();
    });
}
