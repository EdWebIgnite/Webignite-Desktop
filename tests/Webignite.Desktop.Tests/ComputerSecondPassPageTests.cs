using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Webignite.Core.Files;
using Webignite.Core.Tools;
using Webignite.Desktop.Files;
using Webignite.Desktop.ViewModels;
using Webignite.Desktop.Views;

namespace Webignite.Desktop.Tests;

/// <summary>The Computer finds of the second pass in docs/bug-review.md, as the person meets them on the page.</summary>
public sealed class ComputerSecondPassPageTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("webignite-computer2-").FullName;

    public void Dispose() => Directory.Delete(root, recursive: true);

    private string Put(string name, string words = "words")
    {
        var path = Path.Combine(root, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, words);
        return path;
    }

    private static WriteableBitmap Picture(int width = 40, int height = 30) => PictureViewModel.ToBitmap(new byte[width * height * 4], width, height);

    private string PutPicture(string name)
    {
        var path = Path.Combine(root, name);
        using var picture = Picture();
        picture.Save(path, new PngBitmapEncoderOptions());
        return path;
    }

    private static Mark Arrow() => new(MarkKind.Arrow, new Rgb(200, 30, 30), [new MarkPoint(2, 2), new MarkPoint(20, 20)]);

    [Fact]
    public Task A_mark_taken_off_after_saving_is_asked_about() => Ui.Run(() =>
    {
        using var app = new TestApp();
        using var markup = new MarkupViewModel(app.Services);
        markup.Show(Picture());
        markup.Add(Arrow());
        markup.Add(new Mark(MarkKind.Pin, new Rgb(200, 30, 30), [new MarkPoint(5, 5)]));
        markup.SavedAs(Path.Combine(root, "shot.png"));
        Assert.False(markup.HasUnsavedMarks);

        // A note changed: the picture is still the one saved, but the note isn't kept anywhere.
        markup.SetComment(1, "Make this bigger");
        Assert.True(markup.HasUnsavedMarks);
        Assert.True(markup.HasSaved);

        markup.SavedAs(Path.Combine(root, "shot.png"));
        markup.UndoCommand.Execute(null);
        Assert.Null(markup.SavedPath);
        Assert.True(markup.HasUnsavedMarks);
    });

    [Fact]
    public Task Mark_up_leaves_the_keys_of_a_page_beside_it_alone() => Ui.Run(() =>
    {
        using var app = new TestApp();
        using var markup = new MarkupViewModel(app.Services);
        markup.Show(Picture());
        markup.Add(Arrow());
        var other = new Button { Content = "In a page beside it" };
        var page = new UserControl { DataContext = new StandInPage(), Content = other };
        var window = new Window { Width = 1000, Height = 600, Content = new StackPanel { Children = { page, new MarkupView { DataContext = markup } } } };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var ctrl = Here.IsMac ? RawInputModifiers.Meta : RawInputModifiers.Control;

        other.Focus();
        window.KeyPress(Key.Z, ctrl, PhysicalKey.Z, "z");
        Assert.Single(markup.Marks);

        window.FocusManager!.Focus(null);
        window.KeyPress(Key.Z, ctrl, PhysicalKey.Z, "z");
        Assert.Empty(markup.Marks);
        window.Close();
    });

    private sealed class StandInPage : ViewModelBase, IHoldsWork
    {
        public bool HoldsWork => true;
    }

    [Fact]
    public Task A_blur_takes_the_colour_under_it_on_a_scan_too() => Ui.Run(() =>
    {
        // 192 dots an inch, as a scan or a Mac's screenshot says: red on the left half, blue on the right.
        using var scan = new WriteableBitmap(new PixelSize(80, 40), new Vector(192, 192), Avalonia.Platform.PixelFormat.Bgra8888, Avalonia.Platform.AlphaFormat.Premul);
        using (var frame = scan.Lock())
        {
            for (var y = 0; y < 40; y++)
            {
                for (var x = 0; x < 80; x++)
                    System.Runtime.InteropServices.Marshal.WriteInt32(frame.Address, y * frame.RowBytes + x * 4, unchecked((int)(x < 40 ? 0xFFFF0000 : 0xFF0000FF)));
            }
        }
        var png = Controls.MarkupCanvas.RenderPng(scan, [new Mark(MarkKind.Blur, new Rgb(0, 0, 0), [new MarkPoint(50, 10), new MarkPoint(70, 30)])]);
        var (pixels, width, _) = Webignite.Tools.PictureTools.Bgra(png);
        var middle = (20 * width + 60) * 4;
        Assert.True(pixels[middle] > pixels[middle + 2] + 100, $"The blurred part is blue, as what it covers, not {pixels[middle]} {pixels[middle + 1]} {pixels[middle + 2]}.");
    });

    [Fact]
    public Task A_pdf_saved_somewhere_else_is_the_one_worked_on() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var (one, two) = (PutPicture("one.png"), PutPicture("two.png"));
        using var pdf = new PdfViewModel(app.Services);
        // One that can't be read doesn't hold up the other two.
        await pdf.Open([one, Put("broken.pdf"), two]);
        Assert.Equal(2, pdf.Pages.Count);
        Assert.Equal(2, pdf.Pages[1].Number);
        Assert.True(pdf.MessageIsProblem);
        Assert.Contains("broken.pdf", pdf.Message, StringComparison.Ordinal);
        Assert.True(pdf.HoldsWork);

        var made = Path.Combine(root, "both.pdf");
        await pdf.SaveAs(made);
        Assert.False(pdf.Changed);
        Assert.Equal(made, pdf.Main!.Path);
        Assert.Equal("both.pdf", pdf.Title);
        Assert.True(pdf.CanSaveInPlace);
        Assert.Equal(["both.pdf", "broken.pdf", "one.png", "two.png"], Directory.GetFiles(root).Select(Path.GetFileName).Order());
    });

    [Fact]
    public Task Words_on_a_pdf_page_still_open_are_kept() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        using var pdf = new PdfViewModel(app.Services);
        await pdf.Open([PutPicture("one.png")]);
        var made = Path.Combine(root, "one.pdf");
        await pdf.SaveAs(made);
        Assert.False(pdf.HoldsWork);

        await pdf.FillInCommand.ExecuteAsync(pdf.Pages[0]);
        Assert.NotNull(pdf.Filling);
        Assert.False(pdf.HoldsWork);
        pdf.Filling!.Tool = FillTool.Text;
        pdf.Filling.PlaceAt(0.2, 0.2)!.Text = "Paid in full";
        Assert.True(pdf.HoldsWork);

        await pdf.SaveCommand.ExecuteAsync(null);
        Assert.False(pdf.Changed);
        Assert.Contains("Paid in full", Webignite.Tools.PdfText.Read(await File.ReadAllBytesAsync(made)), StringComparison.Ordinal);
    });

    [Fact]
    public Task Duplicates_never_delete_the_last_copy() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var (one, two) = (Put("one.txt", "same"), Put("two.txt", "same"));
        using var tool = new DuplicatesToolViewModel(app.Services);
        tool.ShowDuplicates([new DuplicateSet(4, [one, two])]);
        var ticked = tool.DuplicateSets[0].Files[1];
        ticked.IsTicked = true;
        // The copy that was to stay went another way since the search.
        File.Delete(ticked.Path == one ? two : one);
        await tool.RecycleDuplicatesCommand.ExecuteAsync(null);
        Assert.True(File.Exists(ticked.Path));
        Assert.Empty(tool.DuplicateSets);
        Assert.False(tool.DuplicatesBusy);
    });

    [Fact]
    public Task A_second_search_for_duplicates_replaces_the_first() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        for (var i = 0; i < 300; i++)
            Put($"first/{i}.txt", "first" + i / 2);
        Put("second/a.txt", "second");
        Put("second/b.txt", "second");
        using var tool = new DuplicatesToolViewModel(app.Services);
        tool.StartDuplicates(Path.Combine(root, "first"));
        tool.StartDuplicates(Path.Combine(root, "second"));
        for (var i = 0; i < 100 && tool.DuplicatesBusy; i++)
            await Task.Delay(50);
        Assert.Equal(["a.txt", "b.txt"], tool.DuplicateSets.Single().Files.Select(f => f.Name).Order());
    });

    private sealed class NoVideo : IVideoTools
    {
        public TimeSpan Length(string path) => TimeSpan.FromSeconds(5);
        public RecordingFrame? FrameAt(string path, TimeSpan at) => null;
        public void Trim(string path, string output, TimeSpan start, TimeSpan end) => File.Copy(path, output);
    }

    [Fact]
    public Task A_recording_cut_again_after_saving_isnt_saved_any_more() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        using var markup = new MarkupViewModel(app.Services);
        markup.ShowRecording(Put("take.mp4"), TimeSpan.FromSeconds(5), new NoVideo(), null);
        var recording = markup.Recording!;
        Assert.True(await recording.SaveTo(Path.Combine(root, "kept.mp4")));
        Assert.True(recording.HasSaved);
        recording.End = 3;
        Assert.False(recording.HasSaved);
        Assert.True(markup.HasUnsavedRecording);
    });

    [Fact]
    public Task A_snippet_being_written_stays_when_another_comes_back() => Ui.Run(() =>
    {
        using var app = new TestApp();
        Action? undo = null;
        app.Services.ShowNote = (_, _, act) => undo = act;
        app.Services.Settings.Snippets = new SnippetSettings { Items = [new Snippet("1", "Bank details", "", "Account 123")] };
        var snippets = new SnippetsToolViewModel(app.Services);
        snippets.EditSnippet(app.Services.Settings.Snippets.Items[0]);
        snippets.RemoveSnippetCommand.Execute(null);
        snippets.EditSnippet(null);
        undo!();
        Assert.True(snippets.IsEditingSnippet);
        Assert.Single(app.Services.Settings.Snippets.Items);
    });

    [Fact]
    public Task A_minimised_window_comes_back_as_it_was() => Ui.Run(() =>
    {
        Front.Watch();
        var window = new Window { WindowState = WindowState.Maximized };
        window.Show();
        window.WindowState = WindowState.Minimized;
        Front.Bring(window);
        Assert.Equal(WindowState.Maximized, window.WindowState);
        window.Close();
    });

    [Fact]
    public Task A_folder_moved_in_files_is_followed_by_its_favourite() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var folder = Path.GetDirectoryName(Put("Work/plan.txt"))!;
        app.Services.Settings.Files = app.Services.Settings.Files with { Favourites = [folder] };
        var to = Path.Combine(root, "Jobs");
        Directory.Move(folder, to);
        FolderOffers.Moved(app.Services, [(folder, to)]);
        Assert.Equal([to], app.Services.Settings.Files.Favourites);
    });
}
