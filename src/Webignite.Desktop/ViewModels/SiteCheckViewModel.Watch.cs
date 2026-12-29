using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Web;

namespace Webignite.Desktop.ViewModels;

/// <summary>The watched sites: every client website, plus any added here, visited every 15 minutes.</summary>
public sealed partial class SiteCheckViewModel
{
    public ObservableCollection<WatchedSiteViewModel> Watched { get; } = [];
    public bool HasWatched => Watched.Count > 0;

    [ObservableProperty] public partial string WatchSummary { get; set; } = "";
    [ObservableProperty] public partial bool WatchProblem { get; set; }

    public bool WatchOn
    {
        get => services.Settings.Uptime.On;
        set
        {
            services.Settings.Uptime = services.Settings.Uptime with { On = value };
            OnPropertyChanged();
            RefreshWatched();
        }
    }

    /// <summary>Rebuilds the list from the settings, after a round of visits or a change.</summary>
    public void RefreshWatched()
    {
        var settings = services.Settings.Uptime;
        var now = DateTimeOffset.Now;
        var today = DateOnly.FromDateTime(DateTime.Today);
        Watched.Clear();
        foreach (var domain in Uptime.Domains(services.Clients.List(), settings))
            Watched.Add(new WatchedSiteViewModel(domain, settings.Sites.GetValueOrDefault(domain.Domain), now, today, this));
        (WatchSummary, WatchProblem) = Uptime.Summary([.. Watched.Select(w => settings.Sites.GetValueOrDefault(w.Domain))], settings, services.SiteWatch.LastRun, services.SiteWatch.WasOffline, today);
        OnPropertyChanged(nameof(HasWatched));
        OnPropertyChanged(nameof(WatchOn));
    }

    private bool CanWatch() => Domains.Of(Address) is not null;

    [RelayCommand(CanExecute = nameof(CanWatch))]
    private async Task Watch()
    {
        if (Domains.Of(Address) is not { } domain)
            return;
        services.Settings.Uptime = Uptime.Add(services.Settings.Uptime, domain, services.Clients.List());
        RefreshWatched();
        await CheckAll();
    }

    [RelayCommand]
    private async Task CheckAll()
    {
        if (services.SiteWatch.Running)
            return;
        WatchSummary = "Checking…";
        WatchProblem = false;
        var alerts = await services.SiteWatch.RunAsync();
        Announce?.Invoke(alerts);
        RefreshWatched();
    }

    internal void StopWatching(string domain)
    {
        var before = services.Settings.Uptime;
        services.Settings.Uptime = Uptime.Remove(before, domain, services.Clients.List());
        RefreshWatched();
        services.OfferUndo($"Stopped watching {domain}", () =>
        {
            services.Settings.Uptime = Uptime.PutBack(services.Settings.Uptime, before, domain);
            RefreshWatched();
        });
    }

    /// <summary>Set by the main view model: shows the notes for sites that went down or came back.</summary>
    public Action<IReadOnlyList<UptimeAlert>>? Announce { get; set; }
}

public sealed partial class WatchedSiteViewModel(WatchedDomain domain, WatchedSite? site, DateTimeOffset now, DateOnly today, SiteCheckViewModel owner) : ViewModelBase
{
    public string Domain => domain.Domain;
    public string Client => domain.Client ?? "Added here";
    public string Status => Uptime.Status(site, now);
    public bool Down => site is not null && Uptime.IsDown(site);
    public string Percent => site is null ? "" : Uptime.PercentText(site);
    public string Certificate => Uptime.Certificate(site, today);
    public bool CertificateProblem => Uptime.CertificateProblem(site, today);
    public string Note => site?.Last?.Problem ?? "";

    [RelayCommand]
    private void Stop() => owner.StopWatching(domain.Domain);
}
