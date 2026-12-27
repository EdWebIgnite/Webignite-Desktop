using System.Security.Cryptography;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Webignite.Core.Mail;
using Webignite.Data;
using Webignite.Desktop;
using Webignite.Desktop.ViewModels;
using Webignite.Desktop.Views;
using Webignite.Mail;

namespace WinCheck;

/// <summary>
/// Opens mail Claude drafted in its own window on a real Windows screen, as Mail's From Claude and ChatGPT does, and
/// scrolls and types in it with the real mouse and keys. What the screen itself shows is compared, because a window
/// that has stopped drawing still takes them. Usage: IgnisWinCheck [folder for the pictures]. Throwaway demo data.
/// </summary>
internal static class Program
{
    private const uint FirstUid = 9000;
    private const uint Drafts = 6;
    private static readonly List<string> failures = [];
    private static string output = "wincheck";

    [STAThread]
    public static int Main(string[] args)
    {
        output = args.Length > 0 ? args[0] : output;
        Directory.CreateDirectory(output);
        var data = Directory.CreateTempSubdirectory("ignis-wincheck-").FullName;
        Environment.SetEnvironmentVariable(DataPaths.EnvironmentVariable, data);
        var services = AppServices.ForDemo(new LocalStore(Path.Combine(data, "check.db"), new Vault(RandomNumberGenerator.GetBytes(32))));
        DemoLoader.LoadIfEmpty(services, DateOnly.FromDateTime(DateTime.Today));
        services.Settings.Appearance = new AppearanceSettings { Theme = Theme.Dark, Style = LookStyle.Airy };
        services.Settings.ComposeInWindow = true;
        App.Services = services;
        AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().LogToTrace().SetupWithoutStarting();
        Dispatcher.UIThread.UnhandledException += (_, e) =>
        {
            Check("No error on the screen's thread: " + e.Exception, false);
            e.Handled = true;
        };
        using var done = new CancellationTokenSource();
        Dispatcher.UIThread.Post(() => RunAsync(services, done).Forget("Checking a drafted mail"));
        Dispatcher.UIThread.MainLoop(done.Token);
        Console.WriteLine(failures.Count == 0 ? "All held." : $"{failures.Count} didn't hold.");
        return failures.Count == 0 ? 0 : 1;
    }

    private static void Check(string what, bool ok)
    {
        Console.WriteLine((ok ? "OK    " : "FAIL  ") + what);
        if (!ok)
            failures.Add(what);
    }

    private static async Task RunAsync(AppServices services, CancellationTokenSource done)
    {
        try
        {
            var vm = new MainViewModel(services);
            var window = new MainWindow { DataContext = vm, Width = 1000, Height = 680 };
            window.Show();
            await Task.Delay(2000);
            vm.GoTo(Webignite.Desktop.Page.Mail);
            await Task.Delay(1000);
            Check("Windows has a spell checker here, so this tries what a person's PC does", services.Spelling?.IsWrong("attachd") == true);
            for (uint draft = 1; draft <= Drafts; draft++)
                await TryAsync(services, vm, window, draft);
        }
        catch (Exception e)
        {
            Check("The check ran to its end: " + e, false);
            throw;
        }
        finally
        {
            await done.CancelAsync();
        }
    }

    private static async Task TryAsync(AppServices services, MainViewModel vm, MainWindow window, uint number)
    {
        Save(services, FirstUid + number, reply: number % 2 == 0);
        vm.Mail.Reload();
        vm.Mail.Open(vm.Mail.Mailboxes[0].Folders.First(f => f.Kind == FolderKind.FromAssistants));
        await vm.Mail.AssistantsPart.Items.First(i => i.Entry.Draft?.Mail.Uid == FirstUid + number).OpenCommand.ExecuteAsync(null);
        await Task.Delay(1500);
        if (window.ComposeWindows.FirstOrDefault() is not { } compose)
        {
            Check($"{number}: the draft opens in a window", false);
            return;
        }
        var body = compose.GetVisualDescendants().OfType<ScrollViewer>().First(s => s.Name == "BodyScroll");
        PixelRect Area() => new(body.PointToScreen(new Point(2, 2)), body.PointToScreen(new Point(body.Bounds.Width - 2, body.Bounds.Height - 2)));
        byte[] Shot(string name) => Screen.Shot(Area(), Path.Combine(output, $"{number}-{name}.png"));

        var opened = Shot("opened");
        var middle = Area().Center;
        Screen.PointAt(middle.X, middle.Y);
        await Task.Delay(200);
        for (var i = 0; i < 4; i++)
        {
            Screen.WheelDown();
            await Task.Delay(100);
        }
        await Task.Delay(500);
        var scrolled = Shot("scrolled");
        Check($"{number}: the wheel scrolls it", body.Offset.Y > 20);
        Check($"{number}: and the screen shows it scrolled", !opened.AsSpan().SequenceEqual(scrolled));

        Screen.Click();
        await Task.Delay(200);
        foreach (var letter in "Morning")
        {
            Screen.Type(letter);
            await Task.Delay(30);
        }
        await Task.Delay(500);
        Check($"{number}: typing goes in", vm.Mail.Composer?.Body.Contains("Morning", StringComparison.Ordinal) == true);
        Check($"{number}: and the screen shows it typed", !scrolled.AsSpan().SequenceEqual(Shot("typed")));
        vm.Mail.Composer?.DiscardCommand.Execute(null);
        await Task.Delay(300);
    }

    // Saved as create_draft saves one, long enough to scroll and with words Windows doesn't know.
    private static void Save(AppServices services, uint uid, bool reply)
    {
        var account = services.Store.ListMailAccounts().First(a => a.Id == DemoLoader.MailAccountId);
        var answered = services.Store.ListMailSummaries(account.Id, "INBOX").OrderByDescending(m => m.Date).First();
        var mail = reply ? MailComposer.Reply(services.Store.GetMailBody(account.Id, "INBOX", answered.Uid)!, account, [account.Address], all: true)
            : new OutgoingMail { AccountId = account.Id, To = [new("Lucy Field", "lucy@example.com")], Subject = "Brochure proofs" };
        mail = mail with
        {
            Body = string.Join("\n\n", Enumerable.Range(1, 30).Select(i =>
                $"Paragraph {i}. The proofz are attachd for the brochure, shout if anythin needs changing before we print. {Unseen(uid * 100 + (uint)i)}"))
                + Replies.StartBody(account.Signature),
        };
        var message = MailComposer.Build(mail, account);
        message.Headers.Add(MailComposer.DraftedByHeader, "Claude");
        services.Store.SaveMailBody(account.Id, "Drafts", uid, MailComposer.ToBytes(message));
        services.Store.SaveMailSummaries([new MailSummary
        {
            AccountId = account.Id, Folder = "Drafts", Uid = uid, MessageId = message.MessageId, Date = DateTimeOffset.Now,
            From = new(account.DisplayName, account.Address), To = mail.To, Subject = mail.Subject, Seen = true,
        }]);
    }

    // A word not asked about before, so every draft has something for the checker to look up.
    private static string Unseen(uint number)
    {
        var word = "";
        for (; number > 0; number /= 26)
            word += (char)('a' + number % 26);
        return word;
    }
}
