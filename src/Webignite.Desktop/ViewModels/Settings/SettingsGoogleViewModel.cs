using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Calendar;

namespace Webignite.Desktop.ViewModels;

/// <summary>
/// Settings, Diaries and hours, Google Calendar: Webignite's Google app (its id, and its secret kept in Credential
/// Manager), Connect and Disconnect, and which Google calendar each diary is read from. Reading starts at once and
/// carries on every 15 minutes. Nothing is written to Google except a change clicked on Overview.
/// </summary>
public sealed partial class SettingsGoogleViewModel : ObservableObject
{
    private readonly AppServices services;

    public SettingsGoogleViewModel(AppServices services)
    {
        this.services = services;
        ClientId = services.Settings.Google.ClientId ?? "";
        ShowDiaries([]);
    }

    public bool IsDemo => services.IsDemo;

    [ObservableProperty] public partial string ClientId { get; set; }
    [ObservableProperty] public partial string Secret { get; set; } = "";
    [ObservableProperty] public partial string Message { get; set; } = "";
    [ObservableProperty] public partial bool Busy { get; private set; }

    /// <summary>Waiting for the person to finish in the browser. Stop waiting gives the button back at once.</summary>
    [ObservableProperty] public partial bool IsSigningIn { get; private set; }

    private Action? stopWaiting;
    private bool stopped;

    [RelayCommand]
    private void StopSignIn()
    {
        stopped = true;
        stopWaiting?.Invoke();
    }

    public bool IsConnected => services.Google is { HasSavedSignIn: true };

    public string Status => services.IsDemo ? "The demo's diaries stay on this PC; Google isn't used."
        : !IsConnected ? "Not connected."
        : services.GoogleDiaries.Problem is { } problem ? problem
        : services.GoogleDiaries.LastRead is { } read ? $"Connected. Read at {read:HH:mm}; again every 15 minutes."
        : "Connected.";

    public ObservableCollection<GoogleDiaryRow> Diaries { get; } = [];

    /// <summary>Lists the diaries again after they were changed above, with the Google calendars listed last.</summary>
    internal void DiariesChanged() => ShowDiaries(listed);

    private IReadOnlyList<(string Id, string Name)> listed = [];

    private void ShowDiaries(IReadOnlyList<(string Id, string Name)> calendars)
    {
        listed = calendars;
        Diaries.Clear();
        var choices = new List<Choice<string?>> { new("Kept on this PC only", null) };
        choices.AddRange(calendars.Select(c => new Choice<string?>(c.Name, c.Id)));
        foreach (var diary in services.Settings.Diaries.Calendars)
        {
            if (diary.GoogleId is { } id && choices.All(c => c.Value != id))
                choices.Add(new Choice<string?>(Webignite.Core.Calendar.DiaryCalendar.GoogleNameOf(id), id));
            Diaries.Add(new GoogleDiaryRow(diary, choices, this));
        }
    }

    /// <summary>Saves the app's details, opens Google's sign-in in the browser, then lists the calendars to pick from.</summary>
    [RelayCommand]
    private async Task Connect()
    {
        if (ClientId.Trim().Length == 0 || (Secret.Trim().Length == 0 && services.Secrets.Read(AppServices.GoogleSecretName) is null))
        {
            Message = "Type the client ID and secret of Webignite's Google app first (Google Cloud console, Credentials, a Desktop app).";
            return;
        }
        services.Settings.Google = services.Settings.Google with { ClientId = ClientId.Trim() };
        if (Secret.Trim().Length > 0)
            services.Secrets.Write(AppServices.GoogleSecretName, Secret.Trim());
        Secret = "";
        services.ForgetGoogle();
        if (services.Google is not { } google)
            return;
        Busy = IsSigningIn = true;
        stopped = false;
        Message = "Sign in to Google in your browser, then come back here.";
        using var wait = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        stopWaiting = wait.Cancel;
        try
        {
            await google.SignInAsync(AppServices.OpenInBrowser, wait.Token);
            Message = "Connected. Pick the Google calendar for each diary below.";
            await LoadCalendars();
        }
        catch (Exception e) when (e is Webignite.Services.Google.GoogleCalendarException or Webignite.Xero.XeroException or HttpRequestException or OperationCanceledException)
        {
            Message = e is not OperationCanceledException ? e.Message : stopped ? "Stopped. Connect again when you're ready." : "The sign-in took too long. Try again.";
        }
        catch (System.Net.HttpListenerException)
        {
            // Another Settings page, or another copy of Ignis, waits on the address Google answers to.
            Message = "Another sign-in to Google is still waiting. Finish it in the browser, or stop it where it was started, then try again.";
        }
        finally
        {
            stopWaiting = null;
            Busy = IsSigningIn = false;
            Changed();
        }
    }

    private bool listedOnce;

    /// <summary>Asks Google for the calendars' names the first time the card shows, so each diary says which it is read from.</summary>
    public void ListCalendarsOnce()
    {
        if (listedOnce || services.IsDemo || !IsConnected)
            return;
        listedOnce = true;
        List(quietly: true).Forget("Listing the Google calendars");
    }

    /// <summary>Lists the Google calendars again, e.g. after one was shared with the account.</summary>
    [RelayCommand]
    private Task LoadCalendars() => List(quietly: false);

    private async Task List(bool quietly)
    {
        if (services.Google is not { HasSavedSignIn: true } google)
            return;
        try
        {
            ShowDiaries(await google.CalendarsAsync(CancellationToken.None));
        }
        catch (Exception e) when (e is Webignite.Services.Google.GoogleCalendarException or HttpRequestException)
        {
            if (!quietly)
                Message = e.Message;
        }
    }

    [RelayCommand]
    private void Disconnect()
    {
        services.Google?.SignOut();
        services.ForgetGoogle();
        Message = "Disconnected. Meetings already read stay in the Calendar.";
        Changed();
    }

    /// <summary>Reads every diary from Google now.</summary>
    [RelayCommand]
    private async Task ReadNow()
    {
        Busy = true;
        try
        {
            Message = await services.GoogleDiaries.ReadAsync(CancellationToken.None) ?? "Read the diaries from Google.";
        }
        finally
        {
            Busy = false;
            Changed();
        }
    }

    internal void Pick(DiaryCalendar diary, string? googleId)
    {
        var settings = services.Settings.Diaries;
        services.Settings.Diaries = settings with { Calendars = [.. settings.Calendars.Select(c => c.Key == diary.Key ? c with { GoogleId = googleId } : c)] };
        services.GoogleDiaries.ForgetUnlinked();
        if (googleId is not null && IsConnected)
            services.GoogleDiaries.ReadAsync(CancellationToken.None).Forget("Reading the diaries from Google", tell: true);
    }

    private void Changed()
    {
        OnPropertyChanged(nameof(IsConnected));
        OnPropertyChanged(nameof(Status));
    }
}

/// <summary>One diary and the Google calendar it is read from.</summary>
public sealed partial class GoogleDiaryRow : ObservableObject
{
    private readonly DiaryCalendar diary;
    private readonly SettingsGoogleViewModel owner;
    private readonly bool loading;

    public GoogleDiaryRow(DiaryCalendar diary, IReadOnlyList<Choice<string?>> choices, SettingsGoogleViewModel owner)
    {
        this.diary = diary;
        this.owner = owner;
        Choices = choices;
        loading = true;
        Picked = choices.FirstOrDefault(c => c.Value == diary.GoogleId) ?? choices[0];
        loading = false;
    }

    public string Name => diary.Name;
    public string Colour => diary.Colour;
    public IReadOnlyList<Choice<string?>> Choices { get; }

    [ObservableProperty] public partial Choice<string?> Picked { get; set; }

    partial void OnPickedChanged(Choice<string?> value)
    {
        if (!loading && value is not null)
            owner.Pick(diary, value.Value);
    }
}
