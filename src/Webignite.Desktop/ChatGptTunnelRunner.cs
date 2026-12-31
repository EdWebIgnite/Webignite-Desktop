using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using Webignite.Core.Mail;
using Webignite.Data;

namespace Webignite.Desktop;

/// <summary>
/// Runs OpenAI's tunnel-client in the background while Webignite is open, so ChatGPT can reach the connector on this
/// PC: downloads it from OpenAI's release page (checked against the release's own checksums), looks for a newer one once
/// a day, starts it with the tunnel's id and key, starts it again if it stops, and stops it when Webignite closes. The key stays in Windows
/// Credential Manager and is handed to the program in its environment, never on its command line.
/// </summary>
public sealed class ChatGptTunnelRunner(AppSettings settings, ISecretStore secrets, HttpMessageHandler? handler = null, string? keptIn = null) : IDisposable
{
    public const string KeyName = "chatgpt-tunnel-key";
    private static readonly HttpClient Shared = MakeHttp(null);
    private readonly HttpClient http = handler is null ? Shared : MakeHttp(handler);
    private readonly string folder = keptIn ?? Folder;
    private bool updating;
    private DateTimeOffset? looked;
    private Process? process;
    private string lastLines = "";
    private DateTimeOffset lastStart = DateTimeOffset.MinValue;

    /// <summary>Where tunnel-client is kept on this PC.</summary>
    public static string Folder => Path.Combine(DataPaths.Root(), "chatgpt-tunnel");

    public string? InstalledProgram =>
        Directory.Exists(folder) ? Directory.GetFiles(folder, OperatingSystem.IsWindows() ? "tunnel-client.exe" : "tunnel-client", SearchOption.AllDirectories).FirstOrDefault() : null;

    // The release the program is from, in a file beside it; the file's time is when a newer one was last looked for.
    private string VersionFile => Path.Combine(folder, "release.txt");

    /// <summary>The release of the program on this PC, such as v0.0.12; null when there is none, or it is from before this was kept.</summary>
    public string? InstalledRelease => File.Exists(VersionFile) ? File.ReadAllText(VersionFile).Trim() : null;

    public bool IsRunning => process is { HasExited: false };

    public bool HasKey => secrets.Read(KeyName) is { Length: > 0 };

    /// <summary>Saves the tunnel's id and key, downloads the newest tunnel-client if it isn't here yet, and starts it.</summary>
    public async Task<string?> ConnectAsync(string tunnelId, string? key, CancellationToken cancel = default)
    {
        if (!string.IsNullOrWhiteSpace(key))
            secrets.Write(KeyName, key.Trim());
        settings.ChatGptTunnel = new ChatGptTunnelSettings(tunnelId, On: true);
        if (InstalledProgram is null)
            await GetNewestAsync(cancel);
        else
            await TryNewestAsync(cancel);
        Stop();
        return Start();
    }

    /// <summary>
    /// Looks for a newer tunnel program and swaps it in, starting the tunnel again when it was running. The one here
    /// goes on working when OpenAI's page can't be reached or the download isn't right. True when there was a newer one.
    /// </summary>
    public async Task<bool> TryNewestAsync(CancellationToken cancel = default)
    {
        if (updating)
            return false;
        updating = true;
        try
        {
            return await GetNewestAsync(cancel);
        }
        catch (Exception e) when (e is HttpRequestException or IOException or InvalidOperationException or UnauthorizedAccessException or InvalidDataException
            or JsonException or KeyNotFoundException || (e is TaskCanceledException && !cancel.IsCancellationRequested))
        {
            AppLog.Write("Looking for a newer tunnel program for ChatGPT", e);
            return false;
        }
        finally
        {
            updating = false;
        }
    }

    /// <summary>Stops the tunnel and keeps it off; ChatGPT can't reach this PC until it's connected again.</summary>
    public void Disconnect()
    {
        settings.ChatGptTunnel = settings.ChatGptTunnel with { On = false };
        Stop();
    }

    /// <summary>Starts it again when it should be running and isn't; run every minute. Waits a minute between tries.</summary>
    public void KeepRunning()
    {
        if (settings.ChatGptTunnel is not { On: true } || updating)
            return;
        looked ??= File.Exists(VersionFile) ? File.GetLastWriteTimeUtc(VersionFile) : null;
        if (InstalledProgram is not null && ChatGptTunnel.LookDue(looked, DateTimeOffset.UtcNow))
        {
            looked = DateTimeOffset.UtcNow;
            UpdateAsync().Forget("Looking for a newer tunnel program for ChatGPT");
            return;
        }
        if (!IsRunning && InstalledProgram is not null
            && DateTimeOffset.UtcNow - lastStart > TimeSpan.FromMinutes(1))
        {
            if (Start() is { } problem)
                AppLog.Write("ChatGPT's tunnel didn't start: " + problem, null);
        }
    }

    private async Task UpdateAsync()
    {
        await TryNewestAsync();
        // Looked, whatever came of it: the next look is tomorrow.
        if (File.Exists(VersionFile))
            File.SetLastWriteTimeUtc(VersionFile, DateTime.UtcNow);
        else if (Directory.Exists(folder))
            await File.WriteAllTextAsync(VersionFile, "");
        KeepRunning();
    }

    private bool reached;

    /// <summary>It runs, and said it was connected to OpenAI when last asked (<see cref="ReadyAsync"/>).</summary>
    public bool HasReached => IsRunning && reached;

    /// <summary>Whether the running tunnel says it's connected to OpenAI and ready.</summary>
    public async Task<bool> ReadyAsync(CancellationToken cancel = default)
    {
        if (!IsRunning)
            return false;
        try
        {
            using var reply = await http.GetAsync(new Uri($"http://{ChatGptTunnel.HealthAddress}/readyz"), cancel);
            return reached = reply.IsSuccessStatusCode;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            return false;
        }
    }

    /// <summary>The last lines tunnel-client wrote, for when it stopped.</summary>
    public string LastLines => lastLines;

    /// <summary>
    /// Stops tunnel-client copies left running by an earlier Webignite (an update's restart closes Webignite without
    /// tidying up), so only one runs for the tunnel and an update isn't held up.
    /// </summary>
    public static int StopStrays() => AssistantSetup.StopProgramsIn("tunnel-client", Folder);

    private string? Start()
    {
        lastStart = DateTimeOffset.UtcNow;
        reached = false;
        if (process is null)
            StopStrays();
        var program = InstalledProgram;
        var tunnel = settings.ChatGptTunnel;
        if (program is null)
            return "OpenAI's tunnel program isn't on this PC yet. Click Connect ChatGPT.";
        if (secrets.Read(KeyName) is not { Length: > 0 } key)
            return "The OpenAI key is missing. Paste it and click Connect ChatGPT again.";
        if (!AssistantSetup.ConnectorInstalled())
            return "The connector program isn't next to Webignite.exe. Unzip the whole folder, not just Webignite.exe.";
        var start = new ProcessStartInfo(program)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = folder,
        };
        start.ArgumentList.Add("run");
        start.ArgumentList.Add("--mcp.command");
        start.ArgumentList.Add(ChatGptTunnel.Command(AssistantSetup.ConnectorPath()));
        start.ArgumentList.Add("--log.format=struct-text");
        start.Environment["CONTROL_PLANE_API_KEY"] = key;
        start.Environment["CONTROL_PLANE_TUNNEL_ID"] = tunnel.TunnelId;
        start.Environment["HEALTH_LISTEN_ADDR"] = ChatGptTunnel.HealthAddress;
        try
        {
            var started = Process.Start(start) ?? throw new InvalidOperationException("It didn't start.");
            started.OutputDataReceived += (_, e) => Remember(e.Data);
            started.ErrorDataReceived += (_, e) => Remember(e.Data);
            started.BeginOutputReadLine();
            started.BeginErrorReadLine();
            process = started;
            return null;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return e.Message;
        }
    }

    // Keeps the last few lines tunnel-client wrote, with the key taken out should it ever show one.
    private void Remember(string? line)
    {
        if (string.IsNullOrWhiteSpace(line))
            return;
        if (secrets.Read(KeyName) is { Length: > 0 } key)
            line = line.Replace(key, "sk-…", StringComparison.Ordinal);
        var lines = (lastLines + "\n" + line).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        lastLines = string.Join("\n", lines.TakeLast(8));
    }

    private void Stop()
    {
        if (process is { } running)
        {
            try
            {
                if (!running.HasExited)
                {
                    running.Kill(entireProcessTree: true);
                    running.WaitForExit(TimeSpan.FromSeconds(5)); // its file is held until it is really gone
                }
            }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                AppLog.Write("ChatGPT's tunnel didn't stop", e);
            }
            running.Dispose();
        }
        process = null;
    }

    // Downloads the latest tunnel-client for this computer from OpenAI's release page and unpacks it, after checking the
    // download against the release's own SHA256SUMS.txt, unless the one here is that release already. The one here goes
    // only once the new one is unpacked beside it.
    private async Task<bool> GetNewestAsync(CancellationToken cancel)
    {
        using var release = JsonDocument.Parse(await http.GetStringAsync(new Uri(ChatGptTunnel.LatestRelease), cancel));
        var tag = release.RootElement.TryGetProperty("tag_name", out var named) ? named.GetString() ?? "" : "";
        if (InstalledProgram is not null && tag.Length > 0 && tag == InstalledRelease)
            return false;
        var assets = release.RootElement.GetProperty("assets").EnumerateArray()
            .Select(a => (Name: a.GetProperty("name").GetString() ?? "", Url: a.GetProperty("browser_download_url").GetString() ?? ""))
            .ToList();
        var name = ChatGptTunnel.PickDownload(assets.Select(a => a.Name), RuntimeInformation.OSArchitecture == Architecture.Arm64, OperatingSystem.IsMacOS())
            ?? throw new InvalidOperationException("OpenAI's latest tunnel release has no download for this computer.");
        var sumsUrl = assets.FirstOrDefault(a => a.Name == "SHA256SUMS.txt").Url;
        if (string.IsNullOrEmpty(sumsUrl) || ChatGptTunnel.Checksum(await http.GetStringAsync(new Uri(sumsUrl), cancel), name) is not { } expected)
            throw new InvalidOperationException("OpenAI's tunnel release has no checksum for its download, so it wasn't installed.");
        var zip = await http.GetByteArrayAsync(new Uri(assets.First(a => a.Name == name).Url), cancel);
        if (!string.Equals(Convert.ToHexStringLower(SHA256.HashData(zip)), expected, StringComparison.Ordinal))
            throw new InvalidOperationException("The tunnel download didn't match OpenAI's checksum, so it wasn't installed. Try again.");
        var fresh = folder + ".new";
        if (Directory.Exists(fresh))
            Directory.Delete(fresh, recursive: true);
        Directory.CreateDirectory(fresh);
        using (var archive = new ZipArchive(new MemoryStream(zip)))
            archive.ExtractToDirectory(fresh, overwriteFiles: true);
        // A Mac only runs a file that is marked as a program, which not every zip keeps.
        if (!OperatingSystem.IsWindows())
            foreach (var program in Directory.GetFiles(fresh, "tunnel-client", SearchOption.AllDirectories))
                File.SetUnixFileMode(program, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        await File.WriteAllTextAsync(Path.Combine(fresh, Path.GetFileName(VersionFile)), tag, cancel);
        Stop();
        if (Directory.Exists(folder))
            Directory.Delete(folder, recursive: true);
        Directory.Move(fresh, folder);
        lastStart = DateTimeOffset.MinValue; // the new one starts at once, not after the wait between tries
        return true;
    }

    private static HttpClient MakeHttp(HttpMessageHandler? handler)
    {
        var http = handler is null ? new HttpClient() : new HttpClient(handler);
        http.Timeout = TimeSpan.FromMinutes(2);
        // GitHub's API asks every caller to name itself.
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Webignite");
        return http;
    }

    public void Dispose()
    {
        Stop();
        if (http != Shared)
            http.Dispose();
    }
}
