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
        if (entry.Field == AssistantMailMoves.FolderMovedField)
        {
            PutFolderBackAsync(entry).Forget("Putting a mail folder back where it was", tell: true);
            return;
        }
        if (entry.Field == MailRuleUndo.Field)
        {
            PutRuleBack(entry);
            return;
        }
        var problem = new AssistantPutBack(services.Store, services.Projects, services.Clients, services.Contacts, services.Notes).Apply(entry);
        AssistantChangesMessage = problem ?? "Put back.";
        LoadAssistantChanges();
    }

    // A mail rule Claude or ChatGPT made, changed or removed goes back to how it was; the other rules stay as they are.
    private void PutRuleBack(AssistantLog.Entry entry)
    {
        if (!entry.CanPutBack)
        {
            AssistantChangesMessage = "That has been put back already.";
            return;
        }
        var rules = services.Settings.MailRules;
        if (MailRuleUndo.PutBack(rules.Rules, entry.Before) is not { } back)
        {
            AssistantChangesMessage = "That can't be put back.";
            return;
        }
        services.Settings.MailRules = rules with { Rules = back };
        AssistantLog.MarkPutBack(services.Store, entry.Id);
        AssistantChangesMessage = "Put back.";
        LoadAssistantChanges();
        services.AreasChanged?.Invoke(["mail"]);
    }

    // A folder Claude or ChatGPT moved goes back into the folder it was in, and the rules that followed it follow it back.
    private async Task PutFolderBackAsync(AssistantLog.Entry entry)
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
        if (AssistantMailMoves.FolderBack(entry.Before) is not { } back)
        {
            AssistantChangesMessage = "That can't be put back.";
            return;
        }
        AssistantChangesMessage = "Putting the folder back…";
        string path;
        try
        {
            path = await services.Mail.MoveFolderAsync(account, back.Path, back.Into);
        }
        catch (MailException e)
        {
            AssistantChangesMessage = $"Couldn't put it back: {e.Message}";
            return;
        }
        var rules = services.Settings.MailRules;
        if (MailRules.MovingInto(rules.Rules, account.Id, back.Path).Count > 0)
            services.Settings.MailRules = rules with { Rules = MailRules.FolderRenamed(rules.Rules, account.Id, back.Path, path) };
        AssistantLog.MarkPutBack(services.Store, entry.Id);
        AssistantChangesMessage = "Put back.";
        LoadAssistantChanges();
        services.AreasChanged?.Invoke(["mail"]);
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
