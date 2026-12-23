using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Webignite.Core.Mail;
using Webignite.Desktop.Controls;
using Webignite.Desktop.ViewModels;
using Webignite.Desktop.Views;

namespace Webignite.Desktop.Tests;

/// <summary>The files on a mail being written fold to one line when there are more than fit beside Attach files, so the writing keeps its room.</summary>
public sealed class ComposeFilesTests
{
    private static ComposeViewModel Compose(TestApp app, int files)
    {
        var demo = AppServices.ForDemo(app.Store);
        DemoLoader.LoadIfEmpty(demo, DateOnly.FromDateTime(DateTime.Today));
        demo.ShowNote = (_, _, _) => { };
        demo.Settings.ComposeInWindow = false;
        TestApp.AddsAtOnce(demo);
        var mail = new MailViewModel(demo);
        mail.Compose(new OutgoingMail
        {
            AccountId = DemoLoader.MailAccountId, To = [new("Lucy Field", "lucy@example.com")], Subject = "The pack",
            Attachments = [.. Enumerable.Range(1, files).Select(i => new OutgoingAttachment($"0{i} Terms and Conditions (tracked changes).docx", 10 * 1024, FilePath: $"/nowhere/{i}.docx"))],
        });
        return mail.Composer!;
    }

    [Fact]
    public Task Six_files_open_folded_to_a_line_and_a_click_shows_and_hides_them() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var composer = Compose(app, 6);
        var window = new ComposeWindow(composer);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var list = window.GetVisualDescendants().OfType<ScrollViewer>().First(s => s.Name == "FilesList");
        var button = window.GetVisualDescendants().OfType<Button>().First(b => b.Name == "FilesButton");
        var editor = window.GetVisualDescendants().OfType<ScrollViewer>().First(s => s.Name == "BodyScroll");

        Assert.Equal("6 files, 60 KB", composer.FilesLine);
        Assert.True(button.IsEffectivelyVisible);
        Assert.False(list.IsEffectivelyVisible);
        var room = editor.Bounds.Height;

        button.Command!.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.True(list.IsEffectivelyVisible);
        Assert.True(room - editor.Bounds.Height <= 125, $"The files take {room - editor.Bounds.Height}");
        Assert.False(composer.HasChanges);

        button.Command.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.False(list.IsEffectivelyVisible);
        Assert.Equal(room, editor.Bounds.Height);
        window.Leave();
    });

    [Fact]
    public Task Two_files_always_show_and_adding_more_while_writing_never_hides_them() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var composer = Compose(app, 2);
        Assert.True(composer.ShowFiles);
        Assert.False(composer.CanFoldFiles);

        var added = Path.GetTempFileName();
        try
        {
            composer.AddFiles([added]);
            Assert.True(composer.CanFoldFiles);
            Assert.True(composer.ShowFiles);
        }
        finally
        {
            File.Delete(added);
        }

        // Folded, then one taken off: the two left show again.
        composer.ToggleFilesCommand.Execute(null);
        Assert.False(composer.ShowFiles);
        composer.Attachments[^1].RemoveCommand.Execute(null);
        Assert.True(composer.ShowFiles);
        Assert.False(composer.CanFoldFiles);
        while (composer.HasAttachments)
            composer.Attachments[0].RemoveCommand.Execute(null);
        Assert.False(composer.ShowFiles);
    });
}
