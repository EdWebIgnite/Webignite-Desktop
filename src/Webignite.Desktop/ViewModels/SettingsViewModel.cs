using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Backups;
using Webignite.Core.Documents;
using Webignite.Core.Mail;
using Webignite.Data;
using Webignite.Xero.Auth;

namespace Webignite.Desktop.ViewModels;

public partial class SettingsViewModel : ViewModelBase, IHasSpot, IRefreshable, IHoldsWork, IDisposable, IGoesBack
{
    /// <summary>Settings stays once opened: it is small and may hold something half typed.</summary>
    public bool HoldsWork => true;

    // Only what was typed and not saved, or a sign-in being waited for, keeps it open.
    public bool ReadyToClose() => Unsaved() is null && !IsConnecting;

    private readonly AppServices services;

    // Each part of Settings that stands on its own has its own view model; the page binds to them by name.
    public SettingsDockViewModel Dock { get; }
    public SettingsFileTagsViewModel FileTags { get; }
    public SettingsPicturesViewModel Pictures { get; }
    public SettingsSpellingViewModel Spelling { get; }
    public SettingsPeopleViewModel People { get; }
    public SettingsMailBrandViewModel MailBrand { get; }
    public SettingsChatGptViewModel ChatGpt { get; }
    public SettingsAccountViewModel Account { get; }
    public SettingsAssistantChangesViewModel AssistantChanges { get; }

    /// <summary>The folders Claude and ChatGPT may attach files from and save attachments into.</summary>
    public SettingsAssistantFoldersViewModel AssistantFolders { get; }

    public SettingsViewModel(AppServices services)
    {
        this.services = services;
        defaultBoxes = new("due dates and currency", () => $"{InvoiceDueDays}\n{QuoteExpiryDays}\n{CurrencyChoice?.Code}");
        numberBoxes = new("the next numbers", () => $"{NextQuoteNumber}\n{NextInvoiceNumber}");
        vatBoxes = new("VAT", () => $"{VatRegistered}\n{VatFrom}\n{VatNumber}\n{VatRate}\n{VatCategoryChoice?.Value}");
        xeroBoxes = new("the Xero Client ID", () => ClientId ?? "");
        templateBoxes = new("the email wording", () => string.Join('\n', InvoiceSubject, InvoiceBody, QuoteSubject, QuoteBody, FollowUpSubject, FollowUpBody,
            ReminderSubject, ReminderBody, StatementSubject, StatementBody));
        Dock = new(services);
        FileTags = new(services);
        Pictures = new(services);
        Spelling = new(services);
        People = new(services);
        MailBrand = new(services);
        ChatGpt = new(services);
        Account = new(services);
        AssistantChanges = new(services);
        AssistantFolders = new(services);
        // The setup guide watches the page for these two, so the page says when its parts change them.
        Account.PropertyChanged += Forward;
        ChatGpt.PropertyChanged += Forward;
        LoadShared();
        UpdateAssistantStatus();
        ChatGpt.LoadChatGpt();
        AssistantFolders.Load();
        UpdateBackupStatus();
        FileTags.LoadFileTags();
        LoadScreenshots();
        LoadNotes();
        Pictures.LoadPictures();
        Spelling.LoadSpelling();
        Account.LoadTeam();
        MotionChoice = MotionChoices.First(c => c.Value == services.Settings.Appearance.Motion);
        services.Settings.AppearanceChanged += LookChanged;
        var mailCheck = services.Settings.MailCheck;
        MailCheckMinutes = NewMail.MinuteChoices.Contains(mailCheck.Minutes) ? mailCheck.Minutes : 5;
        NotifyNewMail = mailCheck.Notify;
        if (App.RestoredAtStart)
            BackupMessage = "The backup was restored. If mail or Xero ask, sign in again: passwords aren't kept in backups.";
    }

    private void Forward(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SettingsAccountViewModel.IsSignedIn) or nameof(SettingsChatGptViewModel.ChatGptConnected) or nameof(SettingsChatGptViewModel.ChatGptStatus))
            OnPropertyChanged(e.PropertyName);
        if (e.PropertyName is nameof(SettingsAccountViewModel.IsWorkspaceOwner) or nameof(SettingsAccountViewModel.IsSignedIn))
            OnPropertyChanged(nameof(ShowServerSpace));
    }

    /// <summary>Settings is let go when unused: stop listening to the look, and free the pictures it drew.</summary>
    public void Dispose()
    {
        services.Settings.AppearanceChanged -= LookChanged;
        Account.PropertyChanged -= Forward;
        ChatGpt.PropertyChanged -= Forward;
        Account.Dispose();
        Dock.Dispose();
        MailBrand.Dispose();
        GC.SuppressFinalize(this);
    }

    // Price list

    public System.Collections.ObjectModel.ObservableCollection<PriceRow> Prices { get; } = [];
    public bool HasPrices => Prices.Count > 0;

    private void LoadPrices()
    {
        Prices.Clear();
        foreach (var entry in services.Settings.PriceList)
            Prices.Add(new PriceRow(entry));
        OnPropertyChanged(nameof(HasPrices));
    }

    [RelayCommand]
    private void DeletePrice(PriceRow row)
    {
        var at = services.Settings.PriceList.ToList().FindIndex(e => e.Id == row.Entry.Id);
        services.Settings.PriceList = PriceList.Remove(services.Settings.PriceList, row.Entry.Id);
        LoadPrices();
        services.OfferUndo($"Deleted {row.Entry.Name} from the price list", () =>
        {
            services.Settings.PriceList = Webignite.Core.Layout.ListUndo.PutBack(services.Settings.PriceList, row.Entry, at, e => e.Id);
            LoadPrices();
        });
    }

    // Motion

    public static IReadOnlyList<Choice<Motion>> MotionChoices { get; } =
    [
        new("Full: pages fade and rise, buttons and cards ease in", Motion.Full),
        new("Reduced: quick fades only, nothing slides", Motion.Reduced),
        new("Off: everything changes at once", Motion.Off),
    ];

    [ObservableProperty] public partial Choice<Motion>? MotionChoice { get; set; }

    partial void OnMotionChoiceChanged(Choice<Motion>? value)
    {
        if (value is not null && value.Value != services.Settings.Appearance.Motion)
            services.Settings.Appearance = services.Settings.Appearance with { Motion = value.Value };
    }

    // Light and dark

    public bool IsLight => services.Settings.Appearance.Theme == Theme.Light;
    public bool IsDark => services.Settings.Appearance.Theme == Theme.Dark;
    public bool IsFollowingWindows => services.Settings.Appearance.Theme == Theme.FollowWindows;
    public bool IsWebigniteDark => services.Settings.Appearance.DarkPalette == DarkPalette.Webignite;
    public bool IsGraphite => services.Settings.Appearance.DarkPalette == DarkPalette.Graphite;
    public bool IsMidnight => services.Settings.Appearance.DarkPalette == DarkPalette.Midnight;
    public bool IsWarm => services.Settings.Appearance.DarkPalette == DarkPalette.Warm;
    public bool IsDusk => services.Settings.Appearance.DarkPalette == DarkPalette.Dusk;
    public bool IsWebigniteSoft => services.Settings.Appearance.DarkPalette == DarkPalette.WebigniteSoft;
    public bool IsAsanaDark => services.Settings.Appearance.DarkPalette == DarkPalette.Asana;
    public bool IsStandardLight => services.Settings.Appearance.LightPalette == LightPalette.Standard;
    public bool IsAsanaLight => services.Settings.Appearance.LightPalette == LightPalette.Asana;
    public bool IsWebigniteLight => services.Settings.Appearance.LightPalette == LightPalette.Webignite;

    public bool IsClassic => services.Settings.Appearance.Style == LookStyle.Classic;
    public bool IsAiry => services.Settings.Appearance.Style == LookStyle.Airy;

    public bool IsMenuDock => services.Settings.Appearance.Menu == Webignite.Core.Layout.MenuKind.Dock;

    [RelayCommand]
    private void UseMenu(string kind)
    {
        if (Enum.TryParse<Webignite.Core.Layout.MenuKind>(kind, out var value))
            SetLook(services.Settings.Appearance with { Menu = Webignite.Core.Layout.MenuKinds.Offered(value) });
    }

    public bool IsPlacesTop => services.Settings.Appearance.Places == Webignite.Core.Layout.MenuPlaces.Top;
    public bool IsPlacesDock => services.Settings.Appearance.Places == Webignite.Core.Layout.MenuPlaces.Dock;
    public bool IsPlacesBoth => services.Settings.Appearance.Places == Webignite.Core.Layout.MenuPlaces.Both;
    public bool IsPlacesSide => services.Settings.Appearance.Places == Webignite.Core.Layout.MenuPlaces.Side;

    /// <summary>Overview's Draft today's summary and Draft the weekly agenda.</summary>
    public bool Briefs
    {
        get => services.Settings.Briefs;
        set
        {
            services.Settings.Briefs = value;
            OnPropertyChanged();
        }
    }

    /// <summary>The personal assistant tools on the menus and in Settings, on this PC only (Settings, Features).</summary>
    public bool PaTools
    {
        get => services.Settings.PaTools;
        set
        {
            services.Settings.PaTools = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ShowPaReminders));
            OnPropertyChanged(nameof(ShowPaPeople));
        }
    }
    public bool ShowsDock => Webignite.Core.Layout.MenuPlacesRules.ShowsDock(services.Settings.Appearance.Places);

    [RelayCommand]
    private void UsePlaces(string places)
    {
        if (Enum.TryParse<Webignite.Core.Layout.MenuPlaces>(places, out var value))
            SetLook(services.Settings.Appearance with { Places = value });
    }

    [RelayCommand]
    private void EditMenu() => services.Go.EditMenu();

    [RelayCommand]
    private void UseStyle(string style)
    {
        if (Enum.TryParse<LookStyle>(style, out var value))
            SetLook(services.Settings.Appearance with { Style = value });
    }

    [RelayCommand]
    private void UseTheme(string theme)
    {
        if (Enum.TryParse<Theme>(theme, out var value))
            SetLook(services.Settings.Appearance with { Theme = value });
    }

    /// <summary>Picking a dark look while the app is light switches it to dark, so the choice shows straight away.</summary>
    [RelayCommand]
    private void UseDarkPalette(string palette)
    {
        if (Enum.TryParse<DarkPalette>(palette, out var value))
            SetLook(services.Settings.Appearance with
            {
                DarkPalette = value,
                Theme = services.Settings.Appearance.Theme == Theme.Light ? Theme.Dark : services.Settings.Appearance.Theme,
            });
    }

    /// <summary>Picking a light look while the app is dark switches it to light, so the choice shows straight away.</summary>
    [RelayCommand]
    private void UseLightPalette(string palette)
    {
        if (Enum.TryParse<LightPalette>(palette, out var value))
            SetLook(services.Settings.Appearance with
            {
                LightPalette = value,
                Theme = services.Settings.Appearance.Theme == Theme.Dark ? Theme.Light : services.Settings.Appearance.Theme,
            });
    }

    private void SetLook(AppearanceSettings look) => services.Settings.Appearance = look;

    private void LookChanged(AppearanceSettings look)
    {
        foreach (var name in new[] { nameof(IsLight), nameof(IsDark), nameof(IsFollowingWindows), nameof(IsWebigniteDark), nameof(IsWebigniteSoft), nameof(IsGraphite), nameof(IsMidnight), nameof(IsWarm), nameof(IsDusk), nameof(IsAsanaDark), nameof(IsStandardLight), nameof(IsAsanaLight), nameof(IsWebigniteLight), nameof(IsClassic), nameof(IsAiry), nameof(IsMenuDock), nameof(IsPlacesTop), nameof(IsPlacesDock), nameof(IsPlacesBoth), nameof(IsPlacesSide), nameof(ShowsDock) })
            OnPropertyChanged(name);
    }

    // Mail checking

    public IReadOnlyList<int> MailCheckChoices => NewMail.MinuteChoices;
    [ObservableProperty] public partial int MailCheckMinutes { get; set; } = 5;
    [ObservableProperty] public partial bool NotifyNewMail { get; set; } = true;

    /// <summary>A mail being written opens in a window of its own.</summary>
    public bool ComposeInWindow
    {
        get => services.Settings.ComposeInWindow;
        set
        {
            services.Settings.ComposeInWindow = value;
            OnPropertyChanged();
        }
    }

    partial void OnMailCheckMinutesChanged(int value) =>
        services.Settings.MailCheck = services.Settings.MailCheck with { Minutes = value };

    partial void OnNotifyNewMailChanged(bool value) =>
        services.Settings.MailCheck = services.Settings.MailCheck with { Notify = value };

    // Backups

    [ObservableProperty] public partial string BackupStatus { get; set; } = "";
    [ObservableProperty] public partial bool BackupProblem { get; set; }
    [ObservableProperty] public partial string BackupFolder { get; set; } = "";
    [ObservableProperty] public partial bool HasBackupPassword { get; set; }
    [ObservableProperty] public partial bool ChangingPassword { get; set; }
    [ObservableProperty] public partial string NewBackupPassword { get; set; } = "";
    [ObservableProperty] public partial string RepeatBackupPassword { get; set; } = "";
    [ObservableProperty] public partial string BackupMessage { get; set; } = "";
    [ObservableProperty] public partial bool BackupMessageIsProblem { get; set; }
    [ObservableProperty] public partial bool BackingUp { get; set; }

    [ObservableProperty] public partial string? RestoreFile { get; set; }
    [ObservableProperty] public partial string RestorePassword { get; set; } = "";
    [ObservableProperty] public partial bool RestoreReady { get; set; }

    public bool ShowPasswordFields => ChangingPassword || !HasBackupPassword;
    public bool ShowRestore => RestoreFile is not null && !RestoreReady;
    public string RestoreFileName => RestoreFile is null ? "" : Path.GetFileName(RestoreFile);

    partial void OnChangingPasswordChanged(bool value) => OnPropertyChanged(nameof(ShowPasswordFields));
    partial void OnHasBackupPasswordChanged(bool value) => OnPropertyChanged(nameof(ShowPasswordFields));
    partial void OnRestoreFileChanged(string? value)
    {
        OnPropertyChanged(nameof(ShowRestore));
        OnPropertyChanged(nameof(RestoreFileName));
    }
    partial void OnRestoreReadyChanged(bool value) => OnPropertyChanged(nameof(ShowRestore));

    /// <summary>Looks again when the page is opened, as backups run in the background and settings arrive from the other PC.</summary>
    public void Refresh()
    {
        LoadShared();
        Features.Refresh();
        UpdateAssistantStatus();
        ChatGpt.LoadChatGpt();
        AssistantChanges.LoadAssistantChanges();
        AssistantFolders.Load();
        Spelling.LoadSpelling();
        RefreshNotebooks();
        Account.LoadAccount();
        UpdateBackupStatus();
    }

    /// <summary>
    /// What the business shares between both PCs (quote and invoice terms, the Xero app, email wording, the price
    /// list), read again, as it may have arrived from the other PC since the page was made.
    /// </summary>
    public void LoadShared()
    {
        defaultBoxes.Read(() =>
        {
            var documents = services.Settings.Documents;
            InvoiceDueDays = documents.InvoiceDueDays.ToString();
            QuoteExpiryDays = documents.QuoteExpiryDays.ToString();
            CurrencyChoice = Currencies.Known(documents.Currency) ?? Currencies.Of(null);
        });
        LoadFields();
        vatBoxes.Read(LoadVat);
        xeroBoxes.Read(() => ClientId = services.Settings.Xero.ClientId ?? "");
        XeroSwitched();
        templateBoxes.Read(() => LoadTemplates(services.Settings.EmailTemplates));
        ProjectMails.Refresh();
        LoadPrices();
        MailBrand.Refresh();
        People.Refresh();
        triage?.Refresh();
        moneySort?.Refresh();
        diarySetup?.Refresh();
        FileTags.Refresh();
        ShownColours?.Refresh();
    }

    // Boxes with a Save button of their own: what is typed there and not saved stays (TypedBoxes).
    private readonly TypedBoxes defaultBoxes, numberBoxes, vatBoxes, xeroBoxes, templateBoxes;

    /// <summary>What was typed in Settings and not saved, in words for the note on closing; null when nothing was.</summary>
    public string? Unsaved()
    {
        var typed = new[] { defaultBoxes, numberBoxes, vatBoxes, xeroBoxes, templateBoxes, ChatGpt.Boxes, Account.ServerBox, Account.TeamBoxes, diarySetup?.Boxes }
            .Where(b => b is { IsTyped: true }).Select(b => b!.Name).ToList();
        if (MailBrand.HasTyped)
            typed.Add(MailBrand.Boxes.Name);
        var parts = new List<string>();
        if (typed.Count > 0)
            parts.Add($"Settings has changes that aren't saved: {string.Join(", ", typed)}.");
        if (Account.HasNewRecoveryKey)
            parts.Add("Your new recovery key is still on screen under Account and sync, and won't be shown again.");
        if (Account.HasRecoveryCodes)
            parts.Add("Your two-factor recovery codes are still on screen under Account and sync, and won't be shown again.");
        return parts.Count == 0 ? null : string.Join(" ", parts);
    }

    private void UpdateBackupStatus()
    {
        var settings = services.Settings.Backups;
        HasBackupPassword = services.HasBackupPassword;
        BackupFolder = services.BackupFolder;
        var now = DateTimeOffset.Now;
        ShowAside();
        BackupStatus = BackupRules.Status(settings, HasBackupPassword, now);
        BackupProblem = BackupRules.IsProblem(settings, HasBackupPassword, now);
        // One unlocked earlier goes in at the next start, whatever starts it, so it is shown until then with the way out.
        if (!RestoreReady && Backups.HasPending(DataPaths.Root()))
        {
            RestoreReady = true;
            Say("A backup is unlocked and goes in at the next start of Ignis.");
        }
    }

    private void Say(string message, bool problem = false)
    {
        BackupMessage = message;
        BackupMessageIsProblem = problem;
    }

    [RelayCommand]
    private async Task SaveBackupPassword()
    {
        if (BackupRules.PasswordProblem(NewBackupPassword, RepeatBackupPassword) is { } problem)
        {
            Say(problem, true);
            return;
        }
        // Each backup is locked with the password it was made with, so the ones already there keep needing the old one.
        var older = services.HasBackupPassword ? BackupRules.OfThisPc(Backups.List(services.BackupFolder), Environment.MachineName).Count : 0;
        services.Secrets.Write(AppServices.BackupPasswordName, NewBackupPassword);
        NewBackupPassword = RepeatBackupPassword = "";
        ChangingPassword = false;
        var saved = "Saved. Write this password down somewhere safe: without it, no backup can be opened." + BackupRules.OlderNeedOldPassword(older) + " ";
        Say(saved.TrimEnd());
        await BackUp(saved);
    }

    [RelayCommand]
    private void ChangePassword() => ChangingPassword = true;

    [RelayCommand]
    private void CancelPassword()
    {
        ChangingPassword = false;
        NewBackupPassword = RepeatBackupPassword = "";
    }

    /// <summary>Where client folders live, e.g. C:\Projects. Files lists them first and matches them to clients.</summary>
    public string ClientRoot => Files.FileOps.ClientRoot(services.Settings.Files) ?? "Not set";

    /// <summary>Offer to make a folder for a new client and for a project that gets a client. On this PC only.</summary>
    public bool OfferFolders
    {
        get => services.Settings.Files.OfferFolders;
        set
        {
            services.Settings.Files = services.Settings.Files with { OfferFolders = value };
            OnPropertyChanged();
        }
    }

    /// <summary>The folder direct clients go in together; empty keeps them at the top with the rest.</summary>
    public string DirectFolder
    {
        get => services.Settings.Files.DirectFolder ?? "";
        set
        {
            var typed = value.Trim();
            services.Settings.Files = services.Settings.Files with { DirectFolder = typed.Length == 0 ? "" : Webignite.Core.Files.FileNames.Safe(typed) };
            OnPropertyChanged();
            OnPropertyChanged(nameof(FolderExample));
        }
    }

    public string ProjectTemplateFolder => services.Settings.Files.ProjectTemplate is { Length: > 0 } path ? path : "None: new project folders start empty";
    public bool HasProjectTemplateFolder => !string.IsNullOrWhiteSpace(services.Settings.Files.ProjectTemplate);

    public void SetProjectTemplateFolder(string? folder)
    {
        services.Settings.Files = services.Settings.Files with { ProjectTemplate = folder };
        OnPropertyChanged(nameof(ProjectTemplateFolder));
        OnPropertyChanged(nameof(HasProjectTemplateFolder));
    }

    [RelayCommand]
    private void ClearProjectTemplateFolder() => SetProjectTemplateFolder(null);

    /// <summary>Where folders end up, spelt out with made-up names.</summary>
    public string FolderExample
    {
        get
        {
            var root = Files.FileOps.ClientRoot(services.Settings.Files) is { } set ? Path.GetFileName(set.TrimEnd('\\', '/')) : "Clients";
            var direct = DirectFolder.Length > 0 ? $@"{root}\{DirectFolder}\Mercer Studio Ltd\Office move" : $@"{root}\Mercer Studio Ltd\Office move";
            return $@"Work that comes through another company goes in {root}\Northfield Homes Ltd\Sam Mercer. A client you work with directly goes in {direct}.";
        }
    }

    public void SetClientRoot(string folder)
    {
        services.Settings.Files = services.Settings.Files with { ClientRoot = folder };
        OnPropertyChanged(nameof(ClientRoot));
        OnPropertyChanged(nameof(FolderExample));
        FilesMessage = "Client folders are in " + folder + ". Files and each client's page use it from now on.";
    }

    /// <summary>What was just set, under Client folders.</summary>
    [ObservableProperty] public partial string FilesMessage { get; private set; } = "";

    public void SetBackupFolder(string folder)
    {
        services.Settings.Backups = services.Settings.Backups with { Folder = folder };
        UpdateBackupStatus();
        Say("Backups will go to " + folder + ".");
    }

    [RelayCommand]
    private Task BackUpNow() => BackUp("");

    // What was said before, such as to write the new password down, stays in front of how the backup went.
    private async Task BackUp(string before)
    {
        if (!services.HasBackupPassword)
        {
            Say("Choose a backup password first.", true);
            return;
        }
        BackingUp = true;
        AppServices.BackupOutcome outcome;
        try
        {
            outcome = await services.TryBackUpAsync(now: true);
        }
        finally
        {
            BackingUp = false; // a surprise error still frees the Back up now button
        }
        UpdateBackupStatus();
        if (outcome.Problem is { } problem)
            Say(before + problem, true);
        else if (outcome.Skipped is { } why)
            Say(before + why);
        else if (outcome.Made)
            Say(before + "Backed up.");
    }

    // What a restore put aside

    /// <summary>The data from before a restore, still kept on this PC, and what it takes up; empty when there is none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAside))]
    public partial string AsideText { get; private set; } = "";

    public bool HasAside => AsideText.Length > 0;

    private void ShowAside() => AsideText = BackupRules.AsideText(Backups.KeptAside(DataPaths.Root()), DateTimeOffset.Now);

    /// <summary>Deletes what restores put aside: to the Recycle Bin where there is one.</summary>
    [RelayCommand]
    private async Task DeleteAside()
    {
        var paths = Backups.KeptAside(DataPaths.Root()).Select(a => a.Path).ToList();
        var went = OperatingSystem.IsWindows() ? await Files.FileOps.DeleteAsync(paths) : Files.FileOps.Delete(paths);
        ShowAside();
        Say(went switch
        {
            Webignite.Core.Files.Deleted.InBin => Here.IsMac ? "Deleted. It is in the Bin until that is emptied." : "Deleted. It is in the Recycle Bin until that is emptied.",
            Webignite.Core.Files.Deleted.ForGood => "Deleted.",
            _ => "It wasn't deleted.",
        }, went == Webignite.Core.Files.Deleted.Kept);
    }

    [RelayCommand]
    private void OpenBackupFolder()
    {
        Directory.CreateDirectory(BackupFolder);
        services.Go.Folder(BackupFolder);
    }

    /// <summary>Why the demo walkthrough didn't open, under its button.</summary>
    [ObservableProperty] public partial string WalkthroughMessage { get; private set; } = "";

    /// <summary>Set by tests and the screenshot tool, which can't start Ignis again.</summary>
    internal Func<bool>? OpenWalkthrough { get; set; }

    /// <summary>Opens the demo walkthrough in a copy of Ignis of its own, on a throwaway web studio demo.</summary>
    [RelayCommand]
    private void StartWalkthrough() =>
        WalkthroughMessage = (OpenWalkthrough ?? App.OpenWalkthrough)() ? "" : "The demo walkthrough couldn't open. Try again, or restart Ignis first.";

    [RelayCommand]
    private void OpenLogFolder()
    {
        Directory.CreateDirectory(Webignite.Data.AppLog.Folder);
        services.Go.Folder(Webignite.Data.AppLog.Folder);
    }

    public void ChooseRestoreFile(string path)
    {
        // One unlocked before isn't the one wanted now, so it no longer waits for the next start.
        if (DropRestore())
            (RestoreFile, RestorePassword) = (path, "");
    }

    // The data stays as it is at the next start. False, with why, when the backup waiting couldn't be let go.
    private bool DropRestore()
    {
        try
        {
            Backups.DropPending(DataPaths.Root());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Webignite.Data.AppLog.Write("Letting go of a backup that was to be restored", e);
            Say("The backup is still waiting for the next start: " + e.Message, true);
            return false;
        }
        RestoreReady = false;
        Say("");
        return true;
    }

    /// <summary>The backup unlocked isn't put in after all.</summary>
    [RelayCommand]
    private void DontRestore()
    {
        if (!DropRestore())
            return;
        CancelRestore();
        Say("Nothing is restored. Your data stays as it is.");
    }

    [RelayCommand]
    private void CancelRestore()
    {
        RestoreFile = null;
        RestorePassword = "";
    }

    [RelayCommand]
    private async Task Restore()
    {
        if (RestoreFile is not { } file)
            return;
        var password = RestorePassword;
        var root = DataPaths.Root();
        try
        {
            var made = await Task.Run(() => Backups.Stage(file, password, root, VaultKey.CanLock ? VaultKey.Protect : null));
            // Cancelled, or another backup picked, while this one was being unlocked: it mustn't go in at the next start.
            if (RestoreFile != file)
            {
                DropRestore();
                return;
            }
            RestorePassword = "";
            RestoreReady = true;
            Say($"The backup from {made.ToLocalTime():d MMMM yyyy} at {made.ToLocalTime():HH:mm} is unlocked. Restart Ignis to switch to it. Your current data is kept in a \"before-restore\" folder.");
        }
        catch (Exception e) when (e is BackupPasswordException or InvalidDataException or IOException or UnauthorizedAccessException
                                      or System.Security.Cryptography.CryptographicException)
        {
            Say(e.Message, true);
        }
    }

    [RelayCommand]
    private void RestartToRestore()
    {
        App.RestartAfterExit = true;
        if (Avalonia.Application.Current?.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow?.Close(); // the usual way out, so open work is saved first
    }

    // Invoice and quote emails

    [ObservableProperty] public partial string InvoiceSubject { get; set; } = "";
    [ObservableProperty] public partial string InvoiceBody { get; set; } = "";
    [ObservableProperty] public partial string QuoteSubject { get; set; } = "";
    [ObservableProperty] public partial string QuoteBody { get; set; } = "";
    [ObservableProperty] public partial string FollowUpSubject { get; set; } = "";
    [ObservableProperty] public partial string FollowUpBody { get; set; } = "";
    [ObservableProperty] public partial string ReminderSubject { get; set; } = "";
    [ObservableProperty] public partial string ReminderBody { get; set; } = "";
    [ObservableProperty] public partial string StatementSubject { get; set; } = "";
    [ObservableProperty] public partial string StatementBody { get; set; } = "";
    [ObservableProperty] public partial string TemplatesMessage { get; set; } = "";

    public string InvoicePlaceholders => string.Join("  ", DocumentEmail.Placeholders(DocumentKind.Invoice));
    public string QuotePlaceholders => string.Join("  ", DocumentEmail.Placeholders(DocumentKind.Quote));

    private void LoadTemplates(EmailTemplates templates)
    {
        InvoiceSubject = templates.Invoice.Subject;
        InvoiceBody = templates.Invoice.Body;
        QuoteSubject = templates.Quote.Subject;
        QuoteBody = templates.Quote.Body;
        FollowUpSubject = templates.FollowUp.Subject;
        FollowUpBody = templates.FollowUp.Body;
        ReminderSubject = templates.Reminder.Subject;
        ReminderBody = templates.Reminder.Body;
        StatementSubject = templates.Statement.Subject;
        StatementBody = templates.Statement.Body;
    }

    [RelayCommand]
    private void SaveTemplates()
    {
        services.Settings.EmailTemplates = new EmailTemplates
        {
            Invoice = new EmailTemplate(InvoiceSubject.Trim(), InvoiceBody.Replace("\r", "").TrimEnd()),
            Quote = new EmailTemplate(QuoteSubject.Trim(), QuoteBody.Replace("\r", "").TrimEnd()),
            FollowUp = new EmailTemplate(FollowUpSubject.Trim(), FollowUpBody.Replace("\r", "").TrimEnd()),
            Reminder = new EmailTemplate(ReminderSubject.Trim(), ReminderBody.Replace("\r", "").TrimEnd()),
            Statement = new EmailTemplate(StatementSubject.Trim(), StatementBody.Replace("\r", "").TrimEnd()),
        };
        templateBoxes.Kept();
        TemplatesMessage = $"Saved at {DateTime.Now:HH:mm}.";
    }

    [RelayCommand]
    private void ResetTemplates()
    {
        LoadTemplates(new EmailTemplates());
        TemplatesMessage = (UsesXero ? "Xero's standard wording" : "The standard wording") + " is back. Save to keep it.";
    }

    /// <summary>The wording of the mails a project sends its client.</summary>
    public ProjectMailsViewModel ProjectMails => field ??= new(services);

    // Claude and ChatGPT

    [ObservableProperty] public partial string ClaudeStatus { get; set; } = "";
    [ObservableProperty] public partial bool ClaudeConnected { get; set; }
    [ObservableProperty] public partial bool ClaudeProblem { get; set; }

    public void UpdateAssistantStatus()
    {
        ClaudeConnected = AssistantSetup.ClaudeConnected();
        ClaudeProblem = false;
        ClaudeStatus = !AssistantSetup.ConnectorInstalled()
            ? "The connector program isn't next to Webignite.exe. Unzip the whole folder, not just Webignite.exe."
            : ClaudeConnected ? "Claude Desktop is connected. In Claude, ask something like: what came in from Karoo Coffee this week?"
            : "Not connected yet.";
    }

    [RelayCommand]
    private void ConnectClaude()
    {
        try
        {
            if (!AssistantSetup.ConnectorInstalled())
            {
                UpdateAssistantStatus();
                return;
            }
            var count = AssistantSetup.ConnectClaude();
            if (count == 0)
            {
                ClaudeStatus = "Claude Desktop wasn't found on this PC. Install it from claude.ai/download, open it once, then try again.";
                ClaudeProblem = true;
                return;
            }
            ClaudeConnected = true;
            ClaudeProblem = false;
            ClaudeStatus = "Connected. Quit Claude Desktop completely (also from the tray by the clock) and open it again to load Ignis.";
        }
        catch (Exception e) when (e is FormatException or IOException or UnauthorizedAccessException)
        {
            ClaudeStatus = e.Message;
            ClaudeProblem = true;
        }
    }

    [RelayCommand]
    private static Task OpenTunnelGuide() => AppServices.OpenInBrowser(new Uri(ChatGptTunnel.Guide));

    [ObservableProperty]
    public partial string InvoiceDueDays { get; set; }

    [ObservableProperty]
    public partial string QuoteExpiryDays { get; set; }

    [ObservableProperty]
    public partial string DefaultsMessage { get; set; } = "";

    /// <summary>The currencies to pick from for new documents and how amounts are shown.</summary>
    public IReadOnlyList<CurrencyInfo> CurrencyChoices => Currencies.All;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OffersPayFast))]
    public partial CurrencyInfo CurrencyChoice { get; set; } = Currencies.Of(null);

    /// <summary>PayFast's merchant ID is asked for only when amounts are in Rand, the one currency PayFast takes.</summary>
    public bool OffersPayFast => PayFast.Takes(CurrencyChoice.Code);

    [ObservableProperty]
    public partial string ClientId { get; set; }

    [ObservableProperty]
    public partial string XeroStatus { get; set; } = "";

    [ObservableProperty]
    public partial bool IsConnected { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConnectCommand))]
    public partial bool IsConnecting { get; set; }

    [RelayCommand]
    private void SaveDefaults()
    {
        if (DocumentDefaults.ParseDays(InvoiceDueDays) is not { } due || DocumentDefaults.ParseDays(QuoteExpiryDays) is not { } expiry)
        {
            DefaultsMessage = "Use whole days between 0 and 365.";
            return;
        }
        services.Settings.Documents = services.Settings.Documents with { InvoiceDueDays = due, QuoteExpiryDays = expiry, Currency = CurrencyChoice.Code };
        defaultBoxes.Kept();
        Money.Currency = CurrencyChoice.Code;
        DefaultsMessage = "Saved. New documents will use these, and amounts show in " + CurrencyChoice.Name + ".";
    }

    private bool CanConnect() => !IsConnecting;

    [RelayCommand(CanExecute = nameof(CanConnect))]
    private async Task Connect()
    {
        var clientId = ClientId.Trim();
        if (!Webignite.Core.Xero.XeroRules.LooksLikeClientId(clientId))
        {
            XeroStatus = "That doesn't look like a Xero Client ID. It's 32 letters and numbers, from your app at developer.xero.com.";
            return;
        }
        services.Settings.Xero = services.Settings.Xero with { ClientId = clientId };
        xeroBoxes.Kept();

        IsConnecting = true;
        XeroStatus = "Finish signing in to Xero in your browser. This page updates by itself.";
        using var signIn = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        var stopped = false;
        stopConnecting = () =>
        {
            stopped = true;
            signIn.Cancel();
        };
        try
        {
            var tenants = await (SignInToXero?.Invoke(signIn.Token) ?? services.Xero!.SignInAsync(AppServices.OpenInBrowser, signIn.Token));
            if (tenants.Count == 0)
            {
                XeroStatus = "Signed in, but no Xero organisation was shared. Connect again and tick your organisation.";
                return;
            }
            // Connecting again keeps the organisation in use, while it is still shared; otherwise the first one.
            var tenant = tenants.FirstOrDefault(t => t.TenantId == services.Settings.Xero.TenantId) ?? tenants[0];
            services.Settings.Xero = services.Settings.Xero.ConnectedTo(tenant.TenantId, tenant.TenantName);
            IsConnecting = false;
            UpdateXeroStatus();
        }
        catch (OperationCanceledException)
        {
            XeroStatus = stopped ? "Stopped. Connect again when you're ready." : "Sign-in took too long. Try again.";
        }
        catch (System.Net.HttpListenerException)
        {
            // Another Settings page, or another copy of Ignis, waits on the address Xero answers to.
            XeroStatus = "Another sign-in to Xero is still waiting. Finish it in the browser, or stop it where it was started, then try again.";
        }
        catch (Exception error) when (error is XeroSignInException or HttpRequestException)
        {
            XeroStatus = error.Message;
        }
        finally
        {
            stopConnecting = null;
            IsConnecting = false;
        }
    }

    private Action? stopConnecting;

    /// <summary>A test's own sign-in: the real one waits on one address of the PC, which only one program can have at a time.</summary>
    internal Func<CancellationToken, Task<IReadOnlyList<XeroTenant>>>? SignInToXero { get; set; }

    /// <summary>The browser was closed, or another day will do: the button is back at once.</summary>
    [RelayCommand]
    private void StopConnecting() => stopConnecting?.Invoke();

    // Which Xero account sales go to

    public System.Collections.ObjectModel.ObservableCollection<Webignite.Core.Xero.XeroSalesAccount> SalesAccounts { get; } = [];

    [ObservableProperty] public partial Webignite.Core.Xero.XeroSalesAccount? ChosenAccount { get; set; }
    [ObservableProperty] public partial string AccountMessage { get; set; } = "";
    [ObservableProperty] public partial bool AccountProblem { get; set; }

    public string AccountText => services.Settings.Xero.AccountCode is { } code
        ? $"Quotes and invoices go to {code} {services.Settings.Xero.AccountName}, with no VAT."
        : "Choose the Xero account your sales go to before creating drafts.";

    public bool HasAccounts => SalesAccounts.Count > 0;

    [RelayCommand]
    private async Task LoadAccounts()
    {
        if (services.XeroApi is not { } api)
            return;
        AccountMessage = "Loading accounts from Xero…";
        AccountProblem = false;
        try
        {
            var accounts = await api.SalesAccountsAsync();
            var noVat = await api.HasNoVatRateAsync();
            SalesAccounts.Clear();
            foreach (var account in accounts)
                SalesAccounts.Add(account);
            OnPropertyChanged(nameof(HasAccounts));
            ChosenAccount = SalesAccounts.FirstOrDefault(a => a.Code == services.Settings.Xero.AccountCode)
                ?? SalesAccounts.FirstOrDefault(a => a.Code == "200") ?? SalesAccounts.FirstOrDefault();
            AccountMessage = SalesAccounts.Count == 0 ? "Xero has no active sales accounts with a code."
                : !noVat ? "Xero has no \"No VAT\" tax rate (NONE), which drafts need. Check the tax rates in Xero."
                : "";
            AccountProblem = AccountMessage.Length > 0;
        }
        catch (Exception e) when (e is Webignite.Xero.XeroException or XeroSignInException)
        {
            AccountMessage = e.Message;
            AccountProblem = true;
        }
    }

    [RelayCommand]
    private void SaveAccount()
    {
        if (ChosenAccount is not { } account)
            return;
        services.Settings.Xero = services.Settings.Xero with { AccountCode = account.Code, AccountName = account.Name };
        AccountMessage = "Saved.";
        AccountProblem = false;
        OnPropertyChanged(nameof(AccountText));
    }

    // Which branding theme quotes and invoices use in Xero: its look, and its payment services (Payfast's Pay now).

    public System.Collections.ObjectModel.ObservableCollection<Webignite.Core.Xero.XeroBrandingTheme> BrandingThemes { get; } = [];

    [ObservableProperty] public partial Webignite.Core.Xero.XeroBrandingTheme? ChosenTheme { get; set; }
    [ObservableProperty] public partial string ThemeMessage { get; set; } = "";
    [ObservableProperty] public partial bool ThemeProblem { get; set; }

    public string ThemeText => services.Settings.Xero.BrandingThemeName is { } name
        ? $"Quotes and invoices use the {name} theme in Xero, with its payment options (such as a Pay now button) on the online invoice."
        : "Quotes and invoices use Xero's default theme. Choose one to be sure clients get its Pay now button.";

    public bool HasThemes => BrandingThemes.Count > 0;

    [RelayCommand]
    private async Task LoadThemes()
    {
        if (services.XeroApi is not { } api)
            return;
        ThemeMessage = "Loading branding themes from Xero…";
        ThemeProblem = false;
        try
        {
            var themes = await api.BrandingThemesAsync();
            BrandingThemes.Clear();
            foreach (var theme in themes)
                BrandingThemes.Add(theme);
            OnPropertyChanged(nameof(HasThemes));
            ChosenTheme = BrandingThemes.FirstOrDefault(t => t.Id == services.Settings.Xero.BrandingThemeId) ?? BrandingThemes.FirstOrDefault();
            ThemeMessage = BrandingThemes.Count == 0 ? "Xero has no branding themes." : "";
            ThemeProblem = BrandingThemes.Count == 0;
        }
        catch (Exception e) when (e is Webignite.Xero.XeroException or XeroSignInException)
        {
            ThemeMessage = e.Message;
            ThemeProblem = true;
        }
    }

    [RelayCommand]
    private void SaveTheme()
    {
        if (ChosenTheme is not { } theme)
            return;
        services.Settings.Xero = services.Settings.Xero with { BrandingThemeId = theme.Id, BrandingThemeName = theme.Name };
        ThemeMessage = "Saved. New drafts use it, and so does any invoice approved from now on.";
        ThemeProblem = false;
        OnPropertyChanged(nameof(ThemeText));
    }

    [RelayCommand]
    private void Disconnect()
    {
        // Only the sign-in kept on this PC goes. The organisation picked is shared, and the other PC still needs it.
        services.Xero?.SignOut();
        UpdateXeroStatus();
    }

    private void UpdateXeroStatus()
    {
        var xero = services.Settings.Xero;
        IsConnected = xero.TenantId is not null && services.Xero?.HasSavedSignIn == true;
        // While the sign-in is waited for, that is what it says, whatever comes in from the other PC.
        if (IsConnecting)
            return;
        XeroStatus = IsConnected
            ? $"Connected to {xero.TenantName}. Ignis can create drafts only. Approving, sending and payments stay in your hands."
            : "Not connected.";
    }
}

/// <summary>One package on the Settings page.</summary>
public sealed record PriceRow(PriceEntry Entry)
{
    public string Name => Entry.Name;
    public string Summary => (Entry.Lines.Count == 1 ? "1 line, " : $"{Entry.Lines.Count} lines, ") + Money.Show(Entry.Total);
    public string LinesText => string.Join(" · ", Entry.Lines.Select(l => l.Description));
}
