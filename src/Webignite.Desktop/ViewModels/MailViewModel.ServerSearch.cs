using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core;
using Webignite.Core.Mail;
using Webignite.Mail;

namespace Webignite.Desktop.ViewModels;

/// <summary>
/// Searching the mail servers, asked for with a click: typing only searches the mail kept on this PC, which is the newest
/// of each folder. What the servers find joins the results, for as long as that search stands.
/// </summary>
public partial class MailViewModel
{
    // What the servers found, and the search it was found for.
    private (string Query, IReadOnlyList<MailSummary> Mail) onServer = ("", []);

    private bool AskedServer => onServer.Query.Length > 0 && onServer.Query == Search.Trim();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSearchServer))]
    public partial bool SearchingServer { get; set; }

    public bool CanSearchServer => Search.Trim().Length > 0 && Filter != MailFilter.Waiting && !SearchingServer && !AskedServer && accounts.Count > 0;

    // The search box changed, or a filter did: the button comes or goes.
    private void ServerSearchChanged() => OnPropertyChanged(nameof(CanSearchServer));

    private IReadOnlyList<MailSummary> WithServerFinds(IReadOnlyList<MailSummary> here) =>
        AskedServer ? MailSearch.Newest([.. here, .. onServer.Mail]) : here;

    // What the servers found follows what is done to it here, so it doesn't come back or lose its mark when the list shows again.
    private void ServerFindsChanged(IReadOnlyDictionary<(string, string, uint), MailSummary> changed) =>
        onServer = (onServer.Query, [.. onServer.Mail.Select(m => changed.GetValueOrDefault(Key(m), m))]);

    private void ServerFindsGone(HashSet<(string, string, uint)> gone) =>
        onServer = (onServer.Query, [.. onServer.Mail.Where(m => !gone.Contains(Key(m)))]);

    [RelayCommand]
    private async Task SearchServer()
    {
        var query = Search.Trim();
        if (!CanSearchServer)
            return;
        SearchingServer = true;
        SetStatus("Searching the mail server…", false);
        var found = new List<MailSummary>();
        var problems = new List<string>();
        try
        {
            foreach (var account in accounts.ToList())
            {
                try
                {
                    found.AddRange(await services.Mail.SearchServerAsync(account, query));
                }
                catch (MailException e)
                {
                    problems.Add($"{account.Address}: {e.Message}");
                }
                if (Search.Trim() != query)
                {
                    SetStatus("", false);
                    return; // something else is being looked for by now
                }
            }
        }
        finally
        {
            SearchingServer = false;
        }
        // One that couldn't be asked can be tried again.
        onServer = problems.Count > 0 && found.Count == 0 ? ("", []) : (query, MailSearch.Newest(found));
        ServerSearchChanged();
        SetStatus(problems.Count > 0 ? string.Join("  ·  ", problems)
            : found.Count == 0 ? "The mail server has nothing more for that search."
            : $"{Wording.Count(onServer.Mail.Count, "more mail", "more mails")} found on the mail server.", problems.Count > 0);
        ShowCurrent();
    }
}
