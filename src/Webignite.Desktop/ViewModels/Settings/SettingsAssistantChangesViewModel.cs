using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Mail;
using Webignite.Data;
using Webignite.Mail;
using Webignite.Services;

namespace Webignite.Desktop.ViewModels;

// Settings, Claude and ChatGPT: what they changed lately, newest first, with Put back for writing they replaced.
public sealed partial class SettingsAssistantChangesViewModel : ViewModelBase
{
    private readonly AppServices services;

    public SettingsAssistantChangesViewModel(AppServices services)
    {
        this.services = services;
    }

    public const int ChangesShown = 40;

    public ObservableCollection<AssistantChangeRow> AssistantChanges { get; } = [];

    public bool HasAssistantChanges => AssistantChanges.Count > 0;

    [ObservableProperty] public partial string AssistantChangesMessage { get; private set; } = "";

    public void LoadAssistantChanges()
    {
        AssistantChanges.Clear();
        foreach (var entry in AssistantLog.List(services.Store).Take(ChangesShown))
            AssistantChanges.Add(new AssistantChangeRow(entry, this));
        OnPropertyChanged(nameof(HasAssistantChanges));
    }

    internal void PutBack(AssistantLog.Entry entry)
    {
        if (entry.Field == "mail-moved")
        {
            PutMailBackAsync(entry).Forget("Putting mail back where it was", tell: true);
            return;
        }
        var problem = new AssistantPutBack(services.Store, services.Projects, services.Clients, services.Contacts, services.Notes).Apply(entry);
        AssistantChangesMessage = problem ?? "Put back.";
        LoadAssistantChanges();
    }

    // Mail Claude or ChatGPT moved goes back to the folders it came from, by the numbers the server gave it where it went.
    private async Task PutMailBackAsync(AssistantLog.Entry entry)
    {
        if (!entry.CanPutBack)
        {
            AssistantChangesMessage = "That has been put back already.";
            return;
        }
        if (services.Store.ListMailAccounts().FirstOrDefault(a => a.Id == entry.RecordId) is not { } account)
        {
            AssistantChangesMessage = "That mailbox isn't on this PC any more.";
            return;
        }
        var groups = AssistantMailMoves.PutBack(account.Id, entry.Before);
        if (groups.Count == 0)
        {
            AssistantChangesMessage = "That can't be put back.";
            return;
        }
        AssistantChangesMessage = "Putting the mail back…";
        try
        {
            foreach (var (folder, mail) in groups)
                await services.Mail.MoveAsync(account, mail, folder);
        }
        catch (MailException e)
        {
            AssistantChangesMessage = $"Couldn't put it all back: {e.Message}";
            return;
        }
        AssistantLog.MarkPutBack(services.Store, entry.Id);
        AssistantChangesMessage = "Put back.";
        LoadAssistantChanges();
        services.AreasChanged?.Invoke(["mail"]);
    }
}

/// <summary>One thing Claude or ChatGPT changed.</summary>
public sealed partial class AssistantChangeRow(AssistantLog.Entry entry, SettingsAssistantChangesViewModel page) : ObservableObject
{
    public string What => entry.What;
    public string When => $"{entry.Who}, {entry.At.ToLocalTime():d MMM HH:mm}";
    public bool CanPutBack => entry.CanPutBack;
    public bool WasPutBack => entry.PutBack;

    [RelayCommand]
    private void PutBack() => page.PutBack(entry);
}
