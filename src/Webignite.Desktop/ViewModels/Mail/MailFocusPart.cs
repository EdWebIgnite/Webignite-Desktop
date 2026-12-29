using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Clients;
using Webignite.Core.Mail;

namespace Webignite.Desktop.ViewModels;

/// <summary>
/// One mail at a time (Focus): the list open now (a folder, a triage group, with its filter and search) is gone
/// through mail by mail, each filling the page with big actions under it: Reply, Make a task, Delegate (a forward with
/// a short note to someone in Contacts, opened as a draft), Snooze, Archive and Skip. After each the next mail comes
/// up. Keys: R, T, D, S, E, J or Space, and Esc to leave. Archive and Snooze use Mail's own Undo; nothing is sent
/// from here, as a reply or forward only opens for the person to send.
/// </summary>
public sealed partial class MailFocusPart(AppServices services, MailViewModel page) : ViewModelBase
{
    private readonly HashSet<(string, string, uint)> visited = [];
    private bool waitingOnComposer;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Showing))]
    public partial bool IsOn { get; private set; }

    /// <summary>This part while Focus fills the page, null otherwise, so the Focus screen is built only while it is used.</summary>
    public MailFocusPart? Showing => IsOn && !page.ShowComposerHere ? this : null;

    /// <summary>The task just made from a mail, with its due date to change.</summary>
    public MailTaskPart TaskPart => page.TaskPart;

    /// <summary>The page this fills.</summary>
    public MailViewModel Mail => page;

    /// <summary>The mail in front of you.</summary>
    public MailReaderViewModel? Reader => page.Reader;

    public bool HasMail => IsOn && page.Reader is not null && Left > 0;
    public bool IsDone => IsOn && !HasMail;

    /// <summary>The list being gone through, as its name: "Wants time", "Inbox".</summary>
    [ObservableProperty] public partial string ListName { get; private set; } = "";

    /// <summary>The mail still to go through, the one in front of you included.</summary>
    public int Left => page.Messages.Count(r => !visited.Contains(MailViewModel.Key(r.Summary)));

    /// <summary>"12 left in Wants time", or "All done in Wants time".</summary>
    public string Progress => Left == 0 ? $"All done in {ListName}" : $"{Left} left in {ListName}";

    public string DoneText => $"That's everything in {ListName}. Esc or Leave goes back to Mail.";

    /// <summary>Starts Focus on the list open now, from the mail open in it or else its first.</summary>
    [RelayCommand]
    public void Start()
    {
        visited.Clear();
        ListName = page.CurrentCategory?.Name ?? (page.CurrentFolder is { Kind: FolderKind.Folder } f ? f.Name : page.CurrentFolder?.Name) ?? "this list";
        IsOn = true;
        CloseExtras();
        if (page.Reader is not { } reader || !page.Messages.Any(r => MailViewModel.Key(r.Summary) == MailViewModel.Key(reader.Summary)))
            ShowNext();
        Changed();
    }

    /// <summary>Starts Focus on a category or triage group: "Go through these one by one".</summary>
    public void Start(CategoryNodeViewModel category)
    {
        page.Open(category);
        Start();
    }

    /// <summary>Starts Focus on a folder, from its right-click menu.</summary>
    public void Start(FolderNodeViewModel folder)
    {
        page.Open(folder);
        Start();
    }

    /// <summary>Back to Mail as it was, the last mail still open.</summary>
    [RelayCommand]
    public void Leave()
    {
        IsOn = false;
        CloseExtras();
        Changed();
    }

    // Each action, then the next mail.

    [RelayCommand]
    private void Reply()
    {
        if (page.Reader is not { CanWrite: true } reader)
            return;
        var waited = waitingOnComposer;
        waitingOnComposer = true;
        if (!reader.StartReply())
        {
            // Another mail is still being written: this one isn't answered, so it stays to go through.
            waitingOnComposer = waited;
            Message = MailReaderViewModel.WritingElsewhereText;
            return;
        }
        Message = "";
        Visit(reader.Summary);
        Changed();
    }

    [RelayCommand]
    private void MakeTask()
    {
        if (page.Reader is not { } reader)
            return;
        // On to the next mail once the task is added; cancelling the panel stays on this one.
        page.TaskPart.Ask(reader.Summary, added: Next);
    }

    [ObservableProperty] public partial bool DelegateOpen { get; private set; }

    /// <summary>The people in Contacts with an address, to delegate to.</summary>
    public ObservableCollection<Choice<Person>> DelegatePeople { get; } = [];

    [ObservableProperty] public partial Choice<Person>? DelegateTo { get; set; }
    [ObservableProperty] public partial string DelegateNote { get; set; } = "";
    [ObservableProperty] public partial string Message { get; private set; } = "";

    /// <summary>Opens the small form under the mail: who to pass it to, and a short note.</summary>
    [RelayCommand]
    private void Delegate()
    {
        if (page.Reader is null)
            return;
        SnoozeOpen = false;
        DelegatePeople.Clear();
        foreach (var person in services.Contacts.List().Where(p => p.Email is not null))
            DelegatePeople.Add(new Choice<Person>(person.Name, person));
        DelegateTo = null;
        DelegateNote = "";
        Message = "";
        DelegateOpen = true;
    }

    /// <summary>Opens the forward, to the person picked with the note on top, as a draft to check and send.</summary>
    [RelayCommand]
    private void SendDelegate()
    {
        if (page.Reader is not { } reader || DelegateTo?.Value is not { Email: { } email } person)
        {
            Message = "Pick who to pass it to.";
            return;
        }
        var first = person.Name.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? person.Name;
        var note = string.IsNullOrWhiteSpace(DelegateNote) ? $"Hi {first},\n\nCould you take this one, please?" : $"Hi {first},\n\n{DelegateNote.Trim()}";
        var waited = waitingOnComposer;
        waitingOnComposer = true;
        if (!reader.ForwardTo(new MailPerson(person.Name, email), note))
        {
            waitingOnComposer = waited;
            Message = reader.CanWrite ? MailReaderViewModel.WritingElsewhereText : "The mail couldn't be opened to forward. Try again once it has loaded.";
            return;
        }
        Visit(reader.Summary);
        DelegateOpen = false;
        Changed();
    }

    [RelayCommand]
    private void CancelDelegate() => DelegateOpen = false;

    [ObservableProperty] public partial bool SnoozeOpen { get; private set; }

    /// <summary>The quick snooze times, as Mail's Snooze button has them.</summary>
    public ObservableCollection<FocusSnoozeChoice> SnoozeChoices { get; } = [];

    [RelayCommand]
    private void Snooze()
    {
        if (page.Reader is null)
            return;
        DelegateOpen = false;
        SnoozeChoices.Clear();
        foreach (var (label, when) in Webignite.Core.Mail.Snooze.Choices(DateTimeOffset.Now, TimeZoneInfo.Local))
            SnoozeChoices.Add(new FocusSnoozeChoice(label, when, this));
        SnoozeOpen = !SnoozeOpen;
    }

    internal async Task SnoozeUntil(DateTimeOffset when)
    {
        if (page.Reader is not { } reader)
            return;
        SnoozeOpen = false;
        await DoneWith(reader, mail => page.SnoozePart.SnoozeUntil(when, mail));
    }

    // Does it, then the next mail comes up. One the server refused stays in front, with why under it.
    private async Task DoneWith(MailReaderViewModel reader, Func<IReadOnlyList<MailSummary>, Task<bool>> act)
    {
        var before = visited.ToList();
        Visit(reader.Summary);
        if (await act(Whole(reader)))
        {
            ShowNext();
            return;
        }
        visited.Clear();
        visited.UnionWith(before);
        Message = page.Status;
        Changed();
    }

    [RelayCommand]
    private async Task Archive()
    {
        if (page.Reader is not { } reader)
            return;
        await DoneWith(reader, page.ArchiveMail);
    }

    [RelayCommand]
    private void Skip() => Next();

    // The open mail, or its whole conversation when the row holds one.
    private IReadOnlyList<MailSummary> Whole(MailReaderViewModel reader) =>
        page.Messages.FirstOrDefault(r => r.Thread.Any(m => MailViewModel.Key(m) == MailViewModel.Key(reader.Summary)))?.Thread ?? [reader.Summary];

    /// <summary>A key pressed while Focus fills the page. Returns whether it was used.</summary>
    public bool HandleKey(string key)
    {
        if (!IsOn)
            return false;
        switch (key)
        {
            case "Escape" when DelegateOpen || SnoozeOpen:
                CloseExtras();
                return true;
            case "Escape":
                Leave();
                return true;
            case "R":
                Press(ReplyCommand);
                return true;
            case "T":
                Press(MakeTaskCommand);
                return true;
            case "D":
                Press(DelegateCommand);
                return true;
            case "S":
                Press(SnoozeCommand);
                return true;
            case "E":
                Press(ArchiveCommand);
                return true;
            case "J" or "Space":
                Press(SkipCommand);
                return true;
            default:
                return false;
        }
    }

    /// <summary>The keys Focus answers to, for the F1 list and the Focus screen.</summary>
    public static IReadOnlyList<(string Keys, string What)> Keys { get; } =
    [
        ("R", "Reply"), ("T", "Make a task"), ("D", "Delegate"), ("S", "Snooze"), ("E", "Archive"), ("J, Space", "Skip"), ("Esc", "Leave Focus"),
    ];

    private static void Press(System.Windows.Input.ICommand command)
    {
        if (command.CanExecute(null))
            command.Execute(null);
    }

    private void Visit(MailSummary mail)
    {
        if (page.Messages.FirstOrDefault(r => r.Thread.Any(m => MailViewModel.Key(m) == MailViewModel.Key(mail))) is { } row)
            visited.Add(MailViewModel.Key(row.Summary));
        visited.Add(MailViewModel.Key(mail));
    }

    /// <summary>The mail in front of you is done with: the next one comes up.</summary>
    private void Next()
    {
        if (page.Reader is { } reader)
            Visit(reader.Summary);
        ShowNext();
    }

    // The first mail in the list not yet gone through; none left shows All done.
    private void ShowNext()
    {
        CloseExtras();
        var next = page.Messages.FirstOrDefault(r => !visited.Contains(MailViewModel.Key(r.Summary)));
        if (next is null)
            page.Reader = null;
        else if (page.Reader is not { } reader || MailViewModel.Key(reader.Summary) != MailViewModel.Key(next.Summary))
            page.Select(next).Forget("Opening the next mail");
        Changed();
    }

    private void CloseExtras()
    {
        DelegateOpen = false;
        SnoozeOpen = false;
        Message = "";
    }

    /// <summary>The reader changed: the screen shows the new mail and count.</summary>
    internal void ReaderChanged() => Changed();

    /// <summary>The mail being written was sent or closed: after a reply or delegate from Focus, the next mail comes up.</summary>
    internal void ComposerChanged()
    {
        OnPropertyChanged(nameof(Showing));
        page.FocusChanged();
        if (IsOn && waitingOnComposer && !page.HasComposer)
        {
            waitingOnComposer = false;
            ShowNext();
        }
    }

    private void Changed()
    {
        OnPropertyChanged(nameof(Reader));
        OnPropertyChanged(nameof(Left));
        OnPropertyChanged(nameof(Progress));
        OnPropertyChanged(nameof(HasMail));
        OnPropertyChanged(nameof(IsDone));
        OnPropertyChanged(nameof(DoneText));
        OnPropertyChanged(nameof(Showing));
        page.FocusChanged();
    }
}

/// <summary>One quick snooze time on the Focus screen.</summary>
public sealed partial class FocusSnoozeChoice(string label, DateTimeOffset when, MailFocusPart focus)
{
    public string Label => label;

    [RelayCommand]
    private Task Pick() => focus.SnoozeUntil(when);
}
