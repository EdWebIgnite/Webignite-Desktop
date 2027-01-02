using System.IO.Compression;
using Webignite.Core.Files;
using Webignite.Core.Notes;
using Webignite.Core.Tools;
using Webignite.Desktop.Files;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Tests;

/// <summary>The Low findings for Computer and Tools from docs/bug-review.md, as the person meets them on the page.</summary>
public sealed class ComputerLowFixesTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("webignite-computer-").FullName;

    public void Dispose() => Directory.Delete(root, recursive: true);

    private string Put(string name, string words = "words")
    {
        var path = Path.Combine(root, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, words);
        return path;
    }

    private static Func<Action> Undo(TestApp app)
    {
        Action? undo = null;
        app.Services.ShowNote = (_, _, act) => undo = act;
        return () => undo ?? throw new InvalidOperationException("Nothing offered an Undo.");
    }

    [Fact]
    public Task Notes_deleted_for_good_come_back_with_undo() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var undo = Undo(app);
        var note = app.Services.Notes.Quick("Gate code 4471", null);
        app.Services.Notes.Delete(note.Id);
        var page = new NotesViewModel(app.Services);

        page.EmptyDeletedCommand.Execute(null);
        Assert.Null(app.Store.FindNote(note.Id));
        undo()();

        var back = app.Store.FindNote(note.Id)!;
        Assert.NotNull(back.Deleted); // in Deleted, where it was
        Assert.Contains("Gate code 4471", app.Store.NoteBody(note.Id) + back.Title, StringComparison.Ordinal);
    });

    [Fact]
    public Task A_removed_snippet_and_a_cleared_palette_come_back_with_undo() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var undo = Undo(app);
        app.Services.Settings.Snippets = new SnippetSettings { Items = [new Snippet("1", "Bank details", "", "Account 123")] };
        var snippets = new SnippetsToolViewModel(app.Services);
        snippets.EditSnippet(app.Services.Settings.Snippets.Items[0]);
        snippets.RemoveSnippetCommand.Execute(null);
        Assert.Empty(app.Services.Settings.Snippets.Items);
        undo()();
        Assert.Equal("Bank details", Assert.Single(app.Services.Settings.Snippets.Items).Name);

        app.Services.Settings.Palette = new PaletteSettings { Swatches = [new Swatch("Rust", "#E8590C"), new Swatch("Ink", "#1C1D21")] };
        var colours = new ColoursToolViewModel(app.Services);
        colours.LoadPalette();
        colours.ClearPaletteCommand.Execute(null);
        Assert.False(colours.HasPalette);
        undo()();
        Assert.Equal(["Rust", "Ink"], colours.PaletteRows.Select(r => r.Name));
    });

    [Fact]
    public Task A_name_being_typed_stays_when_the_folder_changes_under_it() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        Put("draft.txt");
        using var files = new FilesViewModel(app.Services, root);
        var row = files.Items.OfType<FileRowViewModel>().Single();
        files.StartRename(row);
        row.RenameText = "final.t";

        Put("download.zip"); // lands meanwhile
        await Task.Delay(900);
        Assert.Same(row, files.Items.OfType<FileRowViewModel>().Single());
        Assert.True(row.IsRenaming);
        Assert.Equal("final.t", row.RenameText);

        FilesViewModel.CancelRename(row);
        for (var i = 0; i < 40 && files.Items.Count < 2; i++)
            await Task.Delay(100);
        Assert.Equal(2, files.Items.OfType<FileRowViewModel>().Count());
    });

    [Fact]
    public Task An_undo_that_fails_can_be_tried_again() => Ui.Run(() =>
    {
        using var app = new TestApp();
        Put("a.txt", "mine");
        using var files = new FilesViewModel(app.Services, root);
        var row = files.Items.OfType<FileRowViewModel>().Single();
        files.StartRename(row);
        row.RenameText = "b.txt";
        Assert.True(files.FinishRename(row));

        var inTheWay = Put("a.txt", "another");
        files.UndoCommand.Execute(null);
        Assert.True(files.CanUndo);
        Assert.True(files.MessageIsProblem);
        File.Delete(inTheWay);
        files.UndoCommand.Execute(null);
        Assert.False(files.CanUndo);
        Assert.Equal("mine", File.ReadAllText(Path.Combine(root, "a.txt")));

        // One that can never work, as the file has gone, doesn't sit in the way of the change before it.
        files.StartRename(row = files.Items.OfType<FileRowViewModel>().Single());
        row.RenameText = "c.txt";
        Assert.True(files.FinishRename(row));
        File.Delete(Path.Combine(root, "c.txt"));
        files.UndoCommand.Execute(null);
        Assert.False(files.CanUndo);
    });

    [Fact]
    public void An_undone_move_that_got_half_way_does_the_rest_the_next_time()
    {
        var (one, two) = (Put("from/one.txt", "1"), Put("from/two.txt", "2"));
        Directory.CreateDirectory(Path.Combine(root, "to"));
        var change = new FileChange.Moved(FileOps.Move([one, two], Path.Combine(root, "to")));
        File.WriteAllText(one, "in the way");
        Assert.Throws<IOException>(() => change.Undo());
        Assert.Equal("2", File.ReadAllText(two));
        Assert.True(change.CanTryAgain);
        File.Delete(one);
        change.Undo();
        Assert.Equal("1", File.ReadAllText(one));
        Assert.False(change.CanTryAgain);
    }

    [Fact]
    public Task A_folder_that_is_slow_to_read_doesnt_hold_the_window_up() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        Put("shared/plan.pdf");
        var shared = Path.Combine(root, "shared");
        // Held back until the window was looked at: a read that is done at once shows its files at once. With no time
        // limit, as a wait with one can be over at once under the faked clock of the tests on other days.
        using var looked = new ManualResetEventSlim();
        using var files = new FilesViewModel(app.Services, root)
        {
            SlowToRead = path => path == shared,
            ReadSlowly = path =>
            {
                looked.Wait();
                return Webignite.Desktop.Files.FileOps.List(path);
            },
        };
        try
        {
            files.GoTo(shared);
            Assert.Empty(files.Items);
            Assert.Equal("Reading the folder…", files.Message);
        }
        finally
        {
            looked.Set();
        }
        for (var i = 0; i < 50 && files.Items.Count == 0; i++)
            await Task.Delay(50);
        Assert.Equal("plan.pdf", files.Items.OfType<FileRowViewModel>().Single().Name);
        Assert.Equal("", files.Message);
    });

    [Fact]
    public async Task A_zip_keeps_empty_folders_and_one_that_fails_leaves_nothing()
    {
        Put("site/index.html");
        Directory.CreateDirectory(Path.Combine(root, "site", "images", "later"));
        var made = await QuickActionRunner.Zip([Path.Combine(root, "site")], root);
        await using (var zip = await ZipFile.OpenReadAsync(made, TestContext.Current.CancellationToken))
            Assert.Equal(["site/images/later/", "site/index.html"], zip.Entries.Select(e => e.FullName).Order(StringComparer.Ordinal));

        var into = Directory.CreateDirectory(Path.Combine(root, "zips")).FullName;
        await Assert.ThrowsAnyAsync<IOException>(() => QuickActionRunner.Zip([Path.Combine(root, "site"), Path.Combine(root, "gone.txt")], into));
        Assert.Empty(Directory.GetFiles(into));
    }

    [Fact]
    public Task A_big_copy_keeps_dates_and_marks_and_one_that_fails_leaves_no_half_a_file() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var queue = app.Services.CopyQueue;
        var file = Put("photos/one.jpg");
        var photos = Path.Combine(root, "photos");
        File.SetLastWriteTimeUtc(file, new DateTime(2024, 3, 1, 8, 0, 0, DateTimeKind.Utc));
        File.SetAttributes(file, FileAttributes.ReadOnly);
        Directory.SetLastWriteTimeUtc(photos, new DateTime(2024, 3, 2, 8, 0, 0, DateTimeKind.Utc));
        var into = Directory.CreateDirectory(Path.Combine(root, "backup")).FullName;

        await Finished(queue.Add([photos], into, move: false));
        var copy = Path.Combine(into, "photos", "one.jpg");
        Assert.Equal(new DateTime(2024, 3, 1, 8, 0, 0, DateTimeKind.Utc), File.GetLastWriteTimeUtc(copy));
        Assert.True(File.GetAttributes(copy).HasFlag(FileAttributes.ReadOnly));
        Assert.Equal(new DateTime(2024, 3, 2, 8, 0, 0, DateTimeKind.Utc), Directory.GetLastWriteTimeUtc(Path.Combine(into, "photos")));

        // A file another program holds can't be read, so the move fails part way: nothing is left twice.
        using var held = new FileStream(Put("photos/two.jpg"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var elsewhere = Directory.CreateDirectory(Path.Combine(root, "elsewhere")).FullName;
        var job = queue.Add([photos], elsewhere, move: true);
        await Finished(job);
        Assert.Equal(CopyState.Failed, job.State);
        Assert.Empty(Directory.EnumerateFileSystemEntries(elsewhere));
        Assert.True(File.Exists(file));
        File.SetAttributes(file, FileAttributes.Normal);
        File.SetAttributes(copy, FileAttributes.Normal);
    });

    private static async Task Finished(CopyJob job)
    {
        for (var i = 0; i < 100 && job.IsActive; i++)
            await Task.Delay(50);
        Assert.False(job.IsActive);
        await Task.Delay(50); // the queue's own tidying after it
    }

    private sealed class NoVideo : IVideoTools
    {
        public TimeSpan Length(string path) => TimeSpan.FromSeconds(5);
        public RecordingFrame? FrameAt(string path, TimeSpan at) => null;
        public void Trim(string path, string output, TimeSpan start, TimeSpan end) => File.Copy(path, output);
    }

    [Fact]
    public Task A_recording_closed_or_replaced_unsaved_comes_back_with_undo() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var undo = Undo(app);
        using var markup = new MarkupViewModel(app.Services);
        var (first, second) = (Put("first.mp4"), Put("second.mp4"));
        markup.ShowRecording(first, TimeSpan.FromSeconds(5), new NoVideo(), null);
        Assert.True(markup.HasUnsavedRecording);
        markup.Recording!.CloseCommand.Execute(null);
        Assert.False(markup.HasRecording);
        undo()();
        Assert.Equal(first, markup.Recording!.Path);

        markup.ShowRecording(second, TimeSpan.FromSeconds(5), new NoVideo(), null);
        Assert.Equal(second, markup.Recording!.Path);
        Assert.True(File.Exists(first));
        undo()();
        Assert.Equal(first, markup.Recording!.Path);

        // Saved elsewhere, it isn't kept twice.
        Assert.True(await markup.Recording.SaveTo(Path.Combine(root, "kept.mp4")));
        Assert.False(markup.HasUnsavedRecording);
        markup.Recording.CloseCommand.Execute(null);
        Assert.False(File.Exists(first));
        Assert.True(File.Exists(Path.Combine(root, "kept.mp4")));
    });

    [Fact]
    public Task A_long_paste_in_web_helpers_is_worked_out_once_the_typing_stops() => Ui.Run(async () =>
    {
        var tool = new WebHelpersToolViewModel { MinifyInput = "a { color: red; }" };
        Assert.True(tool.HasMinifyOutput); // a short one at once
        tool.JsonInput = "{\"a\": 1}";
        tool.JsonOneLine = true;
        Assert.Equal("{\"a\":1}", tool.JsonOutput);

        var css = string.Concat(Enumerable.Repeat("a { color: red; }\n", 3000));
        tool.MinifyInput = css + "b { color: blue; }";
        tool.MinifyInput = css + "i { color: green; }";
        for (var i = 0; i < 60 && !tool.MinifyOutput.Contains("green", StringComparison.Ordinal); i++)
            await Task.Delay(50);
        Assert.EndsWith("green}", tool.MinifyOutput, StringComparison.Ordinal);
        Assert.Contains("smaller", tool.MinifySaved, StringComparison.Ordinal);
    });
}
