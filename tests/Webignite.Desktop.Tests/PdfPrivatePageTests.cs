using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Webignite.Desktop.ViewModels;
using Webignite.Desktop.Views;
using Webignite.Tools;

namespace Webignite.Desktop.Tests;

/// <summary>Blacking out and locking in the PDF tools, as the person does it.</summary>
public sealed class PdfPrivatePageTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("webignite-pdf-").FullName;

    public void Dispose() => Directory.Delete(root, recursive: true);

    // A page with a name and an ID number on it, typed on a white picture in the PDF tools themselves.
    private async Task<string> Form(AppServices services)
    {
        var picture = Path.Combine(root, "white.png");
        using (var white = PictureViewModel.ToBitmap([.. Enumerable.Repeat((byte)255, 300 * 400 * 4)], 300, 400))
            white.Save(picture, new PngBitmapEncoderOptions());
        using var pdf = new PdfViewModel(services);
        await pdf.Open([picture]);
        await pdf.FillInCommand.ExecuteAsync(null);
        pdf.Filling!.PlaceAt(0.1, 0.2)!.Text = "Lucy Dawson";
        pdf.Filling.PlaceAt(0.1, 0.4)!.Text = "ID 8001015009087";
        var made = Path.Combine(root, "form.pdf");
        await pdf.SaveAs(made);
        return made;
    }

    private static string Read(string path) => PdfText.Read(File.ReadAllBytes(path));

    [Fact]
    public Task Numbers_and_words_blacked_out_are_gone_from_the_saved_file() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var form = await Form(app.Services);
        Assert.Contains("8001015009087", Read(form), StringComparison.Ordinal);
        using var pdf = new PdfViewModel(app.Services);
        await pdf.Open([form]);
        Assert.False(pdf.Changed);

        await pdf.BlackOutNumbersCommand.ExecuteAsync(null);
        Assert.True(pdf.Changed);
        Assert.Equal("blacked out", pdf.Pages[0].Mark);
        pdf.WordsToHide = "nobody";
        await pdf.BlackOutWordsCommand.ExecuteAsync(null);
        Assert.StartsWith("Nothing new found", pdf.Message, StringComparison.Ordinal);

        var made = Path.Combine(root, "sent.pdf");
        await pdf.SaveAs(made);
        Assert.DoesNotContain("8001015009087", Read(made), StringComparison.Ordinal);
        Assert.Contains("nothing under it is left", pdf.Message, StringComparison.Ordinal);
        Assert.Contains("8001015009087", Read(form), StringComparison.Ordinal);
    });

    [Fact]
    public Task A_password_locks_what_is_saved_and_is_asked_for_when_opened() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var form = await Form(app.Services);
        var made = Path.Combine(root, "locked.pdf");
        using (var pdf = new PdfViewModel(app.Services))
        {
            await pdf.Open([form]);
            (pdf.NewPassword, pdf.RepeatPassword) = ("karoo", "karoo");
            Assert.False(pdf.UsePassword());
            (pdf.NewPassword, pdf.RepeatPassword) = ("karoo rain", "karoo rian");
            Assert.False(pdf.UsePassword());
            Assert.Equal("The two aren't the same.", pdf.PasswordProblem);
            pdf.RepeatPassword = "karoo rain";
            Assert.True(pdf.UsePassword());
            Assert.Equal("", pdf.NewPassword);
            Assert.True(pdf.HoldsWork);
            await pdf.SaveAs(made);
        }
        Assert.True(PdfEdit.IsLocked(await File.ReadAllBytesAsync(made)));

        using var again = new PdfViewModel(app.Services);
        await again.Open([made]);
        Assert.Empty(again.Pages);
        again.Unlocking!.Password = "something else";
        await again.Unlocking.OpenCommand.ExecuteAsync(null);
        Assert.Equal("That isn't its password.", again.Unlocking!.Problem);
        again.Unlocking.Password = "karoo rain";
        await again.Unlocking.OpenCommand.ExecuteAsync(null);
        Assert.Null(again.Unlocking);
        Assert.Single(again.Pages);
        // Opened only to look, there is nothing to save, and saved again it stays locked until the password is taken off.
        Assert.False(again.Changed);
        Assert.True(again.HasPassword);
        again.TakeOffPasswordCommand.Execute(null);
        await again.SaveCommand.ExecuteAsync(null);
        Assert.False(PdfEdit.IsLocked(await File.ReadAllBytesAsync(made)));
        Assert.Contains("Lucy Dawson", Read(made), StringComparison.Ordinal);
    });

    [Fact]
    public Task A_box_is_dragged_over_the_page_and_a_click_leaves_none() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        using var pdf = new PdfViewModel(app.Services);
        await pdf.Open([await Form(app.Services)]);
        var window = new Window { Content = new PdfView { DataContext = pdf }, Width = 1100, Height = 900 };
        window.Show();
        await pdf.DrawBlackCommand.ExecuteAsync(null);
        window.UpdateLayout();
        var page = window.GetVisualDescendants().OfType<Panel>().Single(p => p.Name == "FillPage");
        Point At(double x, double y) => page.TranslatePoint(new(page.Bounds.Width * x, page.Bounds.Height * y), window)!.Value;

        window.MouseDown(At(0.5, 0.45), MouseButton.Left, RawInputModifiers.LeftMouseButton);
        window.MouseMove(At(0.05, 0.35), RawInputModifiers.LeftMouseButton);
        window.MouseUp(At(0.05, 0.35), MouseButton.Left);
        var box = Assert.Single(pdf.Filling!.Stamps);
        Assert.True(box.IsBlack);
        Assert.Equal(0.05, box.X, 2);
        Assert.Equal(0.35, box.Y, 2);
        Assert.Equal(0.45, box.Width, 2);
        Assert.Equal(0.1, box.Height, 2);
        window.MouseDown(At(0.5, 0.6), MouseButton.Left, RawInputModifiers.LeftMouseButton);
        window.MouseUp(At(0.5, 0.6), MouseButton.Left);
        Assert.Single(pdf.Filling.Stamps);
        pdf.Filling.DoneCommand.Execute(null);
        var made = Path.Combine(root, "boxed.pdf");
        await pdf.SaveAs(made);
        Assert.DoesNotContain("8001015009087", Read(made), StringComparison.Ordinal);
        window.Close();
    });
}
