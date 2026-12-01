using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Services.ClickUp;

namespace Webignite.Desktop.ViewModels;

/// <summary>
/// Settings, ClickUp: the person's API token (kept in Credential Manager), the workspace whose tasks assigned to
/// them come into the Planner, and the list tasks sent from here go into.
/// </summary>
public sealed partial class SettingsClickUpViewModel : ObservableObject
{
    private readonly AppServices services;
    private bool loading;

    public SettingsClickUpViewModel(AppServices services)
    {
        this.services = services;
        var settings = services.Settings.ClickUp;
        loading = true;
        Workspaces = settings.TeamId is { } team ? [new Choice<string?>(settings.TeamName ?? team, team)] : [];
        Workspace = Workspaces.FirstOrDefault();
        Lists = settings.ListId is { } list ? [new Choice<string?>(settings.ListName ?? list, list)] : [];
        List = Lists.FirstOrDefault();
        loading = false;
    }

    public bool IsDemo => services.IsDemo;
    public bool IsConnected => services.ClickUp.Client is not null;

    public string Status => services.IsDemo ? "The demo stays off ClickUp."
        : !IsConnected ? "Not connected."
        : services.ClickUp.Problem is { } problem ? problem
        : services.ClickUp.LastRead is { } read ? $"Connected. Read at {read:HH:mm}; again every 15 minutes."
        : "Connected.";

    [ObservableProperty] public partial string Token { get; set; } = "";
    [ObservableProperty] public partial string Message { get; set; } = "";
    [ObservableProperty] public partial IReadOnlyList<Choice<string?>> Workspaces { get; private set; }
    [ObservableProperty] public partial Choice<string?>? Workspace { get; set; }
    [ObservableProperty] public partial IReadOnlyList<Choice<string?>> Lists { get; private set; }
    [ObservableProperty] public partial Choice<string?>? List { get; set; }

    [RelayCommand]
    private async Task Connect()
    {
        if (Token.Trim().Length > 0)
            services.Secrets.Write(ClickUpSync.TokenName, Token.Trim());
        Token = "";
        if (services.ClickUp.Client is not { } client)
        {
            Message = "Paste your ClickUp API token first (ClickUp, your avatar, Settings, Apps, API Token).";
            return;
        }
        try
        {
            var (id, name) = await client.MeAsync(CancellationToken.None);
            services.Settings.ClickUp = services.Settings.ClickUp with { UserId = id };
            var teams = await client.WorkspacesAsync(CancellationToken.None);
            loading = true;
            Workspaces = [.. teams.Select(t => new Choice<string?>(t.Name, t.Id))];
            Workspace = Workspaces.FirstOrDefault(w => w.Value == services.Settings.ClickUp.TeamId) ?? Workspaces.FirstOrDefault();
            loading = false;
            Message = $"Connected as {name}. Pick the workspace and the list tasks go to.";
            await PickWorkspace(Workspace);
        }
        catch (Exception e) when (e is ClickUpException or HttpRequestException)
        {
            Message = e is HttpRequestException ? "ClickUp couldn't be reached." : e.Message;
        }
        Changed();
    }

    partial void OnWorkspaceChanged(Choice<string?>? value)
    {
        if (!loading)
            PickWorkspace(value).Forget("Listing the ClickUp lists", tell: true);
    }

    private async Task PickWorkspace(Choice<string?>? value)
    {
        if (value?.Value is not { } team || services.ClickUp.Client is not { } client)
            return;
        services.Settings.ClickUp = services.Settings.ClickUp with { TeamId = team, TeamName = value.Label };
        try
        {
            var lists = await client.ListsAsync(team, CancellationToken.None);
            loading = true;
            Lists = [.. lists.Select(l => new Choice<string?>(l.Name, l.Id))];
            List = Lists.FirstOrDefault(l => l.Value == services.Settings.ClickUp.ListId);
            loading = false;
        }
        catch (Exception e) when (e is ClickUpException or HttpRequestException)
        {
            Message = e is HttpRequestException ? "ClickUp couldn't be reached." : e.Message;
        }
    }

    partial void OnListChanged(Choice<string?>? value)
    {
        if (!loading && value?.Value is { } list)
            services.Settings.ClickUp = services.Settings.ClickUp with { ListId = list, ListName = value.Label };
    }

    [RelayCommand]
    private async Task ReadNow()
    {
        Message = await services.ClickUp.ReadAsync(CancellationToken.None) ?? "Read your ClickUp tasks into the Planner's ClickUp project.";
        Changed();
    }

    [RelayCommand]
    private void Disconnect()
    {
        services.Secrets.Delete(ClickUpSync.TokenName);
        Message = "Disconnected. Tasks already read stay in the Planner.";
        Changed();
    }

    private void Changed()
    {
        OnPropertyChanged(nameof(IsConnected));
        OnPropertyChanged(nameof(Status));
    }
}
