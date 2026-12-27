#pragma warning disable
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Webignite.Core.Mail;
using Webignite.Data;
using Webignite.Desktop;
using Webignite.Desktop.Controls;
using Webignite.Desktop.ViewModels;
using Webignite.Desktop.Views;
using Webignite.Mail;

namespace WinCheck;

internal static class Program
{
    static readonly List<string> Failures = [];
    static string Out = "wincheck";
    static void Log(string t) => Console.WriteLine($"{DateTime.Now:HH:mm:ss.fff} {t}");
    static void Check(string what, bool ok) { Log((ok ? "OK    " : "FAIL  ") + what); if (!ok) Failures.Add(what); }

    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Length > 0) Out = args[0];
        Directory.CreateDirectory(Out);
        var data = Directory.CreateTempSubdirectory("ignis-wincheck-").FullName;
        Environment.SetEnvironmentVariable(DataPaths.EnvironmentVariable, data);
        var services = AppServices.ForDemo(new LocalStore(Path.Combine(data, "check.db"), new Vault(RandomNumberGenerator.GetBytes(32))));
        DemoLoader.LoadIfEmpty(services, DateOnly.FromDateTime(DateTime.Today));
        services.Settings.Appearance = new AppearanceSettings { Motion = Motion.Full, Theme = Theme.Dark, Style = LookStyle.Airy };
        services.Settings.ComposeInWindow = true;
        App.Services = services;
        Webignite.Desktop.Background.CatchUnhandled();
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log("UNHANDLED " + e.ExceptionObject);
        AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().LogToTrace()
            .AfterSetup(_ => Avalonia.Logging.Logger.Sink = new AvaloniaLog(Avalonia.Logging.Logger.Sink)).SetupWithoutStarting();
        Dispatcher.UIThread.UnhandledException += (_, e) => { Log("SCREEN ERROR " + e.Exception); e.Handled = true; };
        using var done = new CancellationTokenSource();
        Dispatcher.UIThread.Post(async () =>
        {
            try { await Run(services, args.Contains("nospell")); }
            catch (Exception e) { Failures.Add("crashed"); Log(e.ToString()); }
            done.Cancel();
        });
        Dispatcher.UIThread.MainLoop(done.Token);
        foreach (var f in Directory.EnumerateFiles(data, "*.log", SearchOption.AllDirectories)) Log("APP LOG\n" + File.ReadAllText(f));
        Log($"{Failures.Count} failed");
        return Failures.Count;
    }

    static async Task Run(AppServices services, bool noSpell)
    {
        if (noSpell) services.Settings.SpellCheck = services.Settings.SpellCheck with { On = false };
        var vm = new MainViewModel(services);
        var window = new MainWindow { DataContext = vm, Width = 1000, Height = 680 };
        window.Show();
        await Task.Delay(2500);
        vm.GoTo(Webignite.Desktop.Page.Mail);
        await Task.Delay(1500);
        Shot("0-main");
        var account = services.Store.ListMailAccounts().First(a => a.Id == DemoLoader.MailAccountId);
        var answered = services.Store.ListMailSummaries(account.Id, "INBOX").OrderByDescending(m => m.Date).First();
        for (uint round = 1; round <= 6; round++)
        {
            var reply = round % 2 == 0;
            var draft = reply ? MailComposer.Reply(services.Store.GetMailBody(account.Id, "INBOX", answered.Uid)!, account, [account.Address], all: true)
                : new OutgoingMail { AccountId = account.Id, To = [new("Lucy Field", "lucy@example.com")], Subject = "Proofs " + round };
            draft = draft with { Body = string.Join("\n\n", Enumerable.Range(1, 30).Select(i => $"Paragraph {i} round{round}. The proofz are attachd for the brochure, shout if anythin needs changing before we print. {Word(round * 100 + (uint)i)}")) + Replies.StartBody(account.Signature) };
            var message = MailComposer.Build(draft, account);
            message.Headers.Add(MailComposer.DraftedByHeader, "Claude");
            services.Store.SaveMailBody(account.Id, "Drafts", 9000 + round, MailComposer.ToBytes(message));
            services.Store.SaveMailSummaries([new MailSummary { AccountId = account.Id, Folder = "Drafts", Uid = 9000 + round, MessageId = message.MessageId, Date = DateTimeOffset.Now,
                From = new(account.DisplayName, account.Address), To = draft.To, Subject = draft.Subject, Seen = true, Preview = "x" }]);
            vm.Mail.Reload();
            vm.Mail.Open(vm.Mail.Mailboxes[0].Folders.First(f => f.Kind == FolderKind.FromAssistants));
            await Task.Delay(400);
            var row = vm.Mail.AssistantsPart.Items.First(i => i.Entry.Draft?.Mail.Uid == 9000 + round);
            var clock = Stopwatch.StartNew();
            await row.OpenCommand.ExecuteAsync(null);
            Log($"open took {clock.ElapsedMilliseconds} ms");
            await Task.Delay(1500);
            var compose = window.ComposeWindows.FirstOrDefault();
            Check($"{round}: the draft opens in a window", compose is not null);
            if (compose is null) return;
            var scroll = compose.GetVisualDescendants().OfType<ScrollViewer>().First(s => s.Name == "BodyScroll");
            var at = scroll.PointToScreen(new Point(scroll.Bounds.Width / 2, scroll.Bounds.Height / 2));
            Log($"window {compose.Position} {compose.Bounds} body {scroll.Bounds} extent {scroll.Extent} spelling {services.Spelling?.Language ?? "none"}");
            var before = Shot($"{round}-opened");
            SetCursorPos(at.X, at.Y);
            await Task.Delay(200);
            for (var i = 0; i < 4; i++) { mouse_event(0x0800, 0, 0, -120, 0); await Task.Delay(120); }
            await Task.Delay(500);
            var after = Shot($"{round}-scrolled");
            Check($"{round}: the wheel scrolls it ({scroll.Offset.Y})", scroll.Offset.Y > 20);
            Check($"{round}: and the screen shows it", !before.AsSpan().SequenceEqual(after));
            mouse_event(0x0002, 0, 0, 0, 0); mouse_event(0x0004, 0, 0, 0, 0);
            await Task.Delay(300);
            foreach (var c in "Morning ") { Type(c); await Task.Delay(40); }
            await Task.Delay(500);
            Shot($"{round}-typed");
            Check($"{round}: typing goes in", vm.Mail.Composer!.Body.Contains("Morning ", StringComparison.Ordinal));
            compose.WindowState = WindowState.Maximized;
            await Task.Delay(700);
            Shot($"{round}-maximised");
            compose.WindowState = WindowState.Normal;
            await Task.Delay(400);
            vm.Mail.Composer!.DiscardCommand.Execute(null);
            await Task.Delay(500);
        }
        Shot("9-main-after");
    }

    static string Word(uint n) { var s = ""; for (n += 7000; n > 0; n /= 26) s += (char)('a' + n % 26); return s + "ish"; }

    static void Type(char c)
    {
        var inputs = new INPUT[2];
        inputs[0].type = inputs[1].type = 1;
        inputs[0].scan = inputs[1].scan = c;
        inputs[0].flags = 4; inputs[1].flags = 4 | 2;
        SendInput(2, inputs, Marshal.SizeOf<INPUT>());
    }

    // The screen as it shows, not as the app thinks it drew it.
    static byte[] Shot(string name)
    {
        int w = GetSystemMetrics(0), h = GetSystemMetrics(1);
        var screen = GetDC(0); var dc = CreateCompatibleDC(screen); var bmp = CreateCompatibleBitmap(screen, w, h);
        var old = SelectObject(dc, bmp);
        BitBlt(dc, 0, 0, w, h, screen, 0, 0, 0x00CC0020 | 0x40000000);
        SelectObject(dc, old);
        var info = new byte[40];
        BitConverter.GetBytes(40).CopyTo(info, 0); BitConverter.GetBytes(w).CopyTo(info, 4); BitConverter.GetBytes(-h).CopyTo(info, 8);
        info[12] = 1; info[14] = 32;
        var pixels = new byte[w * h * 4];
        GetDIBits(dc, bmp, 0, (uint)h, pixels, info, 0);
        DeleteObject(bmp); DeleteDC(dc); ReleaseDC(0, screen);
        var file = new byte[54 + pixels.Length];
        file[0] = (byte)'B'; file[1] = (byte)'M'; BitConverter.GetBytes(file.Length).CopyTo(file, 2); file[10] = 54;
        info.CopyTo(file, 14); pixels.CopyTo(file, 54);
        using var image = new Avalonia.Media.Imaging.Bitmap(new MemoryStream(file));
        using var to = File.Create(Path.Combine(Out, name + ".png"));
        image.Save(to, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        return pixels;
    }

    [StructLayout(LayoutKind.Explicit, Size = 40)]
    struct INPUT { [FieldOffset(0)] public uint type; [FieldOffset(8)] public ushort key; [FieldOffset(10)] public ushort scan; [FieldOffset(12)] public uint flags; }
    [DllImport("user32.dll")] static extern uint SendInput(uint n, INPUT[] inputs, int size);
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] static extern void mouse_event(uint flags, int x, int y, int data, nint extra);
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int i);
    [DllImport("user32.dll")] static extern nint GetDC(nint w);
    [DllImport("user32.dll")] static extern int ReleaseDC(nint w, nint dc);
    [DllImport("gdi32.dll")] static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] static extern nint CreateCompatibleBitmap(nint dc, int w, int h);
    [DllImport("gdi32.dll")] static extern nint SelectObject(nint dc, nint o);
    [DllImport("gdi32.dll")] static extern bool BitBlt(nint to, int x, int y, int w, int h, nint from, int fx, int fy, uint op);
    [DllImport("gdi32.dll")] static extern int GetDIBits(nint dc, nint bmp, uint start, uint lines, byte[] bits, byte[] info, uint use);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(nint o);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(nint dc);
}
