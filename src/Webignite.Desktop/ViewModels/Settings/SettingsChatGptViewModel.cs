using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Mail;

namespace Webignite.Desktop.ViewModels;

// Settings, Claude and ChatGPT: connecting ChatGPT through OpenAI's Secure MCP Tunnel, step by step. Webignite runs
// OpenAI's tunnel program in the background; the person only makes a tunnel and a key on OpenAI's site and adds the
// connector in ChatGPT.
public sealed partial class SettingsChatGptViewModel : ViewModelBase
{
    private readonly AppServices services;

    public SettingsChatGptViewModel(AppServices services)
    {
        this.services = services;
        Boxes = new("the ChatGPT tunnel", () => ChatGptTunnelId + "\n" + ChatGptKey);
    }

    internal TypedBoxes Boxes { get; }

    [ObservableProperty] public partial string ChatGptTunnelId { get; set; } = "";
    [ObservableProperty] public partial string ChatGptKey { get; set; } = "";
    [ObservableProperty] public partial string ChatGptStatus { get; set; } = "";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ChatGptWorking))]
    public partial bool ChatGptProblem { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ChatGptWorking))]
    public partial bool ChatGptConnected { get; set; }

    /// <summary>On and without a problem: the status shows as done (green) only then.</summary>
    public bool ChatGptWorking => ChatGptConnected && !ChatGptProblem;
    [ObservableProperty] public partial bool ChatGptBusy { get; set; }

    /// <summary>Whether a key is kept already, so the box can be left empty when connecting again.</summary>
    public bool ChatGptHasKey => services.ChatGpt.HasKey;

    public string ChatGptKeyHint => ChatGptHasKey ? "Kept safely on this PC. Paste a new one only to change it." : "sk-…";

    public void LoadChatGpt()
    {
        var tunnel = services.Settings.ChatGptTunnel;
        Boxes.Read(() =>
        {
            ChatGptTunnelId = tunnel.TunnelId;
            ChatGptKey = "";
        });
        OnPropertyChanged(nameof(ChatGptHasKey));
        OnPropertyChanged(nameof(ChatGptKeyHint));
        // Connecting, or still looking whether it connected: that says how it stands by itself.
        if (ChatGptBusy || (checking is not null && tunnel.On))
            return;
        ChatGptConnected = tunnel.On;
        ChatGptProblem = false;
        ChatGptStatus = tunnel.On
            ? services.ChatGpt.IsRunning ? "Running on this PC. Checking it's connected to OpenAI…" : "Connected before; starting the tunnel again."
            : "Not connected yet.";
        if (tunnel.On)
            CheckChatGptAsync().Forget("Checking ChatGPT's tunnel");
    }

    [RelayCommand]
    private static Task OpenTunnelsPage() => AppServices.OpenInBrowser(new Uri(ChatGptTunnel.TunnelsPage));

    [RelayCommand]
    private static Task OpenKeysPage() => AppServices.OpenInBrowser(new Uri(ChatGptTunnel.KeysPage));

    [RelayCommand]
    private static Task OpenChatGptPlugins() => AppServices.OpenInBrowser(new Uri(ChatGptTunnel.PluginsPage));

    [RelayCommand]
    private async Task ConnectChatGpt()
    {
        if (ChatGptBusy)
            return;
        var (id, idProblem) = ChatGptTunnel.TunnelId(ChatGptTunnelId);
        var keyProblem = ChatGptKey.Length == 0 && ChatGptHasKey ? null : ChatGptTunnel.KeyProblem(ChatGptKey);
        if ((idProblem ?? keyProblem) is { } problem)
        {
            SayChatGpt(problem, problem: true);
            return;
        }
        if (!AssistantSetup.CanRunPrograms)
        {
            SayChatGpt("ChatGPT's tunnel runs on Windows and Macs.", problem: true);
            return;
        }
        ChatGptBusy = true;
        SayChatGpt(services.ChatGpt.InstalledProgram is null ? "Downloading OpenAI's tunnel program and starting it…" : "Starting the tunnel…", problem: false);
        try
        {
            if (await services.ChatGpt.ConnectAsync(id!, ChatGptKey.Length > 0 ? ChatGptKey : null) is { } notStarted)
            {
                SayChatGpt(notStarted, problem: true);
                return;
            }
            ChatGptKey = "";
            Boxes.Kept();
            ChatGptConnected = true;
            OnPropertyChanged(nameof(ChatGptHasKey));
            OnPropertyChanged(nameof(ChatGptKeyHint));
            await CheckChatGptAsync();
        }
        catch (Exception e) when (e is HttpRequestException or IOException or InvalidOperationException or TaskCanceledException
            or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            SayChatGpt("Couldn't set up the tunnel: " + e.Message, problem: true);
        }
        finally
        {
            ChatGptBusy = false;
        }
    }

    [RelayCommand]
    private void DisconnectChatGpt()
    {
        checking?.Cancel();
        services.ChatGpt.Disconnect();
        ChatGptConnected = false;
        SayChatGpt("Stopped. ChatGPT can't reach Ignis on this PC until you connect again.", problem: false);
    }

    private CancellationTokenSource? checking;

    // Waits a little for the tunnel to reach OpenAI, then says how it stands. One at a time: a newer look, or Stop, ends
    // the one before without a word.
    private async Task CheckChatGptAsync()
    {
        checking?.Cancel();
        using var look = new CancellationTokenSource();
        checking = look;
        try
        {
            await CheckChatGptAsync(look.Token);
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            if (checking == look)
                checking = null;
        }
    }

    private async Task CheckChatGptAsync(CancellationToken cancel)
    {
        for (var i = 0; i < 10; i++)
        {
            var ready = await services.ChatGpt.ReadyAsync(cancel);
            cancel.ThrowIfCancellationRequested();
            if (ready)
            {
                SayChatGpt("Connected to OpenAI. Now add it in ChatGPT (step 4) if you haven't yet.", problem: false);
                return;
            }
            if (!services.ChatGpt.IsRunning && i > 0)
                break;
            await Task.Delay(TimeSpan.FromSeconds(2), cancel);
        }
        SayChatGpt(services.ChatGpt.IsRunning
            ? "The tunnel is running but isn't connected to OpenAI yet. Check the tunnel ID and key match the same OpenAI organisation."
            : "The tunnel stopped. " + ChatGptStopReason(services.ChatGpt.LastLines), problem: true);
    }

    private static string ChatGptStopReason(string lines) =>
        lines.Length == 0 ? "Check the tunnel ID and key, then connect again." : "It said: " + lines.Split('\n')[^1];

    private void SayChatGpt(string message, bool problem)
    {
        ChatGptStatus = message;
        ChatGptProblem = problem;
    }

    /// <summary>
    /// The connector's full path, for the ChatGPT desktop app's "Connect to a custom MCP": Type STDIO, Command this
    /// path, nothing else. No tunnel or key needed there; the tunnel is only for ChatGPT on the web or a phone.
    /// </summary>
    public string ConnectorPath => AssistantSetup.ConnectorPath();

    [ObservableProperty] public partial string ConnectorPathNote { get; private set; } = "";

    [RelayCommand]
    private async Task CopyConnectorPath(Avalonia.Controls.TopLevel? top)
    {
        if (top?.Clipboard is not { } clipboard)
            return;
        await Avalonia.Input.Platform.ClipboardExtensions.SetTextAsync(clipboard, ConnectorPath);
        ConnectorPathNote = "Copied. Paste it into Command in ChatGPT's \"Connect to a custom MCP\".";
    }
}
