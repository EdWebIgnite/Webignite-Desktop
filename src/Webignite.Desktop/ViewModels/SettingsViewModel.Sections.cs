using CommunityToolkit.Mvvm.ComponentModel;

namespace Webignite.Desktop.ViewModels;

/// <summary>The side menu on the Settings page: one section showing at a time.</summary>
public partial class SettingsViewModel
{
    public sealed record Section(string Key, string Title);

    /// <summary>
    /// The sections in the order the side menu lists them: who you are and work for first, then the day-to-day work
    /// (mail, documents, diaries, files, notes, the screen tools), then how the app behaves and looks, what it
    /// connects to, and last the safety nets.
    /// </summary>
    public static IReadOnlyList<Section> Sections { get; } =
    [
        new("organisation", "Your organisation"),
        new("people", "People and companies"),
        new("mail", "Mail"),
        new("emails", "Email wording"),
        new("documents", "Quotes and invoices"),
        new("shops", "Shops"),
        new("diaries", "Diaries and hours"),
        new("files", "Files"),
        new("notes", "Notes"),
        new("screenshots", "Screenshots and screen tools"),
        new("reminders", "Reminders and sweeps"),
        new("shortcuts", "Shortcuts"),
        new("features", "Features"),
        new("look", "Look and feel"),
        new("colours", "Colours"),
        new("xero", "Xero"),
        new("clickup", "ClickUp"),
        new("assistants", "Claude and ChatGPT"),
        new("account", "Account and sync"),
        new("backups", "Backups"),
        new("demo", "Demo data"),
        new("help", "Help and what's new"),
    ];

    /// <summary>The sections that belong to the personal assistant tools: listed only while they're switched on.</summary>
    public static IReadOnlyList<string> PaSections { get; } = ["clickup", "demo"];

    /// <summary>The side menu as it shows now: the personal assistant tools' sections only while they're switched on.</summary>
    public IReadOnlyList<Section> ShownSections => [.. Sections.Where(s => services.Settings.PaTools || !PaSections.Contains(s.Key))];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowXero), nameof(ShowBackups), nameof(ShowFeatures), nameof(ShowLook), nameof(ShowMail), nameof(ShowFiles), nameof(ShowScreenshots), nameof(ShowNotes), nameof(ShowShortcuts), nameof(ShowReminders), nameof(ShowPaReminders), nameof(ShowOrganisation), nameof(ShowServerSpace), nameof(ShowAccount),
        nameof(ShowAssistants), nameof(ShowEmails), nameof(ShowDocuments), nameof(ShowDemo), nameof(ShowHelp), nameof(ShowDiaries), nameof(ShowPaDiaries), nameof(ShowBusinessDiaries), nameof(DiariesSummary), nameof(ShowPeople), nameof(ShowClickUp))]
    public partial Section Current { get; set; } = Sections[0];

    /// <summary>Opens a section by its key, e.g. from a "Connect Xero in Settings first" note.</summary>
    public void Open(string key) => Current = Sections.FirstOrDefault(s => s.Key == key) ?? Sections[0];

    public bool ShowXero => Current.Key == "xero";
    public bool ShowClickUp => Current.Key == "clickup";

    /// <summary>ClickUp both ways, made the first time its section shows.</summary>
    public SettingsClickUpViewModel ClickUp => field ??= new SettingsClickUpViewModel(services);

    /// <summary>Settings, Mail, Sorting groups: Webignite's own and the person's own.</summary>
    public SettingsTriageViewModel Triage => field ??= new SettingsTriageViewModel(services);

    /// <summary>Settings, Mail, When money mail arrives: supplier invoices, statements and receipts to their folders.</summary>
    public SettingsMoneySortViewModel MoneySort => field ??= new SettingsMoneySortViewModel(services);
    public bool ShowBackups => Current.Key == "backups";
    public bool ShowLook => Current.Key == "look";
    public bool ShowFeatures => Current.Key == "features";

    /// <summary>Settings, Features: the switches the whole workspace shares, made the first time its section shows.</summary>
    public SettingsFeaturesViewModel Features => field ??= new SettingsFeaturesViewModel(services);
    public bool ShowMail => Current.Key == "mail";
    public bool ShowFiles => Current.Key == "files";
    public bool ShowScreenshots => Current.Key == "screenshots";
    public bool ShowNotes => Current.Key == "notes";
    public bool ShowShortcuts => Current.Key == "shortcuts";
    public bool ShowReminders => Current.Key == "reminders";

    /// <summary>The Friday reconcile and the month-end under Reminders and sweeps: personal assistant tools, so only while those are on.</summary>
    public bool ShowPaReminders => ShowReminders && services.Settings.PaTools;

    /// <summary>The morning sweep's card under Reminders and sweeps, made the first time its section shows.</summary>
    public SettingsMorningSweepViewModel MorningSweep => field ??= new SettingsMorningSweepViewModel(services);

    /// <summary>The Friday reconcile's card under Reminders and sweeps, made the first time its section shows.</summary>
    public SettingsFridayReconcileViewModel FridayReconcile => field ??= new SettingsFridayReconcileViewModel(services);

    /// <summary>The month-end's card under Reminders and sweeps, made the first time its section shows.</summary>
    public SettingsMonthEndViewModel MonthEnd => field ??= new SettingsMonthEndViewModel(services, () => Open("people"));

    /// <summary>Whether tasks and events with a time are announced a little before.</summary>
    public bool RemindersOn
    {
        get => services.Settings.Reminders.On;
        set
        {
            services.Settings.Reminders = services.Settings.Reminders with { On = value };
            OnPropertyChanged();
        }
    }

    public sealed record LeadChoice(int Minutes, string Label)
    {
        public override string ToString() => Label;
    }

    public static IReadOnlyList<LeadChoice> ReminderLeads { get; } =
        [.. Webignite.Core.Calendar.Reminders.Leads.Select(m => new LeadChoice(m, Webignite.Core.Calendar.Reminders.LeadLabel(m)))];

    /// <summary>How long before the time a reminder shows.</summary>
    public LeadChoice ReminderLead
    {
        get => ReminderLeads.FirstOrDefault(l => l.Minutes == services.Settings.Reminders.MinutesBefore) ?? ReminderLeads[2];
        set
        {
            if (value is null)
                return;
            services.Settings.Reminders = services.Settings.Reminders with { MinutesBefore = value.Minutes };
            OnPropertyChanged();
        }
    }

    /// <summary>Whether reminders and the notes that matter while away also show as Windows notifications when Webignite is behind other windows.</summary>
    public bool WindowsNotes
    {
        get => services.Settings.Reminders.Windows;
        set
        {
            services.Settings.Reminders = services.Settings.Reminders with { Windows = value };
            OnPropertyChanged();
        }
    }

    /// <summary>Shows a notification now, the way a reminder would, so the person can see what to expect.</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void TryNotification()
    {
        const string title = "This is a reminder", text = "This is how a reminder from Ignis looks.";
        services.ShowNote?.Invoke(title, text, null);
        if (WindowsNotes)
            services.ShowWindowsNote?.Invoke(title, text, null);
    }

    /// <summary>Whether the sweep runs at the times chosen and tells what needs doing.</summary>
    public bool SweepOn
    {
        get => services.Settings.Sweep.On;
        set
        {
            services.Settings.Sweep = services.Settings.Sweep with { On = value };
            OnPropertyChanged();
            OnPropertyChanged(nameof(SweepNext));
        }
    }

    /// <summary>Whether it keeps quiet outside the working day (Diaries and hours).</summary>
    public bool SweepQuiet
    {
        get => services.Settings.Sweep.QuietOutsideHours;
        set
        {
            services.Settings.Sweep = services.Settings.Sweep with { QuietOutsideHours = value };
            OnPropertyChanged();
        }
    }

    /// <summary>The sweep's times as typed, "07:00, 12:00, 16:00". Saved when they can all be read.</summary>
    public string SweepTimes
    {
        get => field ??= Webignite.Core.Alerts.Sweeps.ShowTimes(services.Settings.Sweep.Times);
        set
        {
            field = value;
            if (Webignite.Core.Alerts.Sweeps.ReadTimes(value) is { Count: > 0 } times)
            {
                services.Settings.Sweep = services.Settings.Sweep with { Times = times };
                SweepMessage = "";
            }
            else
                SweepMessage = "Type times such as 07:00, 12:00, 16:00.";
            OnPropertyChanged();
            OnPropertyChanged(nameof(SweepNext));
        }
    }

    /// <summary>"Next sweep at 16:00", or why there is none.</summary>
    public string SweepNext => Webignite.Core.Alerts.Sweeps.Next(services.Settings.Sweep, DateTimeOffset.Now) is { } next
        ? $"Next sweep {(next.Date == DateTime.Today ? "at" : "tomorrow at")} {next:HH:mm}."
        : "The sweep is off.";

    [ObservableProperty] public partial string SweepMessage { get; set; } = "";

    /// <summary>Sweeps now and tells what it finds, even outside the working day.</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void SweepNow()
    {
        var found = services.Sweep.Run(DateTimeOffset.Now, sweeping: true, tellEvenIfQuiet: true);
        SweepMessage = found.Count == 0 ? "Swept: nothing needs doing." : $"Swept: {Webignite.Core.Wording.Count(found.Count, "thing", "things")} to see to, on Overview.";
    }

    /// <summary>Every keyboard shortcut with a search box, as F1 shows it. Filled only while its section is open.</summary>
    public ShortcutsPart Shortcuts => field ??= new ShortcutsPart(
        () => MainViewModel.AllShortcuts(services.Settings.Screenshots, services.Settings.Notes.QuickShortcut));

    // The sections looked at, for the back arrow: back goes to the one before, and on back from there.
    private readonly Webignite.Core.Layout.BackTrail<string> trail = new();
    private bool goingBack;

    partial void OnCurrentChanging(Section oldValue, Section newValue)
    {
        if (!goingBack)
            trail.Moved(oldValue.Key, newValue.Key);
    }

    public bool CanGoBack => trail.CanGoBack;

    public void GoBack()
    {
        if (!trail.TryBack(out var key))
            return;
        goingBack = true;
        try
        {
            Open(key);
        }
        finally
        {
            goingBack = false;
        }
    }

    partial void OnCurrentChanged(Section value)
    {
        OnPropertyChanged(nameof(CanGoBack));
        if (value.Key == "xero")
            LoadXeroLeftOut();
        OnPropertyChanged(nameof(ShowXeroLeftOut));
        if (value.Key == "shortcuts")
            Shortcuts.Open();
        else
            Shortcuts.Close();
    }

    /// <summary>From the Shortcuts section: to where the keys that work from any program are picked.</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void OpenSection(string key) => Open(key);
    public bool ShowOrganisation => Current.Key == "organisation";

    /// <summary>The space on the sync server, under Your organisation, for the workspace's owner only.</summary>
    public bool ShowServerSpace => ShowOrganisation && Account.IsSignedIn && Account.IsWorkspaceOwner;
    public bool ShowAccount => Current.Key == "account";
    public bool ShowAssistants => Current.Key == "assistants";
    public bool ShowEmails => Current.Key == "emails";
    public bool ShowDocuments => Current.Key == "documents";
    public bool ShowDemo => Current.Key == "demo";
    public bool ShowDiaries => Current.Key == "diaries";

    /// <summary>The assistant's diaries (who you work for, a family diary, two time zones) with the PA tools on; a plain editor without.</summary>
    public bool ShowPaDiaries => ShowDiaries && services.Settings.PaTools;
    public bool ShowBusinessDiaries => ShowDiaries && !services.Settings.PaTools;

    /// <summary>Your name, diaries, time zone and hours, with the personal assistant tools off. Made the first time it shows.</summary>
    public SettingsDiariesViewModel DiarySetup => field ??= new SettingsDiariesViewModel(services, () =>
    {
        OnPropertyChanged(nameof(DiariesSummary));
        if (google is not null)
            google.DiariesChanged();
    });
    public bool ShowPeople => Current.Key == "people";

    /// <summary>"Sam, Alex and Family. Your hours today: 11:00 to 15:00 UK (13:00 to 17:00 SAST)."</summary>
    public string DiariesSummary
    {
        get
        {
            var diaries = services.Settings.Diaries;
            var names = diaries.Calendars.Select(c => c.Name).ToList();
            var who = names.Count switch
            {
                0 => "No diaries yet.",
                1 => names[0] + ".",
                _ => string.Join(", ", names.Take(names.Count - 1)) + " and " + names[^1] + ".",
            };
            return $"You are {services.Me().Name}. Diaries: {who} Your hours: {Webignite.Core.Calendar.Diaries.WorkingHours(DateOnly.FromDateTime(DateTime.Today), diaries)}.";
        }
    }

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void ChangeDiaries()
    {
        // The welcome card asks who you work for: one of the personal assistant tools.
        if (services.Settings.PaTools)
            services.ChangeDiarySetup?.Invoke();
    }

    /// <summary>Google Calendar for the diaries, made the first time Diaries and hours shows it.</summary>
    public SettingsGoogleViewModel Google => google ??= new SettingsGoogleViewModel(services);
    private SettingsGoogleViewModel? google;
    public bool ShowHelp => Current.Key == "help";

    /// <summary>The newest What's new note, to read again.</summary>
    public Webignite.Core.WhatsNewNote WhatsNewNote => Webignite.Core.WhatsNew.Newest;
}
