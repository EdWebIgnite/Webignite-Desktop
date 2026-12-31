using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Mail;

namespace Webignite.Phone.ViewModels;

/// <summary>
/// The phone's Settings, from Mailboxes: for each mailbox, whether new mail in it is told about, its signature, and
/// taking it off the phone; then what swiping a mail does; reminders; then signing in to the sync server from the PC; then light or dark; then which Ignis this
/// is, with a look for a newer one.
/// </summary>
public sealed partial class SettingsViewModel(PhoneShell shell) : PhonePage(shell)
{
    public override string Title => "Settings";

    public IReadOnlyList<MailboxSettings> Mailboxes { get; private set; } = [];

    public override Task ShownAsync()
    {
        Mailboxes = [.. Services.Store.ListMailAccounts().Select(a => new MailboxSettings(this, a))];
        OnPropertyChanged(nameof(Mailboxes));
        ShowColours();
        OnPropertyChanged(nameof(IsSignedIn));
        OnPropertyChanged(nameof(SignedInAs));
        OnPropertyChanged(nameof(NotificationsOff));
        return Task.CompletedTask;
    }

    /// <summary>Back from Android's settings, where notifications may have been let through.</summary>
    public override Task CameBackAsync()
    {
        OnPropertyChanged(nameof(NotificationsOff));
        return Task.CompletedTask;
    }

    /// <summary>Android keeps Ignis's notifications back, so what is set here about new mail and reminders does nothing.</summary>
    public bool NotificationsOff => !Services.Phone.CanNotify;

    [RelayCommand]
    private void OpenNotificationSettings() => Services.Phone.OpenNotificationSettings();

    /// <summary>Whether the phone is signed in to the sync server, for clients, quotes and invoices, tasks and the calendar.</summary>
    public bool IsSignedIn => Services.Account.IsSignedIn;

    public string SignedInAs => "Signed in as " + (Services.Account.Settings.Email ?? "you") + ".";

    [RelayCommand]
    private void SignInFromPc() => Shell.Go(new ScanSignInViewModel(Shell));

    /// <summary>Sign out was tapped once: the second tap, on Yes, signs the phone out.</summary>
    [ObservableProperty] public partial bool AskingToSignOut { get; private set; }

    [RelayCommand]
    private void SignOut() => AskingToSignOut = true;

    [RelayCommand]
    private void StaySignedIn() => AskingToSignOut = AskingToLoseChanges = false;

    /// <summary>Something changed here couldn't be sent, and signing out would lose it: Yes a second time does so all the same.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SignOutQuestion))]
    public partial bool AskingToLoseChanges { get; private set; }

    public string SignOutQuestion => AskingToLoseChanges
        ? "Some of what you changed on this phone couldn't be sent, so signing out now loses it. Sign out all the same?"
        : "Sign the phone out? To sign in again you'll need the PC to show a new code.";

    /// <summary>Signing out is under way: what it is busy with, said in place of the question, so a tap is seen to have done something.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSigningOut), nameof(CanAskToSignOut))]
    public partial string SigningOutNote { get; private set; } = "";

    public bool IsSigningOut => SigningOutNote.Length > 0;

    /// <summary>The Sign out link: there until it's tapped, and not while signing out is under way.</summary>
    public bool CanAskToSignOut => !AskingToSignOut && !IsSigningOut;

    partial void OnAskingToSignOutChanged(bool value) => OnPropertyChanged(nameof(CanAskToSignOut));

    [RelayCommand]
    private async Task ConfirmSignOut()
    {
        if (IsSigningOut)
            return;
        AskingToSignOut = false;
        var waiting = Services.Queue.Waiting().Count > 0 || Services.Sync.DocumentsToSend.Count > 0;
        SigningOutNote = waiting ? "Sending what you changed here first…" : "Signing out…";
        try
        {
            // What was made or changed here and hasn't gone would go from the phone with the rest: it goes first.
            var sent = await Shell.SendAllAsync();
            // The server ended the sign-in while that was tried: the phone is signed out already, and has said so.
            if (!Services.Account.IsSignedIn)
            {
                AskingToLoseChanges = false;
                OnPropertyChanged(nameof(IsSignedIn));
                return;
            }
            if (!sent && !AskingToLoseChanges)
            {
                AskingToLoseChanges = true;
                AskingToSignOut = true;
                return;
            }
            AskingToLoseChanges = false;
            SigningOutNote = "Signing out…";
            // Nothing a sync under way brings may land after this.
            await Services.StopSyncAsync();
            // On the phone first, which is what the person asked for and needs no signal; the sync server is told
            // after, and isn't waited for.
            Services.Account.SignOutHereFirstAsync().Forget("Telling the sync server this phone signed out");
            Services.ForgetBusiness();
            OnPropertyChanged(nameof(IsSignedIn));
            Shell.SignInChanged();
            Shell.Tell("Signed out on this phone. Clients, billing, your tasks and calendar are off it; mail stays as it is.");
        }
        finally
        {
            SigningOutNote = "";
        }
    }

    /// <summary>Light or dark: as the phone is set (the first time), or always one of them.</summary>
    public PhoneLook Look
    {
        get => PhoneLooks.Get(Services);
        set
        {
            if (value == Look)
                return;
            PhoneLooks.Set(Services, value);
            OnPropertyChanged();
            OnPropertyChanged(nameof(LooksAsThePhone));
            OnPropertyChanged(nameof(LooksLight));
            OnPropertyChanged(nameof(LooksDark));
            ShowColours();
        }
    }

    /// <summary>The colours to pick from, each with its own circle; the picked one is marked.</summary>
    public IReadOnlyList<ColourChoice> Colours { get; private set; } = [];

    private void ShowColours()
    {
        var picked = PhoneLooks.Colours(Services);
        Colours = [.. Enum.GetValues<PhoneColours>().Select(c => new ColourChoice(c, ColourName(c), PhoneLooks.Sample(c), c == picked))];
        OnPropertyChanged(nameof(Colours));
    }

    private static string ColourName(PhoneColours colours) => colours == PhoneColours.BlackAndWhite ? "Black and white" : colours.ToString();

    [RelayCommand]
    private void PickColours(ColourChoice choice)
    {
        PhoneLooks.Set(Services, choice.Colours);
        ShowColours();
    }

    public bool IsBright => PhoneLooks.Style(Services) == PhoneStyle.Bright;
    public bool IsAiry => PhoneLooks.Style(Services) == PhoneStyle.Airy;
    public bool IsClassic => PhoneLooks.Style(Services) == PhoneStyle.Classic;

    /// <summary>What the picked style looks like, under the three.</summary>
    public string StyleNote => PhoneLooks.Style(Services) switch
    {
        PhoneStyle.Airy => "More room and larger text.",
        PhoneStyle.Classic => "Plain and flat, as Ignis has always been on the phone.",
        _ => "A coloured header, a colour for each tab, and raised cards.",
    };

    [RelayCommand]
    private void PickStyle(PhoneStyle style)
    {
        PhoneLooks.Set(Services, style);
        OnPropertyChanged(nameof(IsBright));
        OnPropertyChanged(nameof(IsAiry));
        OnPropertyChanged(nameof(IsClassic));
        OnPropertyChanged(nameof(StyleNote));
    }

    public bool LooksAsThePhone
    {
        get => Look == PhoneLook.AsThePhone;
        set
        {
            if (value)
                Look = PhoneLook.AsThePhone;
        }
    }

    public bool LooksLight
    {
        get => Look == PhoneLook.Light;
        set
        {
            if (value)
                Look = PhoneLook.Light;
        }
    }

    public bool LooksDark
    {
        get => Look == PhoneLook.Dark;
        set
        {
            if (value)
                Look = PhoneLook.Dark;
        }
    }

    /// <summary>A conversation is one row in a folder's list.</summary>
    public bool Conversations
    {
        get => PhoneConversations.On(Services);
        set => PhoneConversations.Set(Services, value);
    }

    /// <summary>The third button on a new mail notification, after Reply and Delete.</summary>
    public static IReadOnlyList<string> NoteChoices { get; } = [PhoneMailActions.Label(NoteButton.Archive), PhoneMailActions.Label(NoteButton.Read)];

    public int NoteThird
    {
        get => PhoneMailActions.Third(Services) == NoteButton.Read ? 1 : 0;
        set => PhoneMailActions.SetThird(Services, value == 1 ? NoteButton.Read : NoteButton.Archive);
    }

    private static readonly int?[] Minutes = [null, 0, 5, 10, 15, 30, 60];

    private static readonly TimeOnly?[] Mornings = [null, new(6, 0), new(7, 0), new(8, 0), new(9, 0)];

    /// <summary>When a reminder of an appointment or a task with a time shows.</summary>
    public static IReadOnlyList<string> ReminderChoices { get; } =
        ["Don't remind me", "At the time", "5 minutes before", "10 minutes before", "15 minutes before", "30 minutes before", "An hour before"];

    /// <summary>When the phone says what's due that day.</summary>
    public static IReadOnlyList<string> MorningChoices { get; } =
        ["Don't tell me", .. Mornings.OfType<TimeOnly>().Select(t => "At " + t.ToString("t", System.Globalization.CultureInfo.CurrentCulture))];

    public int RemindBefore
    {
        get => Math.Max(0, Array.IndexOf(Minutes, PhoneReminders.Settings(Services).MinutesBefore));
        set
        {
            if (value >= 0 && value < Minutes.Length)
                PhoneReminders.Set(Services, PhoneReminders.Settings(Services) with { MinutesBefore = Minutes[value] });
        }
    }

    public int RemindMorning
    {
        get => Math.Max(0, Array.IndexOf(Mornings, PhoneReminders.Settings(Services).Morning));
        set
        {
            if (value >= 0 && value < Mornings.Length)
                PhoneReminders.Set(Services, PhoneReminders.Settings(Services) with { Morning = Mornings[value] });
        }
    }

    /// <summary>What swiping a mail can do, in the order offered.</summary>
    public static IReadOnlyList<string> SwipeChoices { get; } = ["Archive", "Move to Trash", "Mark read or unread", "Flag", "Nothing"];

    /// <summary>The place in <see cref="SwipeChoices"/> of what a swipe right does; the same order as <see cref="SwipeDoes"/>.</summary>
    public int SwipeRight
    {
        get => (int)PhoneSwipes.Right(Services);
        set
        {
            if (Enum.IsDefined((SwipeDoes)value))
                PhoneSwipes.SetRight(Services, (SwipeDoes)value);
        }
    }

    public int SwipeLeft
    {
        get => (int)PhoneSwipes.Left(Services);
        set
        {
            if (Enum.IsDefined((SwipeDoes)value))
                PhoneSwipes.SetLeft(Services, (SwipeDoes)value);
        }
    }

    /// <summary>Which Ignis this is.</summary>
    public string Version => "Ignis " + Services.Phone.VersionName;

    [ObservableProperty] public partial string UpdateNote { get; private set; } = "";

    public bool HasUpdate => Shell.HasUpdate;

    [RelayCommand]
    private async Task CheckForUpdates()
    {
        UpdateNote = "Looking…";
        IsBusy = true;
        bool reached;
        try
        {
            reached = await Shell.CheckForUpdateAsync(now: true);
        }
        finally
        {
            IsBusy = false;
        }
        UpdateNote = !reached ? "Couldn't reach GitHub to look. Check the phone's connection and try again."
            : Shell.HasUpdate ? Shell.UpdateText : "This is the newest Ignis.";
        OnPropertyChanged(nameof(HasUpdate));
    }

    [RelayCommand]
    private void GetUpdate() => Shell.GetUpdateCommand.Execute(null);

    internal PhoneShell App => Shell;
    internal PhoneServices Phone => Services;

    internal async Task RemoveAsync(MailAccount account)
    {
        await Services.RemoveMailboxAsync(account);
        Services.MailboxTakenOff(account.Address);
        Shell.Tell(account.Address + " is off this phone. Its mail stays on the server.");
        if (Services.Store.ListMailAccounts().Count == 0)
        {
            Shell.Home();
            return;
        }
        await ShownAsync();
    }
}

/// <summary>One mailbox in Settings.</summary>
public sealed partial class MailboxSettings : ObservableObject
{
    private readonly SettingsViewModel settings;
    private MailAccount account;

    public MailboxSettings(SettingsViewModel settings, MailAccount account)
    {
        this.settings = settings;
        this.account = account;
        tells = PhoneMailCheck.Tells(settings.Phone, account.Id);
        Signature = account.Signature ?? "";
    }

    public string Address => account.Address;

    private bool tells;

    /// <summary>Tell me about new mail in this mailbox.</summary>
    public bool Tells
    {
        get => tells;
        set
        {
            if (!SetProperty(ref tells, value))
                return;
            PhoneMailCheck.SetTells(settings.Phone, account.Id, value);
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SignatureChanged))]
    public partial string Signature { get; set; }

    public bool SignatureChanged => Signature.Trim() != (account.Signature ?? "").Trim();

    [RelayCommand]
    private void SaveSignature()
    {
        var text = Signature.Replace("\r", "", StringComparison.Ordinal).Trim();
        // On the mailbox as it is kept now: the PC may have sent a new server or name for it since Settings was opened,
        // which saving the copy this row started with would undo.
        var kept = settings.Phone.Store.ListMailAccounts().FirstOrDefault(a => a.Id == account.Id) ?? account;
        account = settings.Phone.Store.SaveMailAccount(kept with { Signature = text.Length > 0 ? text : null });
        settings.Phone.SignatureWritten(account.Address);
        Signature = text;
        OnPropertyChanged(nameof(SignatureChanged));
        settings.App.Tell("Signature saved for " + account.Address + ".");
    }

    /// <summary>Remove was tapped once: the second tap, on Yes, takes it off the phone.</summary>
    [ObservableProperty] public partial bool AskingToRemove { get; private set; }

    [RelayCommand]
    private void Remove() => AskingToRemove = true;

    [RelayCommand]
    private void KeepIt() => AskingToRemove = false;

    [RelayCommand]
    private Task ConfirmRemove() => settings.RemoveAsync(account);
}

/// <summary>One of the colour sets in Settings.</summary>
public sealed record ColourChoice(PhoneColours Colours, string Name, Avalonia.Media.IBrush? Sample, bool IsPicked);
