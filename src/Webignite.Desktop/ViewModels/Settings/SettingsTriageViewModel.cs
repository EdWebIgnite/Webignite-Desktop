using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Mail;

namespace Webignite.Desktop.ViewModels;

/// <summary>
/// Settings, Mail, Sorting groups: the groups Sort into groups and the morning sweep put mail in. Webignite's own are
/// listed; the person adds their own with a name and the words that put a mail there (setting <c>triage-groups</c>,
/// shared with the other PC). Each becomes a mail category at once, so mail can be moved there by hand too, and moving
/// a mail there teaches it for that sender.
/// </summary>
public sealed partial class SettingsTriageViewModel : ObservableObject
{
    private readonly AppServices services;

    public SettingsTriageViewModel(AppServices services)
    {
        this.services = services;
        Refresh();
    }

    /// <summary>Webignite's own groups, in the order they're counted: "Quote requests, Support, ...".</summary>
    public string BuiltInText => string.Join(", ", MailTriage.Groups(services).Where(g => !g.Own).Select(g => g.Name));

    public ObservableCollection<TriageGroupRow> Own { get; } = [];

    public bool HasOwn => Own.Count > 0;

    [ObservableProperty] public partial string NewName { get; set; } = "";
    [ObservableProperty] public partial string NewWords { get; set; } = "";
    [ObservableProperty] public partial string Message { get; set; } = "";

    private readonly ReadBefore read = new();

    /// <summary>Reads the groups again if they changed elsewhere since, such as on the other PC.</summary>
    public void Refresh()
    {
        if (read.IsSame(services.Settings.TriageGroups))
            return;
        // Words typed for a group and not saved yet stay in their box.
        var typed = Own.Where(r => r.IsTyped).ToDictionary(r => r.Keyword, r => r.WordsText, StringComparer.Ordinal);
        Own.Clear();
        foreach (var group in services.Settings.TriageGroups.Own)
            Own.Add(new TriageGroupRow(group, this) { WordsText = typed.GetValueOrDefault(group.Keyword) ?? TriageGroupRow.Shown(group) });
        OnPropertyChanged(nameof(HasOwn));
        OnPropertyChanged(nameof(BuiltInText));
    }

    [RelayCommand]
    private void Add()
    {
        var keyword = Triage.OwnKeyword(NewName);
        if (keyword.Length == 0)
        {
            Message = "Type a name for the group, e.g. Hosting.";
            return;
        }
        var saved = services.Settings.TriageGroups;
        if (MailTriage.Groups(services).Any(g => g.Keyword == keyword || g.Name.Equals(NewName.Trim(), StringComparison.OrdinalIgnoreCase)))
        {
            Message = $"There is a group called {NewName.Trim()} already.";
            return;
        }
        var colours = MailCategories.Colours;
        var group = new TriageGroupDef(keyword, NewName.Trim(), colours[(saved.Own.Count + 7) % colours.Count]) { Own = true, Words = Words(NewWords) };
        Save(saved with { Own = [.. saved.Own, group] });
        NewName = "";
        NewWords = "";
        Message = $"{group.Name} added. Sort into groups puts mail with its words there, and moving a mail there teaches it that sender.";
    }

    internal void ChangeWords(TriageGroupDef group, string typed)
    {
        var saved = services.Settings.TriageGroups;
        Save(saved with { Own = [.. saved.Own.Select(g => g.Keyword == group.Keyword ? g with { Words = Words(typed) } : g)] }, refresh: false);
        Message = $"{group.Name}'s words saved.";
    }

    internal void Remove(TriageGroupDef group)
    {
        var saved = services.Settings.TriageGroups;
        var at = saved.Own.ToList().FindIndex(g => g.Keyword == group.Keyword);
        Save(saved with { Own = [.. saved.Own.Where(g => g.Keyword != group.Keyword)] });
        Message = $"{group.Name} is no longer a sorting group. Mail already in it keeps the category; take that off under Mail, Categories if you like.";
        services.OfferUndo($"Removed the sorting group {group.Name}", () =>
        {
            var now = services.Settings.TriageGroups;
            Save(now with { Own = Webignite.Core.Layout.ListUndo.PutBack(now.Own, saved.Own[Math.Max(at, 0)], at, g => g.Keyword) });
            Message = "";
        });
    }

    private void Save(TriageSettings changed, bool refresh = true)
    {
        services.Settings.TriageGroups = changed;
        // Each group is a mail category straight away, so mail can be put there by hand as well.
        var withGroups = Triage.WithGroups(services.Settings.MailCategories, MailTriage.Groups(services));
        if (withGroups.Count != services.Settings.MailCategories.Count)
            services.Settings.MailCategories = withGroups;
        if (refresh)
            Refresh();
        else
            read.Take(changed);
    }

    /// <summary>"xneelo, cPanel, hosting renewal" as the list of words.</summary>
    public static IReadOnlyList<string> Words(string typed) =>
        [.. typed.Split([',', ';', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase)];
}

/// <summary>One of the person's own sorting groups in Settings: its name, its words to change, and Remove.</summary>
public sealed partial class TriageGroupRow(TriageGroupDef group, SettingsTriageViewModel owner) : ObservableObject
{
    public string Name => group.Name;
    public string Colour => group.Colour;

    internal string Keyword => group.Keyword;

    internal static string Shown(TriageGroupDef group) => string.Join(", ", group.Words);

    private string saved = Shown(group);

    /// <summary>Something typed here isn't saved yet.</summary>
    internal bool IsTyped => WordsText != saved;

    [ObservableProperty] public partial string WordsText { get; set; } = Shown(group);

    [RelayCommand]
    private void SaveWords()
    {
        owner.ChangeWords(group, WordsText);
        saved = WordsText;
    }

    [RelayCommand]
    private void Remove() => owner.Remove(group);
}
