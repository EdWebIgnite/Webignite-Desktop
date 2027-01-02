using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Clients;
using Webignite.Core.Mail;

namespace Webignite.Desktop.ViewModels;

/// <summary>
/// The Contacts page: everyone, searchable and by group, and one person open for changing. Someone can be with a
/// client; on the client's page they can be its contact person or the one who gets quotes and invoices.
/// </summary>
public sealed partial class ContactsViewModel : ViewModelBase, IHasSpot, IRefreshable, IHoldsWork, ITabTitle, IHasPanes, IDisposable
{
    public const string AllGroups = "Everyone";

    private readonly AppServices services;
    private List<ContactRow> all = [];
    private Person? open;
    private bool wasSaved; // the person open was in Contacts when last shown or saved, so not a new one being typed in

    private bool IsGone => IsOpen && wasSaved && !IsSaved && !HasEdits();

    private void CloseGone()
    {
        open = null;
        IsOpen = false;
    }

    public ContactsViewModel(AppServices services)
    {
        this.services = services;
        Panels = new PanelsViewModel(services.Settings, "contacts", [("list", "People"), ("person", "Open person")]);
        services.Contacts.Changed += Refresh;
        services.Clients.PeopleChanged += Refresh;
        Refresh();
    }

    public PanelsViewModel Panels { get; }

    public string Spot => IsOpen ? open?.Id ?? "" : "";

    public bool ShowSpot(string spot)
    {
        if (spot.Length == 0)
            Close();
        else
            OpenPerson(spot);
        return Spot == spot;
    }

    public string? TabTitle => IsOpen ? (EditName.Length > 0 ? EditName : "New person") : null;

    /// <summary>Something typed and not saved yet; a person only being looked at doesn't count.</summary>
    public bool HoldsWork => HasEdits() || (IsOpen && !IsSaved);

    public ObservableCollection<ContactRow> Rows { get; } = [];
    public ObservableCollection<string> Groups { get; } = [];

    [ObservableProperty] public partial string Search { get; set; } = "";
    [ObservableProperty] public partial string Group { get; private set; } = AllGroups;
    [ObservableProperty] public partial string Headline { get; private set; } = "";

    public bool IsEmpty => all.Count == 0;
    public bool NoMatches => all.Count > 0 && Rows.Count == 0;

    partial void OnSearchChanged(string value) => Filter();

    /// <summary>The group picked in the list; the list is one-way, so only a real pick counts.</summary>
    public void PickGroup(string group)
    {
        Group = group;
        Filter();
    }

    public void Refresh()
    {
        var clients = services.Clients.List().ToDictionary(c => c.Id);
        var people = services.Contacts.List();
        all = [.. people.Select(p => new ContactRow(p, p.ClientId is { } id && clients.TryGetValue(id, out var c) ? c : null))];
        Groups.Clear();
        Groups.Add(AllGroups);
        foreach (var group in ContactRules.AllGroups(people))
            Groups.Add(group);
        if (!Groups.Contains(Group))
            Group = AllGroups;
        else
            OnPropertyChanged(nameof(Group)); // the list was rebuilt, so the drop-down needs its pick again
        ClientChoices = ClientPicker.Choices("No client", clients.Values.OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase));
        if (IsOpen)
            EditClient = ClientChoices.FirstOrDefault(c => c.Value?.Id == EditClient?.Value?.Id) ?? ClientChoices.FirstOrDefault();
        Headline = people.Count switch
        {
            0 => "",
            1 => "1 person",
            _ => $"{people.Count} people, {people.Count(p => p.ClientId is not null)} with clients",
        };
        OnPropertyChanged(nameof(IsEmpty));
        // The person open, changed elsewhere (by Claude or ChatGPT, or a client page) while only being looked at, shows the change.
        if (IsOpen && IsSaved && !HasEdits() && open is not null && services.Contacts.Get(open.Id) is { } fresh && fresh.Changed != open.Changed)
            Show(fresh);
        else if (IsGone)
            CloseGone();
        Filter();
        SuggestFromMail();
    }

    private void Filter()
    {
        Rows.Clear();
        foreach (var row in all.Where(r => (Group == AllGroups || r.Person.Groups.Contains(Group, StringComparer.CurrentCultureIgnoreCase))
                     && ContactRules.Matches(r.Person, Search, r.Client?.Name)))
        {
            row.IsOpen = row.Person.Id == open?.Id;
            Rows.Add(row);
        }
        OnPropertyChanged(nameof(NoMatches));
    }

    // The person open on the right, as fields to change.

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsClosed), nameof(TabTitle), nameof(HoldsWork))]
    public partial bool IsOpen { get; private set; }

    public bool IsClosed => !IsOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TabTitle))]
    public partial string EditName { get; set; } = "";

    [ObservableProperty] public partial string EditRole { get; set; } = "";
    [ObservableProperty] public partial string EditCompany { get; set; } = "";
    [ObservableProperty] public partial string EditGroups { get; set; } = "";
    [ObservableProperty] public partial string EditNotes { get; set; } = "";

    /// <summary>Their time zone, so meetings show their time and one at 3am for them is flagged.</summary>
    [ObservableProperty] public partial Choice<string?>? EditTimeZone { get; set; }

    [ObservableProperty] public partial IReadOnlyList<Choice<string?>> TimeZoneChoices { get; private set; } = [];

    private static Choice<string?> ZoneChoice(string zone) =>
        new($"{Webignite.Core.Calendar.TimeZones.Label(zone)} ({zone})", zone);
    [ObservableProperty] public partial Choice<Client?>? EditClient { get; private set; }

    /// <summary>The client picked in the list; the list is one-way, so only a real pick counts.</summary>
    public void PickClient(Choice<Client?> choice) => EditClient = choice;
    [ObservableProperty] public partial IReadOnlyList<Choice<Client?>> ClientChoices { get; private set; } = [];
    [ObservableProperty] public partial string Message { get; private set; } = "";

    public ObservableCollection<WayRow> Emails { get; } = [];
    public ObservableCollection<WayRow> Phones { get; } = [];
    public ObservableCollection<string> Problems { get; } = [];
    public bool HasProblems => Problems.Count > 0;
    public bool IsSaved => open is not null && services.Contacts.Get(open.Id) is not null;
    public bool HasEmail => open?.Email is not null;
    public bool HasPhone => open?.Phone is not null;
    public bool HasClient => open?.ClientId is { } id && services.Clients.Get(id) is not null;

    /// <summary>Set by the page: copies text.</summary>
    public Func<string, Task>? CopyText { get; set; }

    [RelayCommand]
    private void Open(ContactRow row)
    {
        if (!Keep())
            return;
        Show(row.Person);
    }

    /// <summary>Opens a person by id, e.g. from a client's page or Ctrl+K.</summary>
    public void OpenPerson(string id)
    {
        if (services.Contacts.Get(id) is { } person && Keep())
            Show(person);
    }

    /// <summary>A new person, with a client already picked when started from a client's page.</summary>
    [RelayCommand]
    public void New(string? clientId = null)
    {
        if (!Keep())
            return;
        var client = clientId is null ? null : services.Clients.Get(clientId);
        Show(new Person { Id = Person.NewId(), Name = "", ClientId = clientId, Company = client?.Name });
    }

    private void Show(Person person)
    {
        open = person;
        EditName = person.Name;
        EditRole = person.Role ?? "";
        EditCompany = person.Company ?? "";
        EditGroups = string.Join(", ", person.Groups);
        EditNotes = person.Notes ?? "";
        TimeZoneChoices = [new("Not known", null), .. Webignite.Core.Calendar.TimeZones.Common.Append(person.TimeZone ?? "").Where(z => z.Length > 0).Distinct().Select(ZoneChoice)];
        EditTimeZone = TimeZoneChoices.FirstOrDefault(c => c.Value == person.TimeZone) ?? TimeZoneChoices[0];
        EditClient = ClientChoices.FirstOrDefault(c => c.Value?.Id == person.ClientId) ?? ClientChoices.FirstOrDefault();
        ShowNotes(person);
        // Someone new gets an empty email and number to type into; someone saved without one just gets the link to add it.
        var isNew = services.Contacts.Get(person.Id) is null;
        wasSaved = !isNew;
        Emails.Clear();
        foreach (var email in person.Emails)
            Emails.Add(new WayRow(email.Label, email.Value, this, isEmail: true));
        if (Emails.Count == 0 && isNew)
            Emails.Add(new WayRow("Work", "", this, isEmail: true));
        Phones.Clear();
        foreach (var phone in person.Phones)
            Phones.Add(new WayRow(phone.Label, phone.Value, this, isEmail: false));
        if (Phones.Count == 0 && isNew)
            Phones.Add(new WayRow("Mobile", "", this, isEmail: false));
        OnPropertyChanged(nameof(AddEmailText));
        OnPropertyChanged(nameof(AddPhoneText));
        Problems.Clear();
        OnPropertyChanged(nameof(HasProblems));
        Message = "";
        IsOpen = true;
        Changed();
        LoadActivity(person);
        foreach (var row in all)
            row.IsOpen = row.Person.Id == person.Id;
        if (!Panels["person"].IsShown)
            Panels["person"].IsShown = true;
    }

    private void Changed()
    {
        OnPropertyChanged(nameof(IsSaved));
        OnPropertyChanged(nameof(HasEmail));
        OnPropertyChanged(nameof(HasPhone));
        OnPropertyChanged(nameof(HasClient));
    }

    // The person as typed on screen, over the copy that was shown.
    private Person AsTyped() => WithNotes(open!) with
    {
        Name = EditName,
        Role = EditRole,
        Company = EditCompany,
        Notes = EditNotes,
        Groups = [EditGroups],
        TimeZone = EditTimeZone?.Value,
        ClientId = EditClient?.Value?.Id,
        Emails = [.. Emails.Select(e => new ContactWay(e.Label, e.Value))],
        Phones = [.. Phones.Select(p => new ContactWay(p.Label, p.Value))],
    };

    /// <summary>
    /// What to save: only the fields typed over, applied to the person as stored now, so a change made meanwhile
    /// (by Claude or ChatGPT, or a client page) isn't undone. A new person is saved as typed.
    /// </summary>
    private Person Typed()
    {
        var shown = open!;
        var edited = ContactRules.Tidy(AsTyped());
        if (services.Contacts.Get(shown.Id) is not { } current)
            return edited;
        var before = ContactRules.Tidy(shown);
        T Pick<T>(Func<Person, T> field) => EqualityComparer<T>.Default.Equals(field(edited), field(before)) ? field(current) : field(edited);
        IReadOnlyList<T> PickList<T>(Func<Person, IReadOnlyList<T>> field) => field(edited).SequenceEqual(field(before)) ? field(current) : field(edited);
        return current with
        {
            Name = Pick(p => p.Name),
            Role = Pick(p => p.Role),
            Company = Pick(p => p.Company),
            Notes = Pick(p => p.Notes),
            ClientId = Pick(p => p.ClientId),
            Groups = PickList(p => p.Groups),
            TimeZone = Pick(p => p.TimeZone),
            Emails = PickList(p => p.Emails),
            Phones = PickList(p => p.Phones),
            Preferences = PickList(p => p.Preferences),
            Assistant = Pick(p => p.Assistant),
            Birthday = Pick(p => p.Birthday),
            KeepInTouchMonths = Pick(p => p.KeepInTouchMonths),
        };
    }

    /// <summary>Whether anything on screen differs from the person as they were shown.</summary>
    private bool HasEdits()
    {
        if (!IsOpen || open is null)
            return false;
        var (edited, before) = (ContactRules.Tidy(AsTyped()), ContactRules.Tidy(open));
        return edited.Name != before.Name || edited.Role != before.Role || edited.Company != before.Company || edited.Notes != before.Notes
            || edited.ClientId != before.ClientId || !edited.Groups.SequenceEqual(before.Groups) || edited.TimeZone != before.TimeZone
            || !edited.Emails.SequenceEqual(before.Emails) || !edited.Phones.SequenceEqual(before.Phones)
            || NotesDiffer(edited, before) || TypedBirthday().Problem is not null;
    }

    [RelayCommand]
    private void Save() => TrySave(quietly: false);

    /// <summary>Saves what's typed before something else opens or the app closes. False when it needs fixing first.</summary>
    public bool Keep()
    {
        if (!IsOpen || open is null)
            return true;
        // A new person with nothing typed is simply dropped.
        if (!IsSaved && string.IsNullOrWhiteSpace(EditName) && Emails.All(e => e.Value.Trim().Length == 0) && Phones.All(p => p.Value.Trim().Length == 0))
            return true;
        // Deleted elsewhere while only being looked at: saving would bring them back, here and on the other PC.
        if (IsGone)
        {
            CloseGone();
            return true;
        }
        // Someone only looked at isn't saved again, so nothing stored meanwhile is touched.
        if (IsSaved && !HasEdits())
            return true;
        return TrySave(quietly: true);
    }

    private bool TrySave(bool quietly)
    {
        if (open is null)
            return true;
        if (TypedBirthday().Problem is { } wrong)
        {
            Problems.Clear();
            Problems.Add(wrong);
            OnPropertyChanged(nameof(HasProblems));
            return false;
        }
        var (saved, problems) = services.Contacts.Save(Typed());
        Problems.Clear();
        foreach (var problem in problems)
            Problems.Add(problem);
        OnPropertyChanged(nameof(HasProblems));
        if (saved is null)
            return false;
        open = saved;
        wasSaved = true;
        if (!quietly)
        {
            Message = "Saved.";
            // An email or number left empty goes once it's saved; the link adds one again.
            foreach (var empty in Emails.Concat(Phones).Where(w => w.Value.Trim().Length == 0).ToList())
                RemoveWay(empty);
        }
        Changed();
        return true;
    }

    [RelayCommand]
    private void Close()
    {
        if (!Keep())
            return;
        open = null;
        IsOpen = false;
        foreach (var row in all)
            row.IsOpen = false;
    }

    [RelayCommand]
    private void Delete()
    {
        if (open is null)
            return;
        var gone = services.Contacts.Delete(open.Id);
        open = null;
        IsOpen = false;
        if (gone is not null)
            services.OfferUndo($"Deleted {gone.Contact.Name}", () => services.Contacts.Restore(gone));
    }

    /// <summary>A person's right-click menu in the list: open them, mail them, their client, copy how to reach them, Remove.</summary>
    public IReadOnlyList<MenuLine> RowMenu(ContactRow row)
    {
        var person = row.Person;
        var lines = new List<MenuLine> { new("Open", () => Open(row)) { Shortcut = "Enter", Main = true } };
        if (person.Email is { } email)
            lines.Add(new("Write a mail", () => services.Go.WriteMail([new MailPerson(person.Name, email)])) { Main = true });
        if (row.Client is { } client)
            lines.Add(new($"Open {client.Name}", () => services.Go.Client(client)) { Main = true });
        lines.Add(new("Find a time", () => services.Go.FindTime(new FindTimeStart { Others = [new MailPerson(person.Name, person.Email ?? "")] }))
            { Tip = "Times you're free, to offer them by mail" });
        lines.Add(MenuLine.Separator);
        if (person.Email is { } address)
            lines.Add(new("Copy email address", () => CopyText?.Invoke(address).Forget("Copying an address")));
        if (person.Phone is { } phone)
            lines.Add(new("Copy phone number", () => CopyText?.Invoke(phone).Forget("Copying a number")));
        lines.Add(MenuLine.Separator);
        lines.Add(new("Remove", () => Remove(row)) { Tip = "Takes them out of Contacts. A note lets you put them back.", Main = true });
        return lines;
    }

    private void Remove(ContactRow row)
    {
        if (open?.Id == row.Person.Id)
        {
            Delete();
            return;
        }
        if (services.Contacts.Delete(row.Person.Id) is { } gone)
            services.OfferUndo($"Removed {gone.Contact.Name}", () => services.Contacts.Restore(gone));
    }

    public string AddEmailText =>Emails.Count == 0 ? "+ Add an email" : "+ Another email";

    public string AddPhoneText => Phones.Count == 0 ? "+ Add a number" : "+ Another number";

    [RelayCommand]
    private void AddEmail()
    {
        Emails.Add(new WayRow(Emails.Count == 0 ? "Work" : "Other", "", this, isEmail: true));
        OnPropertyChanged(nameof(AddEmailText));
    }

    [RelayCommand]
    private void AddPhone()
    {
        Phones.Add(new WayRow(Phones.Count == 0 ? "Mobile" : "Work", "", this, isEmail: false));
        OnPropertyChanged(nameof(AddPhoneText));
    }

    internal void RemoveWay(WayRow row)
    {
        if (!Emails.Remove(row))
            Phones.Remove(row);
        OnPropertyChanged(nameof(AddEmailText));
        OnPropertyChanged(nameof(AddPhoneText));
    }

    [RelayCommand]
    private void WriteMail()
    {
        if (TrySave(quietly: true) && open?.Email is { } email)
            services.Go.WriteMail([new MailPerson(open.Name, email)]);
    }

    [RelayCommand]
    private void OpenClient()
    {
        if (TrySave(quietly: true) && open?.ClientId is { } id && services.Clients.Get(id) is { } client)
            services.Go.Client(client);
    }

    [RelayCommand]
    private async Task CopyPhone()
    {
        if (open?.Phone is { } phone && CopyText is { } copy)
        {
            await copy(phone);
            Message = $"Copied {phone}.";
        }
    }

    [RelayCommand]
    private async Task CopyEmail()
    {
        if (open?.Email is { } email && CopyText is { } copy)
        {
            await copy(email);
            Message = $"Copied {email}.";
        }
    }

    public void Dispose()
    {
        services.Contacts.Changed -= Refresh;
        services.Clients.PeopleChanged -= Refresh;
    }
}

/// <summary>A person in the list: name, what they do and where, and how to reach them.</summary>
public sealed partial class ContactRow(Person person, Client? client) : ObservableObject
{
    public Person Person { get; } = person;
    public Client? Client { get; } = client;
    public string Name => Person.Name;
    public string About => string.Join(" · ", new[] { Person.Role, Client?.Name ?? Person.Company }.Where(t => !string.IsNullOrWhiteSpace(t)));
    public string Reach => string.Join(" · ", new[] { Person.Email, Person.Phone }.Where(t => !string.IsNullOrWhiteSpace(t)));
    public bool HasAbout => About.Length > 0;

    /// <summary>The one line under the name in the list: who they are, or else how to reach them.</summary>
    public string Line => HasAbout ? About : Reach;
    public bool HasEmail => Person.Email is not null;

    [ObservableProperty] public partial bool IsOpen { get; set; }
}

/// <summary>An email address or phone number being typed, with what it's for.</summary>
public sealed partial class WayRow(string label, string value, ContactsViewModel page, bool isEmail) : ObservableObject
{
    [ObservableProperty] public partial string Label { get; set; } = label;
    [ObservableProperty] public partial string Value { get; set; } = value;

    public IReadOnlyList<string> Labels { get; } = isEmail ? ContactRules.EmailLabels : ContactRules.PhoneLabels;
    public string Placeholder { get; } = isEmail ? "name@company.co.za" : "082 555 0100";

    [RelayCommand]
    private void Remove() => page.RemoveWay(this);
}
