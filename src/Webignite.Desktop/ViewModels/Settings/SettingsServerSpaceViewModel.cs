using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Sync;

namespace Webignite.Desktop.ViewModels;

/// <summary>
/// Settings, Your organisation, for the workspace's owner only: how much the sync server keeps, what takes the
/// space, and clearing files sent in chat and attached to tasks that are older than an age picked here. Nothing goes
/// until the owner says yes; then the files go from the server and every PC, and the messages and tasks stay.
/// </summary>
public sealed partial class SettingsServerSpaceViewModel : ObservableObject
{
    private readonly AppServices services;

    public SettingsServerSpaceViewModel(AppServices services)
    {
        this.services = services;
        Ages = [.. FileClearingRules.Months.Select(FileClearingRules.AgeName)];
        Age = Ages[1];
    }

    [ObservableProperty] public partial string Summary { get; private set; } = "Reading what the sync server keeps…";
    [ObservableProperty] public partial string Lines { get; private set; } = "";
    [ObservableProperty] public partial string Preview { get; private set; } = "";
    [ObservableProperty] public partial string Message { get; private set; } = "";
    [ObservableProperty] public partial bool Problem { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ClearCommand))]
    public partial bool Busy { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ClearCommand))]
    public partial int FilesToClear { get; private set; }

    [ObservableProperty] public partial bool Confirming { get; private set; }

    public IReadOnlyList<string> Ages { get; }

    [ObservableProperty] public partial string Age { get; set; }

    private int Months => FileClearingRules.Months[Math.Max(0, Ages.ToList().IndexOf(Age))];

    // Counted once the card has read the server, and again for each age picked.
    private bool loaded;

    partial void OnAgeChanged(string value)
    {
        Confirming = false;
        if (loaded)
            Background.Forget(CountAsync(), "Counting the old files to clear");
    }

    /// <summary>Reads what the server keeps and counts what the age picked would clear.</summary>
    public async Task LoadAsync()
    {
        loaded = true;
        var reply = await services.Account.ServerSpaceAsync();
        if (reply.Value is { } space)
        {
            Summary = ServerSpaceRules.Summary(space);
            Lines = string.Join(Environment.NewLine, ServerSpaceRules.Lines(space));
        }
        else
        {
            Summary = reply.Status == 404 ? "The sync server needs updating to show this." : reply.Problem ?? "";
            Lines = "";
        }
        if (services.Clearing.Current is { } cleared)
            Lines = (Lines.Length > 0 ? Lines + Environment.NewLine : "")
                + $"Files from before {cleared.Before.LocalDateTime.ToString("d MMM yyyy", System.Globalization.CultureInfo.CurrentCulture)} were cleared on {cleared.At.LocalDateTime.ToString("d MMM yyyy", System.Globalization.CultureInfo.CurrentCulture)}.";
        await CountAsync();
    }

    private async Task CountAsync()
    {
        var months = Months;
        var (files, bytes) = await Task.Run(() => services.Clearing.Count(FileClearingRules.Before(DateTimeOffset.UtcNow, months)));
        if (months != Months)
            return; // picked again meanwhile
        FilesToClear = files;
        Preview = FileClearingRules.Preview(files, bytes);
    }

    private bool CanClear() => !Busy && FilesToClear > 0;

    /// <summary>Asks first: nothing is cleared until Yes, clear them.</summary>
    [RelayCommand(CanExecute = nameof(CanClear))]
    private void Clear()
    {
        Message = "";
        Confirming = true;
    }

    [RelayCommand]
    private void KeepFiles() => Confirming = false;

    [RelayCommand]
    private async Task ConfirmClear()
    {
        Confirming = false;
        Busy = true;
        Message = "Clearing…";
        Problem = false;
        try
        {
            var (worked, text) = await services.Clearing.ClearAsync(Months, services.Me().Id);
            Message = text;
            Problem = !worked;
            if (worked)
            {
                // The date goes to the other PCs now rather than with the next full sync.
                await services.SyncNowAsync(full: true);
                await LoadAsync();
            }
        }
        finally
        {
            Busy = false;
        }
    }
}
