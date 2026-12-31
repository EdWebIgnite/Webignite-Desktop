using Webignite.Core.Files;
using Webignite.Core.Mail;
using Webignite.Desktop.Files;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Tests;

/// <summary>The third pass over Computer in docs/bug-review.md, on the pages; each test names its finding.</summary>
public sealed class ComputerThirdPassPageTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("webignite-computer3-").FullName;

    public void Dispose() => Directory.Delete(root, recursive: true);

    private string Put(string name)
    {
        var path = Path.Combine(root, name.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "words");
        return path;
    }

    private static FileRowViewModel Row(FilesViewModel files, string name) => files.Items.OfType<FileRowViewModel>().Single(r => r.Name == name);

    [Fact] // C66
    public Task Tabs_the_other_pane_and_recent_files_go_along_with_a_renamed_folder() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var plan = Put("Quotes/2026/plan.txt");
        var deep = Path.GetDirectoryName(plan)!;
        app.Services.Settings.FileRecents = [plan];
        using var other = new FilesViewModel(app.Services, deep);
        using var files = new FilesViewModel(app.Services, root);
        files.OpenInTab(deep);
        files.Selected = [Row(files, "Quotes")];
        files.StartBulkRename();
        var row = Row(files, "Quotes");
        row.RenameText = "Offers";
        Assert.True(files.FinishRename(row));

        var now = Path.Combine(root, "Offers", "2026");
        Assert.Equal(now, other.Folder);
        Assert.Equal("plan.txt", Assert.Single(other.Items.OfType<FileRowViewModel>()).Name);
        Assert.Equal(root, files.Folder);
        files.StepTab(backwards: false);
        Assert.Equal((now, false), (files.Folder, files.MessageIsProblem));
        Assert.Equal([Path.Combine(now, "plan.txt")], app.Services.Settings.FileRecents);
    });

    [Fact] // C66: Windows refuses to rename or bin a folder while one in it is watched
    public Task Folders_watched_here_are_let_go_of_while_the_one_they_are_in_moves() => Ui.Run(() =>
    {
        Put("Quotes/2026/plan.txt");
        Put("Quotes and more/a.txt");
        var changes = new List<string>();
        using var inside = new FolderWatch(Path.Combine(root, "Quotes", "2026"), changes.Add);
        using var beside = new FolderWatch(Path.Combine(root, "Quotes and more"), _ => { });
        using (FolderWatch.LetGoIn([Path.Combine(root, "Quotes")]))
        {
            using (FolderWatch.LetGoIn([inside.Folder]))
                Assert.Equal((false, true), (inside.IsOn, beside.IsOn));
            Assert.False(inside.IsOn);
        }
        Assert.True(inside.IsOn);
        Assert.Contains(inside.Folder, changes); // read again

        FileOps.MoveOne(Path.Combine(root, "Quotes"), Path.Combine(root, "Offers"));
        Assert.True(Directory.Exists(Path.Combine(root, "Offers", "2026")));
        Assert.False(inside.IsOn);
    });

    [Fact] // C71
    public Task A_search_in_a_folder_that_has_gone_ends() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        Put("stick/a.txt");
        using var files = new FilesViewModel(app.Services, Path.Combine(root, "stick"));
        Directory.Delete(Path.Combine(root, "stick"), recursive: true);
        files.SearchText = "plan";
        files.StartSearch();
        for (var tries = 0; tries < 300 && files.EmptyTitle == "Searching…"; tries++)
            await Task.Delay(10);
        Assert.StartsWith("Nothing found", files.EmptyTitle, StringComparison.Ordinal);
        Assert.StartsWith("Couldn't search", files.Message, StringComparison.Ordinal);
    });

    [Fact] // C72
    public Task Open_with_several_picked_opens_folders_and_pictures_here() => Ui.Run(() =>
    {
        using var app = new TestApp();
        Put("Quotes/a.txt");
        var (one, two) = (Put("one.png"), Put("two.png"));
        Put("three.png");
        (string First, IReadOnlyList<string>? Among)? shown = null;
        app.Services.Go.OpenPictureAction = (path, among) => shown = (path, among);
        using var files = new FilesViewModel(app.Services, root);
        files.Selected = [Row(files, "Quotes"), Row(files, "one.png"), Row(files, "two.png")];
        files.OpenPickedCommand.Execute(null);
        Assert.Equal(2, files.FolderTabs.Count);
        Assert.Equal(one, shown?.First);
        Assert.Equal([one, two], shown?.Among);
        Assert.Equal([one, two], app.Services.Settings.FileRecents);
    });

    [Fact] // C74
    public void What_was_copied_in_Files_goes_once_something_else_is_copied()
    {
        var clipboard = new FileClipboard();
        clipboard.Set(["/a"], cut: true);
        clipboard.Check([]); // never got onto Windows' clipboard, so it isn't known
        Assert.Single(clipboard.Paths);
        clipboard.Shared(["/a"]);
        clipboard.Check(["/A"]);
        Assert.True(clipboard.Cut);
        clipboard.Check([]); // a line of text since
        Assert.Equal((0, false), (clipboard.Paths.Count, clipboard.Cut));
        clipboard.Set(["/a"], cut: false);
        clipboard.Check(["/b"]);
        Assert.Empty(clipboard.Paths);
    }

    [Fact] // C75
    public Task Save_puts_the_file_in_the_folder_picked_or_typed() => Ui.Run(() =>
    {
        using var app = new TestApp();
        Put("Quotes/a.txt");
        string? Saved(Action<FilePickerViewModel> before)
        {
            using var picker = new FilePickerViewModel(app.Services, PickKind.Save, "Save", ["*.pdf"], suggestedName: "plan.pdf", start: root);
            before(picker);
            picker.ChooseCommand.Execute(null);
            return picker.Done.Task.IsCompleted ? picker.Done.Task.Result?[0] : picker.Message;
        }
        Assert.Equal(Path.Combine(root, "plan.pdf"), Saved(_ => { }));
        Assert.Equal(Path.Combine(root, "Quotes", "plan.pdf"), Saved(p => p.Files.Selected = [Row(p.Files, "Quotes")]));
        Assert.Equal(Path.Combine(root, "Quotes", "offer.pdf"), Saved(p => p.FileName = Path.Combine(root, "Quotes", "offer")));
        Assert.Equal($"There's no folder at {Path.Combine(root, "Nowhere")}.", Saved(p => p.FileName = Path.Combine(root, "Nowhere", "offer.pdf")));
        Assert.Equal("", Saved(p => p.FileName = Path.Combine(root, "Quotes")));
    });

    [Fact] // C70
    public Task Mail_it_says_when_another_mail_is_being_written() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        Put("plan.txt");
        app.Store.SaveMailAccount(new MailAccount { Id = "sam", DisplayName = "Sam", Address = "sam@bosveld.example", ImapHost = "mail.invalid", SmtpHost = "smtp.invalid" });
        var (writing, opened) = (true, 0);
        app.Services.Go.IsWritingAction = () => writing;
        app.Services.Go.ComposeMailAction = (_, _, _, _) => ++opened > 0;
        using var files = new FilesViewModel(app.Services, root);
        files.Selected = [Row(files, "plan.txt")];
        await files.MailPicked();
        Assert.Equal((MailDrafts.AnotherOpen, 0), (files.Message, opened));
        writing = false;
        await files.MailPicked();
        Assert.Equal(1, opened);
    });

    [Fact] // C76
    public Task Renaming_several_sees_hidden_files_and_a_folder_that_has_gone() => Ui.Run(() =>
    {
        using var app = new TestApp();
        foreach (var name in new List<string> { "in/a 1.txt", "in/a 2.txt", "in/.b 1.txt" })
            Put(name);
        using var files = new FilesViewModel(app.Services, Path.Combine(root, "in"));
        files.Selected = [Row(files, "a 1.txt"), Row(files, "a 2.txt")];
        files.StartBulkRename();
        files.BulkRename!.Find = "a";
        files.BulkRename.Replace = ".b";
        Assert.Equal("Something else here already has this name.", files.BulkRename.Problem);
        files.BulkRename.CancelCommand.Execute(null);

        Directory.Delete(Path.Combine(root, "in"), recursive: true);
        files.StartBulkRename();
        Assert.False(files.IsBulkRenaming);
        Assert.StartsWith("Couldn't read", files.Message, StringComparison.Ordinal);
    });
}
