using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core;
using Webignite.Core.Mail;
using Webignite.Data;
using Webignite.Mail;
using Webignite.Services;

namespace Webignite.Desktop.ViewModels;

// Settings, Claude and ChatGPT: what they changed lately, newest first in runs, with Put back for each change and Put
// back all for a run.
public sealed partial class SettingsAssistantChangesViewModel : ViewModelBase
{
    private readonly AppServices services;

    public SettingsAssistantChangesViewModel(AppServices services)
    {
        this.services = services;
    }

    public const int ChangesShown = 40;

    /// <summary>What they changed lately, in runs (<see cref="AssistantRuns"/>), newest first.</summary>
    public ObservableCollection<AssistantChangeRun> AssistantChanges { get; } = [];

    public bool HasAssistantChanges => AssistantChanges.Count > 0;

    [ObservableProperty] public partial string AssistantChangesMessage { get; private set; } = "";

    /// <summary>True while changes are being put back, so nothing else is started meanwhile.</summary>
    [ObservableProperty] public partial bool IsPuttingBack { get; private set; }

    public void LoadAssistantChanges()
    {
        AssistantChanges.Clear();
        foreach (var run in AssistantRuns.Newest(AssistantLog.List(services.Store), ChangesShown, e => e.Who, e => e.At))
            AssistantChanges.Add(new AssistantChangeRun(run, this));
        OnPropertyChanged(nameof(HasAssistantChanges));
    }

    internal void PutBack(AssistantLog.Entry entry)
    {
        if (!IsPuttingBack)
            PutBackAsync([entry]).Forget("Putting back what an assistant changed", tell: true);
    }

    internal void PutBackAll(IReadOnlyList<AssistantLog.Entry> run)
    {
        if (!IsPuttingBack)
            PutBackAsync(run).Forget("Putting back what an assistant changed", tell: true);
    }

    // Newest first, so each step is undone before the one it built on (mail moves back before its folder goes); it stops
    // at the first that can't be put back and says why.
    private async Task PutBackAsync(IReadOnlyList<AssistantLog.Entry> changes)
    {
        var wanted = changes.Where(e => e.CanPutBack).OrderByDescending(e => e.At).ToList();
        if (wanted.Count == 0)
        {
            AssistantChangesMessage = "That has been put back already.";
            return;
        }
        IsPuttingBack = true;
        AssistantChangesMessage = "Putting it back…";
        var mailBack = new AssistantMailPutBack(services.Store, services.Mail);
        var done = 0;
        string? problem = null;
        try
        {
            foreach (var entry in wanted)
            {
                problem = AssistantMailPutBack.Handles(entry.Field)
                    ? await mailBack.ApplyAsync(entry)
                    : new AssistantPutBack(services.Store, services.Projects, services.Clients, services.Contacts, services.Notes).Apply(entry);
                if (problem is not null)
                {
                    AssistantChangesMessage = wanted.Count == 1 ? problem : AssistantRuns.PutBackSaid(done, wanted.Count, entry.What, problem);
                    break;
                }
                done++;
            }
            if (problem is null)
                AssistantChangesMessage = wanted.Count == 1 ? "Put back." : AssistantRuns.PutBackSaid(done, wanted.Count, null, null);
        }
        finally
        {
            IsPuttingBack = false;
            LoadAssistantChanges();
            if (done > 0 && wanted.Any(e => AssistantMailPutBack.Handles(e.Field)))
                services.AreasChanged?.Invoke(["mail"]);
        }
    }
}

/// <summary>One assistant's changes close together: a heading, Put back all, and each change.</summary>
public sealed partial class AssistantChangeRun(IReadOnlyList<AssistantLog.Entry> run, SettingsAssistantChangesViewModel page) : ObservableObject
{
    public string Heading => AssistantRuns.Heading(run[0].Who, run[^1].At, run[0].At, run.Count);
    public IReadOnlyList<AssistantChangeRow> Rows { get; } = [.. run.Take(SettingsAssistantChangesViewModel.ChangesShown).Select(e => new AssistantChangeRow(e, page))];

    /// <summary>A long run lists its newest changes; this says how many more there are, which Put back all takes too.</summary>
    public string MoreText => run.Count > Rows.Count ? $"And {run.Count - Rows.Count} more before these. Put back all covers them too." : "";

    /// <summary>Offered when more than one of them can still be put back.</summary>
    public bool CanPutBackAll => run.Count(e => e.CanPutBack) > 1;

    [RelayCommand]
    private void PutBackAll() => page.PutBackAll(run);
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
