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
        Try("a key locked through the Keychain opens again, and isn't on disk in the open", () =>
        {
            var locked = VaultKey.Protect(key);
            return locked.AsSpan().IndexOf(key) < 0 && VaultKey.Unprotect(locked).SequenceEqual(key);
        });
        Try("the Keychain has the one entry, and a second isn't made", () =>
            Keychain.Read("Webignite Desktop", "Key") is { Length: 32 } && !Keychain.Add("Webignite Desktop", "Key", key));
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
            FileOps.Recycle([file]);
            var bin = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".Trash", name);
            return !File.Exists(file) && File.Exists(bin);
        });
        Try("a file that isn't there is said so, not passed over", () =>
        {
            try
            {
                FileOps.Recycle([Path.Combine(folder, "never there.txt")]);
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
