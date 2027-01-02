using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Tools;

namespace Webignite.Desktop.ViewModels;

// Keeping what is in a PDF from others: black boxes over words and numbers, which are taken out of the file as it is
// saved, and a password to open it with.
public sealed partial class PdfViewModel
{
    // Blacking out

    private bool HasBlack => stamps.Any(s => s.Black);

    /// <summary>Words to find on every page and black out.</summary>
    [ObservableProperty] public partial string WordsToHide { get; set; } = "";

    [RelayCommand]
    private Task DrawBlack() => ShowLarge(FillTool.Black);

    [RelayCommand]
    private Task BlackOutNumbers() => FindAndBlackOut(null);

    [RelayCommand]
    private Task BlackOutWords()
    {
        if (WordsToHide.Trim().Length > 0)
            return FindAndBlackOut(WordsToHide);
        Say("Type what to black out first.", problem: false);
        return Task.CompletedTask;
    }

    private Task FindAndBlackOut(string? words) => Busy("Couldn't look through the pages", async () =>
    {
        // Looked for in what was filled in as well.
        var built = await Build(Plan, [.. stamps.Where(s => !s.Black)]);
        var (boxes, wordless) = await Task.Run(() => Find(built, words));
        var fresh = PdfBlackout.NotYet(boxes, stamps);
        Say(PdfBlackout.Say(fresh, wordless), problem: false);
        if (fresh.Count == 0)
            return;
        stamps.AddRange(fresh);
        Touch();
        ShowStamps(fresh.Select(s => s.Page).Distinct());
    });

    private static (IReadOnlyList<PdfStamp> Boxes, int Wordless) Find(byte[] pdf, string? words) => Webignite.Tools.PdfEdit.FindToBlackOut(pdf, words);

    // The small pictures of these pages drawn again with what was put on them, as they will be in the file.
    private void ShowStamps(IEnumerable<int> pages)
    {
        foreach (var index in pages.ToList())
        {
            var on = stamps.Where(s => s.Page == index).ToList();
            Pages[index].Mark = on.Any(s => s.Black) ? "blacked out" : on.Count > 0 ? "filled in" : "";
            DrawAgain(Pages[index], [.. on.Select(s => s with { Page = 0 })]).Forget("Drawing a page");
        }
    }

    private async Task DrawAgain(PdfPageRow row, IReadOnlyList<PdfStamp> on)
    {
        var (version, turns) = (drawVersion, row.Page.Turns);
        var drawing = ++row.Drawing;
        var built = await Build([row.Page], on);
        var (drawn, _) = await Task.Run(() => Render(built, 170, 1));
        // Changed again meanwhile, taken out, or the page closed.
        if (version != drawVersion || drawing != row.Drawing || !Pages.Contains(row))
            drawn[0].Dispose();
        else
            row.Show(drawn[0], turns);
    }

    // The password

    private string? password;

    /// <summary>What this makes opens only with a password.</summary>
    public bool HasPassword => password is not null;

    public string PasswordText => HasPassword
        ? "It has a password. Type another to change it."
        : "The PDF opens only with this password, in any PDF program. Ignis doesn't keep it, so nobody can open the PDF if it is forgotten.";

    [ObservableProperty] public partial string NewPassword { get; set; } = "";
    [ObservableProperty] public partial string RepeatPassword { get; set; } = "";
    [ObservableProperty] public partial string PasswordProblem { get; private set; } = "";

    /// <summary>The password typed twice, for everything made from here on. False with why when it can't be used.</summary>
    public bool UsePassword()
    {
        PasswordProblem = NewPassword.Length < 6 ? "Use at least 6 characters." : NewPassword != RepeatPassword ? "The two aren't the same." : "";
        if (PasswordProblem.Length > 0)
            return false;
        Have(NewPassword);
        Touch();
        Say("It gets its password when you save it.", problem: false);
        return true;
    }

    [RelayCommand]
    private void TakeOffPassword()
    {
        Have(null);
        Touch();
        Say("It opens without a password once you save it.", problem: false);
    }

    private void Have(string? now)
    {
        password = now;
        NewPassword = RepeatPassword = PasswordProblem = "";
        OnPropertyChanged(nameof(HasPassword));
        OnPropertyChanged(nameof(PasswordText));
    }

    // What is written to disk: locked when it has a password.
    private Task<byte[]> Finished(byte[] built) => password is { } with ? Task.Run(() => Lock(built, with)) : Task.FromResult(built);

    private static byte[] Lock(byte[] pdf, string password) => Webignite.Tools.PdfLock.Lock(pdf, password);

    private static bool IsLocked(byte[] pdf) => Webignite.Tools.PdfEdit.IsLocked(pdf);

    private static byte[]? Unlock(byte[] pdf, string password) => Webignite.Tools.PdfEdit.Unlock(pdf, password);

    // Opening one that is locked

    private readonly Queue<(string Path, byte[] Data)> locked = [];

    /// <summary>The locked PDF whose password is asked for, or null.</summary>
    [ObservableProperty] public partial PdfUnlock? Unlocking { get; private set; }

    private void AskForPassword() => Unlocking = locked.TryPeek(out var next) ? new PdfUnlock(Path.GetFileName(next.Path), OpenLocked, SkipLocked) : null;

    private void SkipLocked()
    {
        locked.TryDequeue(out _);
        AskForPassword();
    }

    private Task OpenLocked(PdfUnlock asked) => Busy("Couldn't open it", async () =>
    {
        if (!locked.TryPeek(out var next) || asked.Password is not { Length: > 0 } typed)
            return;
        if (await Task.Run(() => Unlock(next.Data, typed)) is not { } data)
        {
            asked.Problem = "That isn't its password.";
            return;
        }
        var count = await Task.Run(() => PageCount(data));
        locked.Dequeue();
        Add(next.Path, data, isPdf: true, count);
        // Saved again, it keeps the password it came with.
        if (!HasPassword)
            Have(typed);
        Opened();
        AskForPassword();
    });
}

/// <summary>A locked PDF being opened: its name, and the password typed for it.</summary>
public sealed partial class PdfUnlock(string name, Func<PdfUnlock, Task> open, Action cancel) : ViewModelBase
{
    public string Name => name;

    [ObservableProperty] public partial string Password { get; set; } = "";
    [ObservableProperty] public partial string Problem { get; set; } = "";

    [RelayCommand]
    private Task Open() => open(this);

    [RelayCommand]
    private void Cancel() => cancel();
}
