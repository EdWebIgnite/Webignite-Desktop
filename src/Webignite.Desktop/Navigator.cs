using Webignite.Core.Clients;
using Webignite.Core.Documents;
using Webignite.Core.Mail;
using Webignite.Core.Overview;

namespace Webignite.Desktop;

/// <summary>Every page in the sidebar, by name. Jumping to a page uses one of these, never its title.</summary>
public enum Page
{
    Overview, Approvals, Mail,
    Clients, Contacts, Files, Retainers, Renewals,
    Quotes, Invoices, Money, Reports,
    Home, Projects, Notes, Calendar, Planner, Time, MyPages,
    SiteCheck, Crawler, Markup, Pdf,
    Business, Computer, Tools,
    Billing,
    Settings,
    Inbox,
    Diary,
    Studio,
    Domains,
    Lists,
    Briefs,
    FindTime,
}

/// <summary>
/// What Find a time opens with: the people worked for to include (by id), others by name and address, what the meeting
/// is about and how long, and the mail it answers when it came from a request for time.
/// </summary>
public sealed record FindTimeStart
{
    public IReadOnlyList<string> PeopleIds { get; init; } = [];
    public IReadOnlyList<MailPerson> Others { get; init; } = [];
    public string? Title { get; init; }
    public int? Minutes { get; init; }
    public MailSummary? ReplyTo { get; init; }
}

/// <summary>
/// How one page sends the person to another: open a client, a document, a mail, or just a page. The main
/// window wires it up once; before that (tests, screenshots) every call is a quiet no-op. Pages talk to
/// this, never to each other.
/// </summary>
public sealed class Navigator
{
    internal Action<Page>? OpenPage { get; set; }
    internal Action<MailSummary>? OpenMailAction { get; set; }
    internal Action<IReadOnlyList<MailPerson>>? WriteMailAction { get; set; }
    internal Func<OutgoingMail, DraftNote?, Func<IReadOnlyList<MailPerson>, Task>?, Func<OutgoingMail, Task<OutgoingMail>>?, bool>? ComposeMailAction { get; set; }
    internal Action<StoredDocument>? OpenDocumentAction { get; set; }
    internal Action<Client>? OpenClientAction { get; set; }
    internal Action<Client>? OpenClientInNewTabAction { get; set; }
    internal Action<Client>? OpenClientInNewWindowAction { get; set; }
    internal Action<MailSummary>? OpenMailInNewTabAction { get; set; }
    internal Action<MailSummary>? OpenMailInNewWindowAction { get; set; }
    internal Action<string, bool>? OpenFolderAction { get; set; }
    internal Action<string>? ShowFileAction { get; set; }
    internal Action<string>? OpenFolderInNewWindowAction { get; set; }
    internal Action<string>? MarkupPictureAction { get; set; }
    internal Action<string>? OpenSettingsAction { get; set; }
    internal Action? SetupGuideAction { get; set; }
    internal Action<bool>? ScreenshotAction { get; set; }
    internal Action<bool>? RecordAction { get; set; }
    internal Action<IReadOnlyList<string>>? OpenPdfAction { get; set; }
    internal Action<string>? OpenNoteAction { get; set; }
    internal Action<string?, string?>? OpenPersonAction { get; set; }
    internal Action<string>? OpenProjectTaskAction { get; set; }
    internal Action<DateOnly>? OpenDiaryAction { get; set; }
    internal Action<string>? SiteCheckAction { get; set; }
    internal Action<string>? OpenProjectAction { get; set; }
    internal Action<string>? OpenProjectMessagesAction { get; set; }
    internal Action<string, string?>? OpenProjectClientAction { get; set; }
    internal Action? MyTasksAction { get; set; }
    internal Action<string>? EditToDoAction { get; set; }
    internal Action? NewProjectAction { get; set; }
    internal Action<string, string>? ClientNotesAction { get; set; }
    internal Action<string, string>? ProjectNotesAction { get; set; }
    internal Action? QuickNoteAction { get; set; }
    internal Action<ViewModels.ToolKind>? OpenToolAction { get; set; }
    internal Action<Action<string>?>? PickColourAction { get; set; }
    internal Action<string, IReadOnlyList<string>?>? OpenPictureAction { get; set; }
    internal Func<decimal, string, string?>? AddToInvoiceAction { get; set; }

    /// <summary>Shows a page.</summary>
    public void To(Page page) => OpenPage?.Invoke(page);

    /// <summary>Opens a mail on the Mail page.</summary>
    public void Mail(MailSummary mail) => OpenMailAction?.Invoke(mail);

    /// <summary>Starts a new mail to these people on the Mail page.</summary>
    public void WriteMail(IReadOnlyList<MailPerson> to) => WriteMailAction?.Invoke(to);

    /// <summary>
    /// Opens a prepared mail in the Mail page, with a note shown above it. The action runs after it was sent,
    /// given who it went to.
    /// Returns false when another mail with changes is still open.
    /// </summary>
    public bool ComposeMail(OutgoingMail mail, DraftNote? note, Func<IReadOnlyList<MailPerson>, Task>? afterSent,
        Func<OutgoingMail, Task<OutgoingMail>>? beforeSend = null) =>
        ComposeMailAction?.Invoke(mail, note, afterSent, beforeSend) ?? false;

    internal Func<OutgoingMail, byte[]?, MailSummary?, bool>? ComposeAsideAction { get; set; }

    /// <summary>
    /// A mail written from another page than Mail: it opens in a window of its own and the page on screen stays. The Mail
    /// page still holds it, so it is kept and sent as any other. False when another mail is being written.
    /// </summary>
    public bool ComposeAside(OutgoingMail mail, byte[]? source = null, MailSummary? answering = null) => ComposeAsideAction?.Invoke(mail, source, answering) ?? false;

    internal Func<bool>? SendWritingAction { get; set; }

    /// <summary>Presses Send on the mail being written. False when it isn't on its way, e.g. it has a problem, and stays open.</summary>
    public bool SendWriting() => SendWritingAction?.Invoke() ?? false;

    internal Func<bool>? IsWritingAction { get; set; }

    /// <summary>A mail is open and being written, so another can't be opened.</summary>
    public bool IsWriting => IsWritingAction?.Invoke() ?? false;

    internal Func<StoredDocument, Task<string?>>? SendInvoiceAction { get; set; }

    /// <summary>
    /// Opens a draft invoice, makes it final (or approves it in Xero) and mails it, for a person who said yes to all of
    /// that. Returns what happened once it is on its way, or null when it stopped and is left open with the reason.
    /// </summary>
    public Task<string?> SendInvoice(StoredDocument draft) => SendInvoiceAction?.Invoke(draft) ?? Task.FromResult<string?>(null);

    internal Action? ShowWritingAction { get; set; }

    /// <summary>Goes to the mail being written: the Mail page, with the mail's own window brought to the front.</summary>
    public void ShowWriting() => ShowWritingAction?.Invoke();

    /// <summary>Opens a quote or invoice on its own page, e.g. a copy just made.</summary>
    public void Document(StoredDocument stored) => OpenDocumentAction?.Invoke(stored);

    /// <summary>Opens a client's page.</summary>
    public void Client(Client client) => OpenClientAction?.Invoke(client);

    /// <summary>Opens a folder in a Files window of its own.</summary>
    public void FolderInNewWindow(string path) => OpenFolderInNewWindowAction?.Invoke(path);

    /// <summary>Opens a picture in Mark-up, to draw on it.</summary>
    public void Markup(string path) => MarkupPictureAction?.Invoke(path);

    /// <summary>Shows the folder a file is in, in Files, with the file picked: the app's own "Show in folder".</summary>
    public void ShowFile(string path) => ShowFileAction?.Invoke(path);

    /// <summary>Opens a folder in Files, or in a Files tab of its own (Ctrl+click or a middle click on a folder).</summary>
    public void Folder(string path, bool newTab = false) => OpenFolderAction?.Invoke(path, newTab);

    /// <summary>
    /// Freezes the screen to pick a part to grab, then opens it in Mark-up. From a button in the app, the app's
    /// window steps aside first (<paramref name="hideApp"/>); from the shortcut it is left as it is.
    /// </summary>
    public void Screenshot(bool hideApp = true) => ScreenshotAction?.Invoke(hideApp);

    /// <summary>
    /// Freezes the screen for the eyedropper; the colour clicked is copied as its code, e.g. #E8590C, and handed
    /// to <paramref name="picked"/> (the Colours tool), or offered in a note to open in Colours.
    /// </summary>
    public void PickColour(Action<string>? picked = null) => PickColourAction?.Invoke(picked);

    internal Action<string, string>? CompareAction { get; set; }

    /// <summary>Opens Compare on two files or two folders.</summary>
    public void Compare(string left, string right) => CompareAction?.Invoke(left, right);

    internal Action<string>? DuplicatesAction { get; set; }

    /// <summary>Opens the duplicate finder on a folder and starts looking.</summary>
    public void Duplicates(string folder) => DuplicatesAction?.Invoke(folder);

    internal Action<string>? TidyAction { get; set; }

    /// <summary>Opens the folder tidy-up on a folder and looks through it.</summary>
    public void Tidy(string folder) => TidyAction?.Invoke(folder);

    internal Action<string>? LetterAction { get; set; }

    /// <summary>Opens Letters with a new one to this client.</summary>
    public void Letter(string clientId) => LetterAction?.Invoke(clientId);

    internal Action? EditMenuAction { get; set; }

    /// <summary>Opens the menu to choose what is on it.</summary>
    public void EditMenu() => EditMenuAction?.Invoke();

    internal Action? MainToFrontAction { get; set; }

    /// <summary>Brings the main window in front, e.g. of a tool window that just sent something to it.</summary>
    public void MainToFront() => MainToFrontAction?.Invoke();

    internal Action<Action<string>?>? ReadScreenTextAction { get; set; }

    /// <summary>Freezes the screen to pick an area and copy the words in it. They are also handed to <paramref name="read"/> when given.</summary>
    public void ReadScreenText(Action<string>? read = null) => ReadScreenTextAction?.Invoke(read);

    internal Action<Action<string>?, bool>? MeasureScreenAction { get; set; }

    /// <summary>
    /// Freezes the screen to measure something on it. The size is copied, and handed to <paramref name="measured"/>
    /// when given. With <paramref name="stepAside"/> the app's windows get out of the way first, to measure what is
    /// behind them; without, only the ruler's own window does, to measure the app itself.
    /// </summary>
    public void MeasureScreen(Action<string>? measured = null, bool stepAside = true) => MeasureScreenAction?.Invoke(measured, stepAside);

    /// <summary>Shows a picture in Webignite's own viewer, with <paramref name="among"/>, or else the others in its folder, a key away.</summary>
    public void Picture(string path, IReadOnlyList<string>? among = null) => OpenPictureAction?.Invoke(path, among);

    /// <summary>Starts recording part of the screen, or stops the recording under way and opens it in Mark-up.</summary>
    public void Record(bool hideApp = true) => RecordAction?.Invoke(hideApp);

    /// <summary>Opens PDFs (and pictures, as pages) in the PDF tools.</summary>
    public void Pdf(IReadOnlyList<string> paths) => OpenPdfAction?.Invoke(paths);

    /// <summary>
    /// Opens a PDF that isn't a file yet (a mail's attachment) in the PDF tools: it is kept in a temporary folder
    /// until the app closes, and saving asks where it should go.
    /// </summary>
    public void Pdf(string name, byte[] data)
    {
        var folder = Webignite.Services.TemporaryFiles.ForOpening(Path.GetTempPath(), pdf: true);
        var path = Path.Combine(folder, Path.GetFileName(name));
        File.WriteAllBytes(path, data);
        Pdf([path]);
    }

    /// <summary>Opens a note on the Notes page.</summary>
    public void Note(string id) => OpenNoteAction?.Invoke(id);

    /// <summary>Opens a person in Contacts.</summary>
    public void Person(string id) => OpenPersonAction?.Invoke(id, null);

    /// <summary>Opens Site check on a domain or web address and looks the domain over.</summary>
    public void SiteCheck(string address) => SiteCheckAction?.Invoke(address);

    /// <summary>Opens the diary at a day.</summary>
    public void Diary(DateOnly day) => OpenDiaryAction?.Invoke(day);

    internal Action<string>? OpenBriefAction { get; set; }

    /// <summary>Opens Meeting briefs on a meeting's brief.</summary>
    public void Brief(string eventId) => OpenBriefAction?.Invoke(eventId);

    internal Action<FindTimeStart>? FindTimeAction { get; set; }

    /// <summary>Opens Find a time with these people (and the request it answers) filled in.</summary>
    public void FindTime(FindTimeStart start) => FindTimeAction?.Invoke(start);

    internal Action<string>? OpenPersonListAction { get; set; }

    /// <summary>Opens Lists on one person's list, by their id.</summary>
    public void PersonList(string personId) => OpenPersonListAction?.Invoke(personId);

    internal Action? OpenCardsAction { get; set; }

    /// <summary>Opens Money on its Cards tab: the cards, budgets and receipts to get in.</summary>
    public void Cards() => OpenCardsAction?.Invoke();

    internal Action<string>? MailSearchAction { get; set; }

    /// <summary>Opens Mail with a search typed in: a supplier's name, a client's address or domain.</summary>
    public void MailSearch(string text) => MailSearchAction?.Invoke(text);

    internal Action<string>? MailGroupAction { get; set; }

    /// <summary>Opens Mail at one category or sorting group (its keyword): its mail from every mailbox.</summary>
    public void MailGroup(string keyword) => MailGroupAction?.Invoke(keyword);

    internal Action<Client, DocumentKind>? NewDocumentForAction { get; set; }

    /// <summary>Opens a client's page with a new quote or invoice for them started, a draft until it is sent.</summary>
    public void NewDocumentFor(Client client, DocumentKind kind) => NewDocumentForAction?.Invoke(client, kind);

    internal Action<string>? ReadPictureTextAction { get; set; }

    /// <summary>Reads the words in a picture file and shows them in Text from the screen, copied (Windows only).</summary>
    public void ReadPictureText(string path) => ReadPictureTextAction?.Invoke(path);

    internal Action<DateOnly>? OpenMoneyMonthAction { get; set; }

    /// <summary>Opens Money on a month.</summary>
    public void MoneyMonth(DateOnly month) => OpenMoneyMonthAction?.Invoke(month);

    /// <summary>
    /// Opens what one of the sweep's finds is about: the task, the diary at that day, the cards (a budget,
    /// a receipt, a spend on the wrong company), or the invoices.
    /// </summary>
    public void Alert(Webignite.Core.Alerts.SweepAlert alert)
    {
        var link = Webignite.Core.Alerts.Sweeps.Link(alert);
        switch (alert.Kind)
        {
            case Webignite.Core.Alerts.AlertKind.Renewal:
                To(Page.Renewals);
                break;
            case Webignite.Core.Alerts.AlertKind.Task or Webignite.Core.Alerts.AlertKind.Waiting when link.Id is { } task:
                ProjectTask(task);
                break;
            case Webignite.Core.Alerts.AlertKind.Diary when link.Day is { } day:
                Diary(day);
                break;
            case Webignite.Core.Alerts.AlertKind.Budget or Webignite.Core.Alerts.AlertKind.WrongCompany or Webignite.Core.Alerts.AlertKind.Receipt:
                Cards();
                break;
            case Webignite.Core.Alerts.AlertKind.Invoice:
                To(Page.Invoices);
                break;
            case Webignite.Core.Alerts.AlertKind.Birthday when link.Id is { } person:
                Person(person);
                break;
            case Webignite.Core.Alerts.AlertKind.Diary:
                To(Page.Calendar);
                break;
            default:
                To(Page.Projects);
                break;
        }
    }

    /// <summary>Opens a task on the Projects page, beside its project.</summary>
    public void ProjectTask(string id) => OpenProjectTaskAction?.Invoke(id);

    /// <summary>Opens a project on the Projects page.</summary>
    public void Project(string id) => OpenProjectAction?.Invoke(id);

    /// <summary>Opens a project's Messages tab on the Projects page.</summary>
    public void ProjectMessages(string id) => OpenProjectMessagesAction?.Invoke(id);

    /// <summary>Opens a project's Client tab on the Projects page.</summary>
    public void ProjectClient(string id, string? sessionId = null) => OpenProjectClientAction?.Invoke(id, sessionId);

    /// <summary>Shows My tasks on the Projects page.</summary>
    public void MyTasks() => MyTasksAction?.Invoke();

    /// <summary>Opens a to-do's details, time and reminder in the tasks drawer.</summary>
    public void EditToDo(string id) => EditToDoAction?.Invoke(id);

    /// <summary>Makes a new project and opens it, ready to be named.</summary>
    public void NewProject() => NewProjectAction?.Invoke();

    /// <summary>A new person in Contacts, already with this client.</summary>
    public void NewPerson(string clientId) => OpenPersonAction?.Invoke(null, clientId);

    /// <summary>Shows the notes about a client on the Notes page.</summary>
    public void ClientNotes(string clientId, string clientName) => ClientNotesAction?.Invoke(clientId, clientName);

    /// <summary>Shows the notes about a project on the Notes page.</summary>
    public void ProjectNotes(string projectId, string projectName) => ProjectNotesAction?.Invoke(projectId, projectName);

    /// <summary>Opens the tool that lays out quotes and invoices, showing this kind.</summary>
    public void Design(Webignite.Core.Documents.DocumentKind kind) => DesignAction?.Invoke(kind);

    internal Action<Webignite.Core.Documents.DocumentKind>? DesignAction { get; set; }

    /// <summary>Opens a small tool (the calculator, the QR codes) in a window of its own.</summary>
    public void Tool(ViewModels.ToolKind kind) => OpenToolAction?.Invoke(kind);

    internal Func<string, bool>? IsOnMenusAsked { get; set; }
    internal Action<string, bool>? ShowOnMenusAction { get; set; }

    /// <summary>Whether a page or tool (by its menu key) shows on the menus: a tool pinned on the Tools page does.</summary>
    public bool IsOnMenus(string key) => IsOnMenusAsked?.Invoke(key) == true;

    /// <summary>Pins a page or tool to the menus, or takes it off again. The Tools page's pin does this.</summary>
    public void ShowOnMenus(string key, bool show) => ShowOnMenusAction?.Invoke(key, show);

    internal Action? OpenChatAction { get; set; }

    /// <summary>Opens the chat with your partner, or brings it forward.</summary>
    public void Chat() => OpenChatAction?.Invoke();

    internal Action? ToggleChatAction { get; set; }

    /// <summary>The Chat button: opens the chat, and closes it again when it is already open.</summary>
    public void ToggleChat() => ToggleChatAction?.Invoke();

    /// <summary>The small quick-note box, as from the shortcut.</summary>
    public void QuickNote() => QuickNoteAction?.Invoke();

    internal Action<Webignite.Core.Tasks.TaskStart, Action<ViewModels.NewTaskSaved>?, Action?>? NewTaskAction { get; set; }

    /// <summary>
    /// The New task panel, over the window in front, filled in from <paramref name="start"/>: the person sees where
    /// it will go and can change it before it is saved. <paramref name="saved"/> hears about it once it is, and
    /// <paramref name="undone"/> if Ctrl+Z takes it back.
    /// </summary>
    public void NewTask(Webignite.Core.Tasks.TaskStart start, Action<ViewModels.NewTaskSaved>? saved = null, Action? undone = null) =>
        NewTaskAction?.Invoke(start, saved, undone);

    /// <summary>Starts the setup guide again.</summary>
    public void SetupGuide() => SetupGuideAction?.Invoke();

    /// <summary>Opens Settings at a section, by its key (e.g. "files").</summary>
    public void Settings(string section) => OpenSettingsAction?.Invoke(section);

    /// <summary>Opens a client in a window of its own.</summary>
    public void ClientInNewWindow(Client client) => OpenClientInNewWindowAction?.Invoke(client);

    /// <summary>Opens a client in a tab of its own (Ctrl+click or a middle click on the client).</summary>
    public void ClientInNewTab(Client client) => OpenClientInNewTabAction?.Invoke(client);

    /// <summary>Opens a mail in a Mail window of its own, e.g. to read it on the other screen.</summary>
    public void MailInNewWindow(MailSummary mail) => OpenMailInNewWindowAction?.Invoke(mail);

    /// <summary>Opens a mail in a Mail tab of its own (a middle click on the mail).</summary>
    public void MailInNewTab(MailSummary mail) => OpenMailInNewTabAction?.Invoke(mail);

    /// <summary>Puts an amount on the invoice being edited, or a new one, and opens it. Returns a problem, or null.</summary>
    public string? AddToInvoice(decimal amount, string description) => AddToInvoiceAction?.Invoke(amount, description);

    /// <summary>Opens what a morning summary line points at: a mail, or its page.</summary>
    public void Summary(SummaryTarget target, MailSummary? mail)
    {
        if (target == SummaryTarget.Mail && mail is not null)
            Mail(mail);
        else
            To(PageFor(target));
    }

    public static Page PageFor(SummaryTarget target) => target switch
    {
        SummaryTarget.Invoices => Page.Invoices,
        SummaryTarget.Approvals => Page.Approvals,
        SummaryTarget.Mail => Page.Mail,
        SummaryTarget.Renewals => Page.Renewals,
        SummaryTarget.Money => Page.Money,
        SummaryTarget.Clients => Page.Clients,
        SummaryTarget.SiteCheck => Page.SiteCheck,
        _ => Page.Settings,
    };
}

/// <summary>What is said above a prepared mail as it opens: something to know, or in red something to put right before it is sent.</summary>
public sealed record DraftNote(string Text, bool IsProblem);
