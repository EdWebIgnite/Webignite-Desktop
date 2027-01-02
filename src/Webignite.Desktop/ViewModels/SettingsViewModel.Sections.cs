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
        new("people", "Companies"),
        new("mail", "Mail"),
        new("emails", "Email wording"),
        new("documents", "Quotes and invoices"),
        new("shops", "Shops"),
        new("diaries", "Diaries and hours"),
        new("files", "Files"),
        new("notes", "Notes"),
        .. Here.HasScreenTools ? [new("screenshots", "Screenshots and screen tools")] : Array.Empty<Section>(),
        new("reminders", "Reminders and sweeps"),
        new("shortcuts", "Shortcuts"),
        new("features", "Features"),
        new("look", "Look and feel"),
        new("colours", "Colours"),
        new("xero", "Xero"),
        new("assistants", "Claude and ChatGPT"),
        new("account", "Account and sync"),
        new("backups", "Backups"),
        new("help", "Help and what's new"),
    ];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowXero), nameof(ShowBackups), nameof(ShowFeatures), nameof(ShowLook), nameof(ShowMail), nameof(ShowFiles), nameof(ShowPictureDefault), nameof(ShowScreenshots), nameof(ShowNotes), nameof(ShowSnippetsHere), nameof(ShowShortcuts), nameof(ShowReminders), nameof(ShowPaReminders), nameof(ShowOrganisation), nameof(ShowServerSpace), nameof(ShowAccount),
        nameof(ShowAssistants), nameof(ShowEmails), nameof(ShowDocuments), nameof(ShowHelp), nameof(ShowMacVersions), nameof(ShowDiaries), nameof(ShowPeople), nameof(ShowPaPeople))]
    public partial Section Current { get; set; } = Sections[0];

    /// <summary>Opens a section by its key, e.g. from a "Connect Xero in Settings first" note.</summary>
    public void Open(string key) => Current = Sections.FirstOrDefault(s => s.Key == key) ?? Sections[0];

    /// <summary>Settings, Quotes and invoices, How they look: opens the design tool.</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void OpenDesign() => services.Go.Tool(ToolKind.Design);

    public bool ShowXero => Current.Key == "xero";
    /// <summary>Settings, Mail, Sorting groups: Webignite's own and the person's own.</summary>
    public SettingsTriageViewModel Triage => triage ??= new SettingsTriageViewModel(services);
    private SettingsTriageViewModel? triage;

    /// <summary>Settings, Mail, When money mail arrives: supplier invoices, statements and receipts to their folders.</summary>
    public SettingsMoneySortViewModel MoneySort => moneySort ??= new SettingsMoneySortViewModel(services);
    private SettingsMoneySortViewModel? moneySort;
    public bool ShowBackups => Current.Key == "backups";
    public bool ShowLook => Current.Key == "look";
    public bool ShowFeatures => Current.Key == "features";

    /// <summary>Settings, Features: the switches the whole workspace shares, made the first time its section shows.</summary>
    public SettingsFeaturesViewModel Features => field ??= new SettingsFeaturesViewModel(services);
    public bool ShowMail => Current.Key == "mail";
    public bool ShowFiles => Current.Key == "files";

    /// <summary>Offering Ignis for pictures is a Windows setting. On a Mac, Finder's Open With has it by itself.</summary>
    public bool ShowPictureDefault => ShowFiles && !Here.IsMac;
    public bool ShowScreenshots => Current.Key == "screenshots";
    public bool ShowNotes => Current.Key == "notes";
    /// <summary>On a Mac the snippets' shortcut is picked here, as its place on Windows is with the screen tools.</summary>
    public bool ShowSnippetsHere => ShowNotes && !Here.HasScreenTools;
    public static bool HasScreenTools => Here.HasScreenTools;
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

    public string Spot => Current.Key;

    public bool ShowSpot(string spot)
    {
        Open(spot);
        return Current.Key == spot;
    }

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
        // Read again as its section opens, as another section or page may have changed it.
        switch (value.Key)
        {
            case "organisation":
                Account.LoadTeam();
                break;
            case "people":
                People.Refresh();
                break;
            case "diaries":
                diarySetup?.Refresh();
                Google.ListCalendarsOnce();
                break;
            case "files":
                FileTags.Refresh();
                break;
            case "mail":
                Spelling.LoadSpelling();
                break;
            case "emails":
                MailBrand.Refresh();
                break;
        }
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
    public bool ShowDiaries => Current.Key == "diaries";

    /// <summary>Your name, diaries, time zone and hours. Made the first time it shows.</summary>
    public SettingsDiariesViewModel DiarySetup => diarySetup ??= new SettingsDiariesViewModel(services, () =>
    {
        Account.LoadTeam(); // your name is under Your organisation too
        if (google is not null)
            google.DiariesChanged();
    });
    private SettingsDiariesViewModel? diarySetup;
    public bool ShowPeople => Current.Key == "people";

    /// <summary>The people you work for, under Companies: one of the personal assistant tools.</summary>
    public bool ShowPaPeople => ShowPeople && services.Settings.PaTools;

    /// <summary>Google Calendar for the diaries, made the first time Diaries and hours shows it.</summary>
    public SettingsGoogleViewModel Google => google ??= new SettingsGoogleViewModel(services);
    private SettingsGoogleViewModel? google;
    public bool ShowHelp => Current.Key == "help";

    /// <summary>Only a Mac has versions that go to a few first; Windows gets each one as it is made.</summary>
    public bool ShowMacVersions => ShowHelp && Here.IsMac;

    public bool EarlyMacVersions
    {
        get => services.Settings.EarlyMacVersions;
        set
        {
            services.Settings.EarlyMacVersions = value;
            OnPropertyChanged();
        }
    }

    /// <summary>The newest What's new note, to read again.</summary>
    public Webignite.Core.WhatsNewNote WhatsNewNote => Webignite.Core.WhatsNew.Newest;
}
