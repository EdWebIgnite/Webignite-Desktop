using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.People;
using Webignite.Core.Projects;

namespace Webignite.Desktop.ViewModels;

/// <summary>
/// Settings, Companies: the companies and, with the personal assistant tools on, the people worked for (a task can be for one; one can be the family)
/// and the companies (a task can belong to one), each with a colour. Changes save as they are made.
/// </summary>
public sealed partial class SettingsPeopleViewModel : ObservableObject
{
    private readonly AppServices services;

    public SettingsPeopleViewModel(AppServices services)
    {
        this.services = services;
        Load();
    }

    internal AppServices Services => services;

    public IReadOnlyList<string> Colours => WhoFor.Colours;

    /// <summary>Whether Xero is used, for what a company's Billing says it holds.</summary>
    public bool UsesXero => services.UsesXero;

    public ObservableCollection<PersonEditRow> People { get; } = [];
    public ObservableCollection<CompanyEditRow> Companies { get; } = [];

    [ObservableProperty] public partial string NewPerson { get; set; } = "";
    [ObservableProperty] public partial string NewCompany { get; set; } = "";

    private readonly ReadBefore read = new();

    private object Saved => new { services.Team().People, services.Settings.Companies.Companies };

    /// <summary>Reads the people and companies again if they changed elsewhere since: on another page or the other PC.</summary>
    public void Refresh()
    {
        if (!read.IsSame(Saved))
            Load();
    }

    // A row already there is kept and told what changed, so an open Billing stays open with what is typed in it.
    public void Load()
    {
        read.Take(Saved);
        Fill(People, services.Team().People, p => p.Id, r => r.Id, p => new PersonEditRow(p, this), (r, p) => r.Update(p));
        Fill(Companies, services.Settings.Companies.Companies, c => c.Id, r => r.Id, c => new CompanyEditRow(c, this), (r, c) => r.Update(c));
    }

    private static void Fill<TRow, T>(ObservableCollection<TRow> rows, IReadOnlyList<T> now, Func<T, string> id, Func<TRow, string> rowId, Func<T, TRow> make, Action<TRow, T> update)
    {
        var list = new List<TRow>();
        foreach (var item in now)
        {
            if (rows.FirstOrDefault(r => rowId(r) == id(item) && !list.Contains(r)) is { } row)
                update(row, item);
            else
                row = make(item);
            list.Add(row);
        }
        if (list.SequenceEqual(rows))
            return;
        rows.Clear();
        foreach (var row in list)
            rows.Add(row);
    }

    // Taken off while this page is open: a new one with the same name gets an id of its own, so Undo brings back the
    // old one beside it rather than two sharing one id.
    private readonly HashSet<string> takenOff = new(StringComparer.Ordinal);

    [RelayCommand]
    private void AddPerson()
    {
        var name = NewPerson.Trim();
        if (name.Length == 0)
            return;
        var team = services.Team();
        var person = new Principal(WhoFor.FreeId(name, team.People.Select(p => p.Id).Concat(takenOff)), name, WhoFor.NextColour(team.People.Select(p => p.Colour)));
        services.Settings.Team = team with { People = [.. team.People, person] };
        NewPerson = "";
        Load();
    }

    [RelayCommand]
    private void AddCompany()
    {
        var name = NewCompany.Trim();
        if (name.Length == 0)
            return;
        var all = services.Settings.Companies.Companies;
        var company = new Company(WhoFor.FreeId(name, all.Select(c => c.Id).Concat(takenOff)), name, WhoFor.NextColour(all.Select(c => c.Colour)));
        services.Settings.Companies = new CompanySettings { Companies = [.. all, company] };
        NewCompany = "";
        Load();
    }

    /// <summary>Changes one person as they are stored now, so a colour picked on another page stays when the name changes.</summary>
    internal Principal? Change(string id, Func<Principal, Principal> change)
    {
        var team = services.Team();
        if (team.People.FirstOrDefault(p => p.Id == id) is not { } now)
            return null;
        var changed = change(now);
        if (changed != now)
        {
            services.Settings.Team = team with { People = [.. team.People.Select(p => p.Id == id ? changed : p)] };
            read.Take(Saved);
        }
        return changed;
    }

    /// <summary>Changes one company as it is stored now, so a change made in its billing keeps its name and colour.</summary>
    internal Company? Change(string id, Func<Company, Company> change)
    {
        var all = services.Settings.Companies.Companies;
        if (all.FirstOrDefault(c => c.Id == id) is not { } now)
            return null;
        var changed = change(now);
        if (changed != now)
        {
            services.Settings.Companies = new CompanySettings { Companies = [.. all.Select(c => c.Id == id ? changed : c)] };
            read.Take(Saved);
        }
        return changed;
    }

    // Taking someone off leaves their tasks as they are; they show as for nobody in particular until given to
    // someone else. Undo puts them back.
    internal void RemovePerson(string id)
    {
        var team = services.Team();
        var at = team.People.ToList().FindIndex(p => p.Id == id);
        if (at < 0)
            return;
        var person = team.People[at];
        services.Settings.Team = team with { People = [.. team.People.Where(p => p.Id != id)] };
        takenOff.Add(id);
        Load();
        services.OfferUndo($"Took {person.Name} off", () =>
        {
            var now = services.Team();
            services.Settings.Team = now with { People = [.. Webignite.Core.Layout.ListUndo.PutBack(now.People, person, at, p => p.Id)] };
            takenOff.Remove(id);
            Load();
        });
    }

    internal void RemoveCompany(string id)
    {
        var all = services.Settings.Companies.Companies;
        var at = all.ToList().FindIndex(c => c.Id == id);
        if (at < 0)
            return;
        var company = all[at];
        services.Settings.Companies = new CompanySettings { Companies = [.. all.Where(c => c.Id != id)] };
        takenOff.Add(id);
        Load();
        services.OfferUndo($"Took {company.Name} off", () =>
        {
            services.Settings.Companies = new CompanySettings { Companies = Webignite.Core.Layout.ListUndo.PutBack(services.Settings.Companies.Companies, company, at, c => c.Id) };
            takenOff.Remove(id);
            Load();
        });
    }
}

/// <summary>One person in Settings, Companies, People you work for: the name, colour and whether it is the family.</summary>
public sealed partial class PersonEditRow : ObservableObject
{
    private readonly SettingsPeopleViewModel owner;
    private Principal person;

    private bool loading;

    public PersonEditRow(Principal person, SettingsPeopleViewModel owner)
    {
        this.owner = owner;
        this.person = person;
        loading = true;
        Name = person.Name;
        Colour = person.Colour;
        Family = person.Family;
        loading = false;
    }

    internal string Id => person.Id;

    /// <summary>Shows what changed elsewhere; a box emptied to type a new name is left as it is.</summary>
    internal void Update(Principal now)
    {
        loading = true;
        if (now.Name != person.Name)
            Name = now.Name;
        Colour = now.Colour;
        Family = now.Family;
        person = now;
        loading = false;
    }

    public IReadOnlyList<string> Colours => owner.Colours;

    [ObservableProperty] public partial string Name { get; set; }
    [ObservableProperty] public partial string Colour { get; set; }
    [ObservableProperty] public partial bool Family { get; set; }

    partial void OnNameChanged(string value)
    {
        if (value.Trim() is { Length: > 0 } name)
            Keep(p => p with { Name = name });
    }

    partial void OnColourChanged(string value)
    {
        OnPropertyChanged(nameof(Code));
        Keep(p => p with { Colour = value });
    }

    /// <summary>The colour for the colour button: a category name from before is shown as the palette has it.</summary>
    public string? Code => Controls.ColourBrushes.HexOf(Colour);

    /// <summary>A colour from the shared list or the picker, kept as #RRGGBB.</summary>
    [RelayCommand]
    private void PickColour(string colour)
    {
        if (Webignite.Core.Layout.ColourLibrary.Hex(colour) is { } hex)
            Colour = hex;
    }

    partial void OnFamilyChanged(bool value) => Keep(p => p with { Family = value });

    // Only what was changed here, on the person as stored now.
    private void Keep(Func<Principal, Principal> change)
    {
        if (!loading)
            person = owner.Change(person.Id, change) ?? person;
    }

    [RelayCommand]
    private void Remove() => owner.RemovePerson(person.Id);
}

/// <summary>One company in Settings, Companies: its name and colour, and how it bills under Billing.</summary>
public sealed partial class CompanyEditRow : ObservableObject
{
    private readonly SettingsPeopleViewModel owner;
    private Company company;

    private bool loading;

    public CompanyEditRow(Company company, SettingsPeopleViewModel owner)
    {
        this.owner = owner;
        this.company = company;
        loading = true;
        Name = company.Name;
        Colour = company.Colour;
        loading = false;
    }

    internal string Id => company.Id;

    /// <summary>
    /// Shows what changed elsewhere. An open Billing is read again only when its part changed and nothing in it is
    /// typed half way.
    /// </summary>
    internal void Update(Company now)
    {
        loading = true;
        if (now.Name != company.Name)
            Name = now.Name;
        Colour = now.Colour;
        loading = false;
        var billing = now with { Name = company.Name, Colour = company.Colour } != company;
        company = now;
        if (billing && Billing is { IsHalfTyped: false })
            Billing = OpenBilling();
    }

    public IReadOnlyList<string> Colours => owner.Colours;

    public string BillingTip => owner.UsesXero
        ? "Its Xero organisation, currency, VAT, numbering, mailbox, accountant and folder"
        : "Its currency, VAT, numbering, mailbox, accountant and folder";

    [ObservableProperty] public partial string Name { get; set; }
    [ObservableProperty] public partial string Colour { get; set; }

    partial void OnNameChanged(string value)
    {
        if (value.Trim() is { Length: > 0 } name)
            Keep(c => c with { Name = name });
    }

    partial void OnColourChanged(string value)
    {
        OnPropertyChanged(nameof(Code));
        Keep(c => c with { Colour = value });
    }

    /// <summary>The colour for the colour button: a category name from before is shown as the palette has it.</summary>
    public string? Code => Controls.ColourBrushes.HexOf(Colour);

    /// <summary>A colour from the shared list or the picker, kept as #RRGGBB.</summary>
    [RelayCommand]
    private void PickColour(string colour)
    {
        if (Webignite.Core.Layout.ColourLibrary.Hex(colour) is { } hex)
            Colour = hex;
    }

    // Only what was changed here, on the company as stored now.
    private void Keep(Func<Company, Company> change)
    {
        if (!loading)
            company = owner.Change(company.Id, change) ?? company;
    }

    /// <summary>How it bills, made when Billing is opened.</summary>
    [ObservableProperty]
    public partial CompanyBillingEdit? Billing { get; private set; }

    public bool ShowsBilling => Billing is not null;

    partial void OnBillingChanged(CompanyBillingEdit? value) => OnPropertyChanged(nameof(ShowsBilling));

    [RelayCommand]
    private void ToggleBilling() => Billing = Billing is null ? OpenBilling() : null;

    private CompanyBillingEdit OpenBilling() =>
        new(company, owner.Services, change => company = owner.Change(company.Id, change) ?? company);

    [RelayCommand]
    private void Remove() => owner.RemoveCompany(company.Id);
}
