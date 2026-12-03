using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Webignite.Desktop.ViewModels;

// ClickUp on the task panel: Send to ClickUp makes it there (only on the click), and a task already there opens in
// ClickUp in the browser.
public sealed partial class TaskDetail
{
    public bool InClickUp => Task.ClickUpUrl is { Length: > 0 };

    /// <summary>Send to ClickUp shows once ClickUp is set up (Settings, ClickUp) and the task isn't there yet.</summary>
    public bool CanSendToClickUp => services.Settings.PaTools && !InClickUp && Task.ClickUpId is null && services.ClickUp.Client is not null && services.Settings.ClickUp.ListId is not null;

    [ObservableProperty] public partial string ClickUpMessage { get; private set; } = "";

    [RelayCommand]
    private async Task SendToClickUp()
    {
        ClickUpMessage = "Sending…";
        var problem = await services.ClickUp.SendAsync(Task);
        if (services.Projects.GetTask(Task.Id) is { } now)
            Task = now;
        ClickUpMessage = problem ?? $"In ClickUp, in {services.Settings.ClickUp.ListName}.";
        OnPropertyChanged(nameof(InClickUp));
        OnPropertyChanged(nameof(CanSendToClickUp));
    }

    [RelayCommand]
    private void OpenInClickUp()
    {
        if (Uri.TryCreate(Task.ClickUpUrl, UriKind.Absolute, out var url) && url.Scheme == Uri.UriSchemeHttps)
            AppServices.OpenInBrowser(url).Forget("Opening the task in ClickUp");
    }
}

// My day's voice note: made into tasks in a panel opened from the add box.
public partial class ProjectsViewModel
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasVoiceNote), nameof(ShowsVoiceNoteLink))]
    public partial VoiceNotePart? VoiceNote { get; private set; }

    public bool HasVoiceNote => VoiceNote is not null;

    /// <summary>"Make tasks from a voice note": one of the personal assistant tools, offered while they're switched on and no note is open.</summary>
    public bool ShowsVoiceNoteLink => !HasVoiceNote && services.Settings.PaTools;

    [RelayCommand]
    private void OpenVoiceNote() => VoiceNote ??= new VoiceNotePart(services, () => VoiceNote = null);
}
