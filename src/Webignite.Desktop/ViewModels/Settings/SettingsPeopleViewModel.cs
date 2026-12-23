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

    public void Load()
    {
        read.Take(Saved);
        People.Clear();
        foreach (var person in services.Team().People)
            People.Add(new PersonEditRow(person, this));
        Companies.Clear();
        foreach (var company in services.Settings.Companies.Companies)
            Companies.Add(new CompanyEditRow(company, this));
    }

    [RelayCommand]
    private void AddPerson()
    {
        var name = NewPerson.Trim();
        if (name.Length == 0)
            return;
        var team = services.Team();
        var person = new Principal(WhoFor.FreeId(name, team.People.Select(p => p.Id)), name, WhoFor.NextColour(team.People.Select(p => p.Colour)));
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
        var company = new Company(WhoFor.FreeId(name, all.Select(c => c.Id)), name, WhoFor.NextColour(all.Select(c => c.Colour)));
        services.Settings.Companies = new CompanySettings { Companies = [.. all, company] };
        NewCompany = "";
        Load();
    }

    internal void Save(Principal person)
    {
        var team = services.Team();
        services.Settings.Team = team with { People = [.. team.People.Select(p => p.Id == person.Id ? person : p)] };
        read.Take(Saved);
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
    internal void Remove(Principal person)
    {
        var team = services.Team();
        services.Settings.Team = team with { People = [.. team.People.Where(p => p.Id != person.Id)] };
        Load();
        services.OfferUndo($"Took {person.Name} off", () =>
        {
            var now = services.Team();
            services.Settings.Team = now with { People = [.. now.People, person] };
            Load();
        });
    }

    internal void Remove(Company company)
    {
        var all = services.Settings.Companies.Companies;
        services.Settings.Companies = new CompanySettings { Companies = [.. all.Where(c => c.Id != company.Id)] };
        Load();
        services.OfferUndo($"Took {company.Name} off", () =>
        {
            services.Settings.Companies = new CompanySettings { Companies = [.. services.Settings.Companies.Companies, company] };
            Load();
        });
    }
}

/// <summary>One person in Settings, Companies, People you work for: the name, colour and whether it is the family.</summary>
public sealed partial class PersonEditRow : ObservableObject
{
    private readonly SettingsPeopleViewModel owner;
    private Principal person;

    private readonly bool loading;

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

    public IReadOnlyList<string> Colours => owner.Colours;

    [ObservableProperty] public partial string Name { get; set; }
    [ObservableProperty] public partial string Colour { get; set; }
    [ObservableProperty] public partial bool Family { get; set; }

    partial void OnNameChanged(string value)
    {
        if (!loading && value.Trim().Length > 0)
            Keep(person with { Name = value.Trim() });
    }

    partial void OnColourChanged(string value)
    {
        OnPropertyChanged(nameof(Code));
        Keep(person with { Colour = value });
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

    partial void OnFamilyChanged(bool value) => Keep(person with { Family = value });

    private void Keep(Principal changed)
    {
        if (loading)
            return;
        person = changed;
        owner.Save(changed);
    }

    [RelayCommand]
    private void Remove() => owner.Remove(person);
}

/// <summary>One company in Settings, Companies: its name and colour, and how it bills under Billing.</summary>
public sealed partial class CompanyEditRow : ObservableObject
{
    private readonly SettingsPeopleViewModel owner;
    private Company company;

    private readonly bool loading;

    public CompanyEditRow(Company company, SettingsPeopleViewModel owner)
    {
        this.owner = owner;
        this.company = company;
        loading = true;
        Name = company.Name;
        Colour = company.Colour;
        loading = false;
    }

    public IReadOnlyList<string> Colours => owner.Colours;

    public string BillingTip => owner.UsesXero
        ? "Its Xero organisation, currency, VAT, numbering, mailbox, accountant and folder"
        : "Its currency, VAT, numbering, mailbox, accountant and folder";

    [ObservableProperty] public partial string Name { get; set; }
    [ObservableProperty] public partial string Colour { get; set; }

    partial void OnNameChanged(string value)
    {
        if (!loading && value.Trim().Length > 0)
            Keep(company with { Name = value.Trim() });
    }

    partial void OnColourChanged(string value)
    {
        OnPropertyChanged(nameof(Code));
        Keep(company with { Colour = value });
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


    private void Keep(Company changed)
    {
        if (loading)
            return;
        company = owner.Change(company.Id, c => c with { Name = changed.Name, Colour = changed.Colour }) ?? changed;
    }

    /// <summary>How it bills, made when Billing is opened.</summary>
    [ObservableProperty]
    public partial CompanyBillingEdit? Billing { get; private set; }

    public bool ShowsBilling => Billing is not null;

    partial void OnBillingChanged(CompanyBillingEdit? value) => OnPropertyChanged(nameof(ShowsBilling));

    [RelayCommand]
    private void ToggleBilling() =>
        Billing = Billing is null ? new CompanyBillingEdit(company, owner.Services, change => company = owner.Change(company.Id, change) ?? company) : null;

    [RelayCommand]
    private void Remove() => owner.Remove(company);
}
