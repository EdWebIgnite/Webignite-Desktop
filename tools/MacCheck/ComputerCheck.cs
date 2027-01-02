using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using Webignite.Core.Mac;
using Webignite.Core.Mail;
using Webignite.Data;
using Webignite.Desktop;
using Webignite.Desktop.Files;
using Webignite.Tools;

namespace MacCheck;

/// <summary>The parts of Ignis that use the Mac itself, each tried for real.</summary>
internal static class ComputerCheck
{
    public static async Task RunAsync(Action<bool, string> say)
    {
        var folder = Directory.CreateTempSubdirectory("ignis-check-").FullName;
        void Try(string what, Func<bool> check)
        {
            try
            {
                say(check(), what);
            }
#pragma warning disable CA1031 // Whatever went wrong belongs in the report.
            catch (Exception e)
#pragma warning restore CA1031
            {
                say(false, $"{what}: {e.GetType().Name} {e.Message}");
            }
        }

        var key = RandomNumberGenerator.GetBytes(32);
        var before = RandomNumberGenerator.GetBytes(32);
        Try("the Keychain keeps an entry as Ignis made it up to January 2027, and a second isn't made", () =>
            Keychain.Add("Webignite Desktop", MacLock.OldAccount, before) && !Keychain.Add("Webignite Desktop", MacLock.OldAccount, key)
            && Keychain.Read("Webignite Desktop", MacLock.OldAccount)!.SequenceEqual(before));
        Try("a key locked through the Keychain opens again, and isn't on disk in the open", () =>
        {
            var locked = VaultKey.Protect(key);
            return locked.AsSpan().IndexOf(key) < 0 && VaultKey.Unprotect(locked).SequenceEqual(key);
        });
        Try("the key from before was taken over by the Mac's own program, and a second isn't made", () =>
            new KeychainTool().Read("Webignite Desktop", MacLock.Account)!.SequenceEqual(before) && !new KeychainTool().Add("Webignite Desktop", MacLock.Account, key));
        Try("a database is made, closed and opened again with its key", () =>
        {
            Environment.SetEnvironmentVariable(DataPaths.EnvironmentVariable, Path.Combine(folder, "data"));
            using (var store = LocalStore.OpenDefault())
                store.SetSetting("mac-check", "kept");
            using var again = LocalStore.OpenDefault();
            return again.GetSetting<string>("mac-check") == "kept";
        });
        Try("a password is kept for the next start", () =>
        {
            SecretStores.ForThisComputer().Write("Mail/check", "geheim");
            var kept = SecretStores.ForThisComputer().Read("Mail/check") == "geheim";
            SecretStores.ForThisComputer().Delete("Mail/check");
            return kept && SecretStores.ForThisComputer().Read("Mail/check") is null;
        });
        Try("a file goes to the Bin", () =>
        {
            var name = $"ignis check {Guid.NewGuid():N}.txt";
            var file = Path.Combine(folder, name);
            File.WriteAllText(file, "for the Bin");
            FileOps.Delete([file]);
            var bin = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".Trash", name);
            return !File.Exists(file) && File.Exists(bin);
        });
        Try("a file that isn't there is said so, not passed over", () =>
        {
            try
            {
                FileOps.Delete([Path.Combine(folder, "never there.txt")]);
                return false;
            }
            catch (IOException)
            {
                return true;
            }
        });
        Try("a saved attachment is marked as from the internet", () =>
        {
            var file = Path.Combine(folder, "attachment.pdf");
            File.WriteAllText(file, "x");
            return MacFiles.MarkFromInternet(file, DateTimeOffset.Now) && Ask("/usr/bin/xattr", "-p", "com.apple.quarantine", file).Contains(";Ignis;", StringComparison.Ordinal);
        });
        Try("Ignis's own folder is known by any spelling", () =>
        {
            var home = DataPaths.Home();
            return AssistantFiles.IsInside(Path.Combine(home.ToUpperInvariant(), "vault.key"), [home]);
        });
        Try("the PDF library makes a page and reads it", () => PdfText.Pages(PdfMaker.PictureAsPdf(Picture(folder))) == 1);
        var languages = MacSpelling.Languages();
        say(languages.Contains("en-GB"), "the Mac checks spelling in " + string.Join(", ", languages));
        Try("British English is checked, with suggestions, and a word can be added and ignored", () =>
        {
            using var english = (MacSpelling)MacSpelling.Open(["en-GB"])!;
            var right = !english.IsWrong("colour") && english.IsWrong("colouur") && english.Suggest("colouur").Contains("colour");
            english.Add("ignisword");
            var added = !english.IsWrong("ignisword");
            english.Unlearn("ignisword");
            english.Ignore("ignisother");
            return right && added && english.IsWrong("ignisword") && !english.IsWrong("ignisother");
        });
        Try("Afrikaans put in the Spelling folder is checked beside English", () =>
        {
            var both = MacSpelling.Open(["en-GB", "af-ZA"])!;
            return both is Webignite.Core.Writing.MultiSpelling { Checkers.Count: 2 } && !both.IsWrong("winkel") && !both.IsWrong("shop") && both.IsWrong("winkkel");
        });
        await KeysAsync(say, folder);
        Try("disks are listed", () => FileOps.Drives().Any(d => d.Path == "/"));
        Try("how long the Mac has been idle is known", () => IdleClock.LastActive() <= DateTimeOffset.UtcNow);
        Try("less movement is read from the Mac", () => WindowsMotion.Effective(Motion.Full) is Motion.Full or Motion.Reduced);
        try
        {
            using var http = new HttpClient();
            http.DefaultRequestHeaders.UserAgent.ParseAdd("mac-check");
            // Without a token GitHub counts everyone on its own Macs as one, and soon says no.
            if (Environment.GetEnvironmentVariable("GH_TOKEN") is { Length: > 0 } token)
                http.DefaultRequestHeaders.Authorization = new("Bearer", token);
            using var release = JsonDocument.Parse(await http.GetStringAsync(new Uri(ChatGptTunnel.LatestRelease)));
            var names = release.RootElement.GetProperty("assets").EnumerateArray().Select(a => a.GetProperty("name").GetString() ?? "").ToList();
            var picked = ChatGptTunnel.PickDownload(names, RuntimeInformation.OSArchitecture == Architecture.Arm64, mac: true);
            say(picked is not null, $"OpenAI's tunnel has a download for this Mac: {picked ?? "none of " + string.Join(", ", names)}");
        }
        catch (HttpRequestException e)
        {
            say(false, "OpenAI's tunnel release couldn't be read: " + e.Message);
        }
        Directory.Delete(folder, recursive: true);
    }

    // The shortcut from any program, and pasting into another one. Pressing keys needs the person's yes on a Mac, which
    // GitHub's may or may not have given; the report says which.
    private static async Task KeysAsync(Action<bool, string> say, string folder)
    {
        var pressed = 0;
        var key = new MacHotkey(1, () => pressed++);
        say(key.Set(Webignite.Core.Tools.Hotkey.Parse("Ctrl+Alt+N").Hotkey), "the Mac gives a shortcut for any program");
        var mayPress = MacPaste.MayPressKeys();
        var letter = Path.Combine(folder, "letter.txt");
        await File.WriteAllTextAsync(letter, "");
        // A Mac just started can take long over its first TextEdit, and then gives the front back to whoever had it. So
        // ask again, as a person would click on it, until it has stayed in front for two seconds.
        var opening = Stopwatch.StartNew();
        var asks = 0;
        for (var settled = false; !settled && opening.Elapsed < TimeSpan.FromSeconds(60);)
        {
            asks++;
            using (Process.Start("/usr/bin/open", ["-a", "TextEdit", letter]))
                await UntilAsync(() => NameInFront() == "TextEdit", 15);
            await Task.Delay(2000);
            settled = NameInFront() == "TextEdit";
        }
        var took = opening.Elapsed.TotalSeconds;
        var other = MacPaste.ProgramInFront();
        say(other != 0 && NameInFront() == "TextEdit", $"the program in front is known ({NameInFront()}, after {took:0} s, asked {asks} times)");
        if (mayPress)
        {
            Press(MacKeys.Code("N")!.Value, 0x40000 | 0x80000);
            await UntilAsync(() => pressed > 0, 10);
            await Task.Delay(500);
            say(pressed == 1, $"Ctrl+Option+N pressed in TextEdit reaches Ignis ({pressed} times)");
        }
        else
        {
            say(true, "pressing keys isn't allowed on this Mac, so the shortcut and the paste weren't pressed for real");
        }
        ObjC.Send(ObjC.Send(ObjC.Class("NSApplication"), "sharedApplication"), "activateIgnoringOtherApps:", true);
        await UntilAsync(() => NameInFront() != "TextEdit", 10);
        say(MacPaste.ProgramInFront() == 0, "Ignis comes in front of the other program");
        say(await MacPaste.BringForwardAsync(other), $"the other program comes back in front ({NameInFront()})");
        if (mayPress)
        {
            using (var copy = Process.Start(new ProcessStartInfo("/usr/bin/pbcopy") { RedirectStandardInput = true })!)
            {
                await copy.StandardInput.WriteAsync("pasted by Ignis");
                copy.StandardInput.Close();
                await copy.WaitForExitAsync();
            }
            MacPaste.PressPaste();
            await Task.Delay(1000);
            Press(MacKeys.Code("S")!.Value, 0x100000);
            await UntilAsync(() => new FileInfo(letter).Length > 0, 15);
            var kept = await File.ReadAllTextAsync(letter);
            say(kept.Contains("pasted by Ignis", StringComparison.Ordinal), $"a snippet is pasted into TextEdit (\"{kept}\")");
        }
        key.Release();
        using (Process.Start("/usr/bin/killall", ["TextEdit"]))
            await Task.Delay(500);
        ObjC.Send(ObjC.Send(ObjC.Class("NSApplication"), "sharedApplication"), "activateIgnoringOtherApps:", true);
    }

    private static string NameInFront() =>
        ObjC.Words(ObjC.Send(ObjC.Send(ObjC.Send(ObjC.Class("NSWorkspace"), "sharedWorkspace"), "frontmostApplication"), "localizedName")) ?? "nothing";

    private static async Task UntilAsync(Func<bool> done, int seconds)
    {
        for (var waited = Stopwatch.StartNew(); !done() && waited.Elapsed < TimeSpan.FromSeconds(seconds);)
            await Task.Delay(200);
    }

    private static void Press(uint key, ulong held)
    {
        foreach (var down in new byte[] { 1, 0 })
        {
            var pressing = CGEventCreateKeyboardEvent(IntPtr.Zero, (ushort)key, down);
            CGEventSetFlags(pressing, held);
            CGEventPost(0, pressing);
        }
    }

    private const string Services = "/System/Library/Frameworks/ApplicationServices.framework/ApplicationServices";
    [DllImport(Services)] private static extern IntPtr CGEventCreateKeyboardEvent(IntPtr source, ushort key, byte down);
    [DllImport(Services)] private static extern void CGEventSetFlags(IntPtr pressed, ulong flags);
    [DllImport(Services)] private static extern void CGEventPost(uint where, IntPtr pressed);

    private static string Picture(string folder)
    {
        var file = Path.Combine(folder, "picture.png");
        File.WriteAllBytes(file, Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg=="));
        return file;
    }

    private static string Ask(string program, params string[] arguments)
    {
        using var asked = Process.Start(new ProcessStartInfo(program, arguments) { RedirectStandardOutput = true })!;
        return asked.StandardOutput.ReadToEnd();
    }
}
