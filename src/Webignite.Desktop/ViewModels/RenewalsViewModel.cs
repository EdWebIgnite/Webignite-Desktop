using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core;
using Webignite.Core.Documents;
using Webignite.Core.Renewals;
using Webignite.Core.Tasks;

namespace Webignite.Desktop.ViewModels;

/// <summary>
/// Renewals, in the Planner: things that expire or renew for the people worked for, the family and the companies (MOT,
/// insurance, passports, licences, the TV licence, contracts, memberships, subscriptions, warranties), soonest first,
/// with the reminders due at the top. Each can be made a task, put in the diary, or marked Renewed (on to its next
/// date), each with Undo. Kept in the encrypted <c>renewals</c> table, on this PC (Webignite's dormant renewals, with
/// the household's kinds added); the sweep reminds of them at their days before.
/// </summary>
public sealed partial class RenewalsViewModel : ViewModelBase, IRefreshable, IHoldsWork
{
    /// <summary>One is being changed, or something was typed for a new one, so the page stays while it is there.</summary>
    public bool HoldsWork => IsEditing || Typed;

    // The name is filled in with the kind by itself, so on its own that isn't typing.
    private bool Typed => Date is not null || Cost.Trim().Length > 0 || Provider.Trim().Length > 0 || Notes.Trim().Length > 0
        || Name.Trim().Length > 0 && Kinds.All(k => k.Label != Name);

    /// <summary>What the form holds that isn't saved, in words for the note on closing; null when nothing.</summary>
    internal string? Unsaved() => HoldsWork ? $"{(Name.Trim().Length > 0 ? Name.Trim() : "A renewal")} in Renewals isn't saved." : null;

    private readonly AppServices services;

    public RenewalsViewModel(AppServices services)
    {
        this.services = services;
        Refresh();
        OnKindChanged(Kind);
    }

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);

    public ObservableCollection<RenewalRow> Due { get; } = [];
    public ObservableCollection<RenewalRow> All { get; } = [];
    public bool HasDue => Due.Count > 0;
    public bool IsEmpty => All.Count == 0;

    [ObservableProperty] public partial string Message { get; set; } = "";

    // The form: a new one, or the one being changed.
    public static IReadOnlyList<Choice<RenewalKind>> Kinds { get; } = [.. RenewalRules.PlannerKinds.Select(k => new Choice<RenewalKind>(RenewalRules.KindLabel(k), k))];
    private static readonly IReadOnlyList<Choice<int>> UsualRepeats = [.. RenewalRules.RepeatChoices.Select(m => new Choice<int>(RenewalRules.Repeats(m), m))];

    /// <summary>How often it repeats: the usual ones, and the one being changed's own when it isn't among them.</summary>
    [ObservableProperty] public partial IReadOnlyList<Choice<int>> Repeats { get; private set; } = UsualRepeats;

    /// <summary>Who it can be for: nobody in particular, each person worked for (the family among them), each company.</summary>
    public IReadOnlyList<Choice<string?>> ForChoices =>
    [
        new("Nobody in particular", null),
        .. services.Team().People.Select(p => new Choice<string?>(p.Name, "p:" + p.Id)),
        .. services.Settings.Companies.Companies.Select(c => new Choice<string?>(c.Name, "c:" + c.Id)),
    ];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEditing), nameof(FormTitle), nameof(SaveLabel))]
    public partial string? EditingId { get; private set; }

    public bool IsEditing => EditingId is not null;
    public string FormTitle => IsEditing ? "Change it" : "Add a renewal";
    public string SaveLabel => IsEditing ? "Save" : "Add";

    [ObservableProperty] public partial Choice<RenewalKind> Kind { get; set; } = Kinds[1];
    [ObservableProperty] public partial string Name { get; set; } = "";
    [ObservableProperty] public partial Choice<string?>? For { get; set; }
    [ObservableProperty] public partial DateTime? Date { get; set; }
    [ObservableProperty] public partial Choice<int> Repeat { get; set; } = UsualRepeats[0];
    [ObservableProperty] public partial string Cost { get; set; } = "";
    [ObservableProperty] public partial string Provider { get; set; } = "";
    [ObservableProperty] public partial string RemindDays { get; set; } = "30, 7";
    [ObservableProperty] public partial string Notes { get; set; } = "";

    // Picking a kind fills in how often it usually repeats and when to be reminded, while nothing has been typed over them.
    partial void OnKindChanged(Choice<RenewalKind> value)
    {
        if (IsEditing)
            return;
        Repeat = Repeats.FirstOrDefault(r => r.Value == RenewalRules.UsualMonths(value.Value)) ?? Repeats[0];
        RemindDays = RenewalRules.ShowDays(RenewalRules.ReminderDays(new Renewal { Id = "", Name = "", Kind = value.Value, RenewsOn = Today }));
        if (Name.Length == 0 || Kinds.Any(k => k.Label == Name))
            Name = value.Value == RenewalKind.Other ? "" : value.Label;
    }

    public void Refresh()
    {
        var today = Today;
        var renewals = Planner().OrderBy(r => r.RenewsOn).ToList();
        var due = RenewalRules.RemindersDue(renewals, today).Select(d => d.Renewal.Id).ToHashSet(StringComparer.Ordinal);
        Due.Clear();
        All.Clear();
        foreach (var renewal in renewals)
        {
            var row = new RenewalRow(renewal, WhoName(renewal), due.Contains(renewal.Id), today, this);
            (row.IsDue ? Due : All).Add(row);
        }
        For ??= ForChoices[0];
        OnPropertyChanged(nameof(HasDue));
        OnPropertyChanged(nameof(IsEmpty));
    }

    private IEnumerable<Renewal> Planner() => services.Store.ListRenewals().Where(r => !RenewalRules.IsWebsite(r.Kind));

    /// <summary>The name a renewal is said with: the person's, or the company's; nobody's for the family's.</summary>
    internal string? WhoName(Renewal renewal) =>
        renewal.For is { } who && services.Team().People.FirstOrDefault(p => p.Id == who) is { Family: false } person ? person.Name
        : Webignite.Core.People.WhoFor.Of(services.Settings.Companies, renewal.CompanyId)?.Name;

    private void Changed()
    {
        Refresh();
        services.AreasChanged?.Invoke(["renewals"]);
    }

    [RelayCommand]
    private void Save()
    {
        if (Date is not { } date)
        {
            Message = "Say the day it renews or expires.";
            return;
        }
        if (RenewalRules.ReadDays(RemindDays) is not { } days)
        {
            Message = "Write the days before to be reminded as numbers, like 30, 7.";
            return;
        }
        decimal? cost = null;
        if (Cost.Trim().Length > 0)
        {
            if (Money.Parse(Cost) is not { } typed)
            {
                Message = "The cost doesn't read as an amount.";
                return;
            }
            cost = typed;
        }
        var before = EditingId is { } id ? services.Store.ListRenewals().FirstOrDefault(r => r.Id == id) : null;
        var who = For?.Value;
        var form = (opened ?? before ?? new Renewal { Id = Renewal.NewId(), Name = "", RenewsOn = DateOnly.FromDateTime(date), Created = DateTimeOffset.UtcNow }) with
        {
            Kind = Kind.Value,
            Name = Name.Trim(),
            For = who is { } p && p.StartsWith("p:", StringComparison.Ordinal) ? p[2..] : null,
            CompanyId = who is { } c && c.StartsWith("c:", StringComparison.Ordinal) ? c[2..] : null,
            RenewsOn = DateOnly.FromDateTime(date),
            PeriodMonths = Repeat.Value,
            Cost = cost,
            Provider = Blank(Provider),
            RemindDays = days,
            Notes = Blank(Notes),
        };
        // Onto the renewal as it is stored now: it may have been renewed since this opened.
        var renewal = before is not null && opened is not null ? RenewalRules.ChangeOnto(before, opened, form) : form;
        var problems = RenewalRules.CheckPlanner(renewal);
        if (problems.Count > 0)
        {
            Message = string.Join(" ", problems);
            return;
        }
        services.Store.SaveRenewal(renewal);
        Clear();
        Changed();
        services.OfferUndo(before is null ? $"Added {renewal.Name}" : $"Changed {renewal.Name}", () =>
        {
            if (before is null)
                services.Store.DeleteRenewal(renewal.Id);
            else
                services.Store.UndoRenewalChange(before, renewal);
            Changed();
        });
    }

    [RelayCommand]
    private void Clear()
    {
        EditingId = null;
        opened = null;
        Repeats = UsualRepeats;
        Name = Cost = Provider = Notes = Message = "";
        Date = null;
        Kind = Kinds[1];
        OnKindChanged(Kind);
        For = ForChoices[0];
    }

    private static string? Blank(string text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    // The renewal as it was when it was put in the form.
    private Renewal? opened;

    /// <summary>Puts a renewal in the form to change it.</summary>
    public void Edit(Renewal renewal)
    {
        EditingId = renewal.Id;
        opened = renewal;
        Kind = Kinds.FirstOrDefault(k => k.Value == renewal.Kind) ?? Kinds[^1];
        Name = renewal.Name;
        For = ForChoices.FirstOrDefault(f => f.Value == (renewal.For is { } p ? "p:" + p : renewal.CompanyId is { } c ? "c:" + c : null)) ?? ForChoices[0];
        Date = renewal.RenewsOn.ToDateTime(TimeOnly.MinValue);
        Repeats = UsualRepeats.Any(r => r.Value == renewal.PeriodMonths) ? UsualRepeats
            : [.. UsualRepeats, new Choice<int>(RenewalRules.Repeats(renewal.PeriodMonths), renewal.PeriodMonths)];
        Repeat = Repeats.First(r => r.Value == renewal.PeriodMonths);
        Cost = renewal.Cost is { } cost ? cost.ToString("0.##", CultureInfo.CurrentCulture) : "";
        Provider = renewal.Provider ?? "";
        RemindDays = RenewalRules.ShowDays(RenewalRules.ReminderDays(renewal));
        Notes = renewal.Notes ?? "";
        Message = "";
    }

    /// <summary>Renewed: on to its next date, with Undo. One that happens once is taken off instead.</summary>
    internal void Renewed(Renewal renewal)
    {
        // As it is stored now; renewed on the other PC already, or gone, there is nothing to do twice.
        if (Stored(renewal) is not { } now || now.RenewsOn != renewal.RenewsOn)
        {
            Refresh();
            return;
        }
        renewal = now;
        if (renewal.PeriodMonths <= 0)
        {
            Remove(renewal);
            return;
        }
        var next = RenewalRules.Next(renewal);
        services.Store.SaveRenewal(next);
        Changed();
        services.OfferUndo($"{renewal.Name} renewed, next on {next.RenewsOn.ToString("d MMM yyyy", CultureInfo.CurrentCulture)}", () =>
        {
            services.Store.UndoRenewed(renewal, null);
            Changed();
        });
    }

    private Renewal? Stored(Renewal renewal) => services.Store.ListRenewals().FirstOrDefault(r => r.Id == renewal.Id);

    internal void Remove(Renewal renewal)
    {
        renewal = Stored(renewal) ?? renewal;
        services.Store.DeleteRenewal(renewal.Id);
        Changed();
        services.OfferUndo($"Took {renewal.Name} off", () =>
        {
            services.Store.SaveRenewal(renewal);
            Changed();
        });
    }

    /// <summary>
    /// The New task panel to sort it, due a week before, for whoever it is for; asked twice, it says it's there.
    /// </summary>
    internal void MakeTask(Renewal renewal)
    {
        var task = RenewalRules.MakeTask(renewal, WhoName(renewal), Today, DateTimeOffset.UtcNow);
        if (services.Store.ListTasks().FirstOrDefault(t => t.AutoKey == task.AutoKey && !t.Done) is { } there)
        {
            Message = $"\"{there.Title}\" is on the list already.";
            return;
        }
        Message = "";
        services.Go.NewTask(TaskStart.Of(task, services.Clients.Find(task.Customer)?.Id, $"From the renewal of {renewal.Name.Trim()}"));
    }

    /// <summary>An all-day entry on its date, in the diary of whoever it is for (the family's for the family), with Undo.</summary>
    internal void PutInDiary(Renewal renewal)
    {
        var diaries = services.Settings.Diaries.Calendars;
        var diary = renewal.For is { } who && diaries.Any(c => c.Key == who) ? who
            : renewal.For is not null && services.Team().People.Any(p => p.Id == renewal.For && p.Family) ? diaries.FirstOrDefault(c => c.Family)?.Key : null;
        var entry = RenewalRules.ToEvent(renewal, WhoName(renewal), diary);
        if (services.Store.GetEvent(entry.Id) is not null)
        {
            Message = $"{renewal.Name} is in the diary already.";
            return;
        }
        var made = services.Store.SaveEvent(entry);
        services.AreasChanged?.Invoke(["calendar"]);
        Message = "";
        Refresh();
        services.OfferUndo($"Put {made.Title} in the diary", () =>
        {
            services.Store.DeleteEvent(made.Id);
            services.AreasChanged?.Invoke(["calendar"]);
            Refresh();
        });
    }

    internal bool InDiary(Renewal renewal) => services.Store.GetEvent(RenewalRules.ToEvent(renewal, null, null).Id) is not null;

    /// <summary>Keeps a file (the policy PDF) with a renewal, with Undo.</summary>
    internal void AddFile(Renewal renewal, string path)
    {
        if (services.Store.ListRenewals().FirstOrDefault(r => r.Id == renewal.Id) is not { } now || now.Files.Contains(path, StringComparer.OrdinalIgnoreCase))
            return;
        services.Store.SaveRenewal(now with { Files = [.. now.Files, path] });
        Changed();
        services.OfferUndo($"Kept {Path.GetFileName(path)} with {renewal.Name}", () =>
        {
            if (services.Store.ListRenewals().FirstOrDefault(r => r.Id == renewal.Id) is { } then)
                services.Store.SaveRenewal(then with { Files = [.. then.Files.Where(f => !string.Equals(f, path, StringComparison.OrdinalIgnoreCase))] });
            Changed();
        });
    }

    internal void OpenFile(string path) => FileOpening.Open(services, path, Path.GetFileName(path));

    /// <summary>A renewal's right-click menu.</summary>
    public IReadOnlyList<MenuLine> Menu(Renewal renewal)
    {
        var lines = new List<MenuLine>
        {
            new(renewal.PeriodMonths > 0 ? "Renewed" : "Done, take it off", () => Renewed(renewal)) { Tip = renewal.PeriodMonths > 0 ? "On to its next date" : null },
            new("Make a task…", () => MakeTask(renewal)) { Tip = "Opens New task, due a week before: you pick where it goes" },
            new("Put in the diary", () => PutInDiary(renewal)),
            new("Change", () => Edit(renewal)),
        };
        if (renewal.Files.Count > 0)
            lines.Add(new("Open a file") { Items = [.. renewal.Files.Select(f => new MenuLine(Path.GetFileName(f), () => OpenFile(f)))] });
        lines.Add(MenuLine.Separator);
        lines.Add(new("Remove", () => Remove(renewal)));
        return lines;
    }
}

/// <summary>One renewal on the page: whose and what, when and how soon, what it costs, and its buttons.</summary>
public sealed partial class RenewalRow(Renewal renewal, string? whoName, bool due, DateOnly today, RenewalsViewModel owner)
{
    public Renewal Renewal => renewal;
    public string Title => RenewalRules.Title(renewal, whoName);
    public string When => renewal.RenewsOn.ToString("ddd d MMM yyyy", CultureInfo.CurrentCulture);
    public string DueWords => RenewalRules.DueWords(renewal, today);
    public bool IsDue => due;
    public bool Late => renewal.RenewsOn < today;
    public string Detail => string.Join(" · ", new[]
    {
        RenewalRules.KindLabel(renewal.Kind) == renewal.Name ? null : RenewalRules.KindLabel(renewal.Kind),
        renewal.Provider,
        RenewalRules.Repeats(renewal.PeriodMonths),
        renewal.Cost is { } cost ? Money.Show(cost) : null,
        "Reminders " + string.Join(" and ", RenewalRules.ReminderDays(renewal).Select(d => d >= 60 && d % 30 is 0 or 1 or 2 or 3 ? $"{d / 30} months" : Wording.Days(d))) + " before",
    }.Where(s => !string.IsNullOrWhiteSpace(s)));
    public string Notes => renewal.Notes ?? "";
    public bool HasNotes => Notes.Length > 0;
    public IReadOnlyList<string> Files => renewal.Files;
    public bool HasFiles => renewal.Files.Count > 0;
    public string RenewedLabel => renewal.PeriodMonths > 0 ? "Renewed" : "Done";

    /// <summary>Its right-click menu, made when asked for.</summary>
    public IReadOnlyList<MenuLine> Menu() => owner.Menu(renewal);

    [RelayCommand]
    private void Renewed() => owner.Renewed(renewal);

    [RelayCommand]
    private void MakeTask() => owner.MakeTask(renewal);

    [RelayCommand]
    private void PutInDiary() => owner.PutInDiary(renewal);

    [RelayCommand]
    private void Edit() => owner.Edit(renewal);

    [RelayCommand]
    private void OpenFile(string path) => owner.OpenFile(path);

    internal void AddFile(string path) => owner.AddFile(renewal, path);
}
