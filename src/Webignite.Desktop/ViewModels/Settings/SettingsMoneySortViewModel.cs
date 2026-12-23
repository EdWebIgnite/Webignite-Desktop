using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Mail;

namespace Webignite.Desktop.ViewModels;

/// <summary>A colour a kind of money mail can get: a mail category, or none.</summary>
public sealed record MoneyColourChoice(string? Keyword, string Name, string Colour)
{
    public bool HasColour => Keyword is not null;
    public override string ToString() => Name;
}

/// <summary>
/// Settings, Mail, When money mail arrives: supplier invoices, statements, and receipts or proof of payment are
/// spotted in new inbox mail, and each kind goes to its folder (made inside Inbox the first time) with its colour, or
/// is left alone. What's been learned from mail moved by hand (per sender and kind of mail) is listed, to forget. Setting <c>money-sort</c>.
/// </summary>
public sealed partial class SettingsMoneySortViewModel : ObservableObject
{
    private readonly AppServices services;
    private bool loading;

    public SettingsMoneySortViewModel(AppServices services)
    {
        this.services = services;
        Refresh();
    }

    [ObservableProperty] public partial bool On { get; set; }

    public ObservableCollection<MoneySortRow> Kinds { get; } = [];
    public ObservableCollection<MoneyLearnedRow> Learned { get; } = [];
    public bool HasLearned => Learned.Count > 0;

    /// <summary>The colours on offer: the mail categories (the sorting groups among them), then none.</summary>
    public IReadOnlyList<MoneyColourChoice> Colours { get; private set; } = [];

    private readonly ReadBefore read = new();

    private object Saved => new { services.Settings.MoneySort, services.Settings.MailCategories, Groups = MailTriage.Groups(services) };

    /// <summary>Reads it again if it changed elsewhere since: a mail moved by hand teaches it, and so does the other PC.</summary>
    public void Refresh()
    {
        if (read.IsSame(Saved))
            return;
        loading = true;
        var settings = services.Settings.MoneySort;
        On = settings.On;
        Colours = [.. Triage.WithGroups(services.Settings.MailCategories, MailTriage.Groups(services)).Select(c => new MoneyColourChoice(c.Keyword, c.Name, c.Colour)),
            new MoneyColourChoice(null, "No colour", "")];
        OnPropertyChanged(nameof(Colours));
        Kinds.Clear();
        foreach (var kind in Enum.GetValues<MoneyKind>())
            Kinds.Add(new MoneySortRow(settings.For(kind), this));
        Learned.Clear();
        foreach (var lesson in settings.Lessons.OrderBy(l => l.Sender, StringComparer.Ordinal).ThenBy(l => l.Shape, StringComparer.Ordinal))
            Learned.Add(new MoneyLearnedRow(lesson.Sender, MoneyMail.ShapeShown(lesson.Shape), MoneyMail.LearnedAs(lesson.Kind), lesson, this));
        // Learned for a whole sender before lessons were kept per kind of mail.
        foreach (var (address, word) in settings.Senders.OrderBy(s => s.Key, StringComparer.Ordinal))
            Learned.Add(new MoneyLearnedRow(address, word == MoneyMail.None ? "All their mail" : "Their money mail", MoneyMail.LearnedAs(word), null, this));
        OnPropertyChanged(nameof(HasLearned));
        loading = false;
    }

    partial void OnOnChanged(bool value)
    {
        if (loading)
            return;
        services.Settings.MoneySort = services.Settings.MoneySort with { On = value };
        read.Take(Saved);
    }

    internal MoneyColourChoice ChoiceFor(string? keyword) =>
        Colours.FirstOrDefault(c => c.Keyword is not null && c.Keyword.Equals(keyword, StringComparison.OrdinalIgnoreCase)) ?? Colours[^1];

    internal void Save(MoneySortKind kind)
    {
        if (loading)
            return;
        var settings = services.Settings.MoneySort;
        services.Settings.MoneySort = settings with
        {
            Kinds = [.. Enum.GetValues<MoneyKind>().Select(k => k == kind.Kind ? kind : settings.For(k))],
        };
        read.Take(Saved);
    }

    internal void Forget(MoneyLearnedRow row)
    {
        var settings = services.Settings.MoneySort;
        services.Settings.MoneySort = row.Lesson is { } lesson
            ? MoneyMail.Forget(settings, lesson)
            : settings with { Senders = settings.Senders.Where(s => s.Key != row.Address).ToDictionary(StringComparer.Ordinal) };
        read.Take(Saved);
        Learned.Remove(row);
        OnPropertyChanged(nameof(HasLearned));
    }
}

/// <summary>One kind of money mail: on or off, its folder and its colour, saved as they change.</summary>
public sealed partial class MoneySortRow : ObservableObject
{
    private readonly SettingsMoneySortViewModel owner;
    private readonly MoneyKind kind;

    public MoneySortRow(MoneySortKind saved, SettingsMoneySortViewModel owner)
    {
        this.owner = owner;
        kind = saved.Kind;
        On = saved.On;
        Folder = saved.Folder;
        Colour = owner.ChoiceFor(saved.Category);
    }

    public string Name => MoneyMail.Name(kind);

    public string Hint => kind switch
    {
        MoneyKind.Invoice => "Bills and tax invoices from suppliers.",
        MoneyKind.Statement => "Statements of account from suppliers and the bank.",
        _ => "Receipts, proof of payment and remittance advice, from anyone.",
    };

    public IReadOnlyList<MoneyColourChoice> Colours => owner.Colours;

    [ObservableProperty] public partial bool On { get; set; }
    [ObservableProperty] public partial string Folder { get; set; } = "";
    [ObservableProperty] public partial MoneyColourChoice? Colour { get; set; }

    partial void OnOnChanged(bool value) => Save();
    partial void OnFolderChanged(string value) => Save();
    partial void OnColourChanged(MoneyColourChoice? value) => Save();

    private void Save() => owner.Save(new MoneySortKind { Kind = kind, On = On, Folder = Folder.Trim(), Category = Colour?.Keyword ?? "" });
}

/// <summary>
/// What was learned from mail moved by hand, with Forget: a sender and which of their mail (a subject, numbers and
/// dates left out), or a whole sender learned before lessons were kept per kind of mail (no lesson).
/// </summary>
public sealed partial class MoneyLearnedRow(string address, string mail, string learnedAs, MoneyLesson? lesson, SettingsMoneySortViewModel owner)
{
    public string Address => address;
    public string Mail => mail;
    public string As => learnedAs;
    internal MoneyLesson? Lesson => lesson;

    [RelayCommand]
    private void Forget() => owner.Forget(this);
}
