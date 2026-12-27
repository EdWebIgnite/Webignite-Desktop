using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Webignite.Core.Writing;
using Webignite.Desktop.Controls;

namespace Webignite.Desktop.Tests;

/// <summary>
/// Spell check never gets in the way of drawing. Windows' checker is another program: asked while the window was being
/// drawn, Windows let other work in, the drawing broke, and a draft that opened full of text looked frozen from then on.
/// </summary>
public sealed class SpellingWhileDrawingTests
{
    private sealed class Checker(Action asked, bool offScreen = false) : ISpelling
    {
        public string Language => "en-GB";
        public int Revision => 0;
        public bool OffScreen => offScreen;
        public int Asked { get; private set; }

        public bool IsWrong(string word)
        {
            Asked++;
            asked();
            return word == "proofz";
        }

        public IReadOnlyList<string> Suggest(string word) => ["proofs"];
        public void Add(string word) { }
        public void Ignore(string word) { }
    }

    private static (Window Window, RichTextEditor Editor, ScrollViewer Scroll) Open()
    {
        var text = string.Join("\n\n", Enumerable.Range(1, 40).Select(i => $"Paragraph {i}. The proofz are attached, shout if anything needs changing."));
        var editor = new RichTextEditor { Document = RichText.FromText(text) };
        var scroll = new ScrollViewer { Content = editor };
        return (new Window { Width = 500, Height = 300, Content = scroll }, editor, scroll);
    }

    private static byte[] Picture(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        using var frame = window.CaptureRenderedFrame()!;
        var bytes = new byte[frame.PixelSize.Width * frame.PixelSize.Height * 4];
        using var pixels = new WriteableBitmap(frame.PixelSize, frame.Dpi, PixelFormat.Bgra8888, AlphaFormat.Premul);
        using var into = pixels.Lock();
        frame.CopyPixels(into);
        System.Runtime.InteropServices.Marshal.Copy(into.Address, bytes, 0, bytes.Length);
        return bytes;
    }

    [Fact]
    public Task Work_let_in_while_the_checker_is_asked_doesn_t_stop_the_window_drawing() => Ui.Run(() =>
    {
        var (window, editor, scroll) = Open();
        window.Show();
        var plain = Picture(window);

        var width = 500;
        var checker = new Checker(() =>
        {
            window.Width = width = width == 500 ? 501 : 500;
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Render);
        });
        editor.Spelling = checker;
        Dispatcher.UIThread.RunJobs();
        window.Width = 500;
        var marked = Picture(window);
        Assert.True(checker.Asked > 0);
        Assert.False(plain.AsSpan().SequenceEqual(marked), "The misspelt words are marked.");

        scroll.Offset = new Avalonia.Vector(0, 200);
        Assert.False(marked.AsSpan().SequenceEqual(Picture(window)), "The window shows it scrolled.");
        window.Close();
    });

    [Fact]
    public Task A_checker_off_the_screen_s_thread_is_asked_there_and_its_marks_show() => Ui.Run(async () =>
    {
        var (window, editor, _) = Open();
        window.Show();
        var plain = Picture(window);
        var onScreen = false;
        var checker = new Checker(() => onScreen |= Dispatcher.UIThread.CheckAccess(), offScreen: true);
        editor.Spelling = checker;

        var marked = plain;
        for (var i = 0; i < 100 && plain.AsSpan().SequenceEqual(marked); i++)
        {
            await Task.Delay(10);
            marked = Picture(window);
        }
        Assert.False(plain.AsSpan().SequenceEqual(marked));
        Assert.False(onScreen);
        var asked = checker.Asked;
        Picture(window);
        Assert.Equal(asked, checker.Asked);
        window.Close();
    });

    [Fact]
    public Task The_background_checker_opens_and_answers_off_the_screen_s_thread() => Ui.Run(() =>
    {
        var onScreen = false;
        using var checker = new BackgroundSpelling(() =>
        {
            onScreen |= Dispatcher.UIThread.CheckAccess();
            return new Checker(() => onScreen |= Dispatcher.UIThread.CheckAccess());
        });
        Assert.True(checker.IsWrong("proofz"));
        Assert.False(checker.IsWrong("proofs"));
        Assert.Equal(["proofs"], checker.Suggest("proofz"));
        checker.Ignore("proofz");
        Assert.Equal(1, checker.Revision);
        Assert.False(onScreen);

        using var none = new BackgroundSpelling(() => null);
        Assert.False(none.IsWrong("proofz"));
        Assert.Empty(none.Suggest("proofz"));
    });
}
