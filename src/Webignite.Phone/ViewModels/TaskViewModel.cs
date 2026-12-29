using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core;
using Webignite.Core.Clients;
using Webignite.Core.Documents;
using Webignite.Core.Phone;
using Webignite.Core.Projects;

namespace Webignite.Phone.ViewModels;

/// <summary>
/// One of my tasks as the PC sent it: when it's due, where it's from, who it waits on, its notes, and the client or
/// quote or invoice it's about, a tap away. It can be ticked off, moved to another day, changed or deleted; my PC does it too.
/// </summary>
public sealed partial class TaskViewModel(PhoneShell shell, string lineId) : PhonePage(shell)
{
    public MyWorkLine? Line { get; private set; }

    public override object? Shows => lineId;

    public override string Title => Line?.Todo == true ? "To-do" : "Task";

    public override string? Subtitle => Line is { Todo: false, Where: { Length: > 0 } where } ? where : null;

    public string Name => Line?.Title ?? "";

    /// <summary>"Due today at 14:00", "Due Friday", or "No due date".</summary>
    public string Due { get; private set; } = "";

    public bool IsOverdue { get; private set; }

    public bool IsHigh => Line?.Priority == TaskPriority.High;

    public string Waiting { get; private set; } = "";
    public bool HasWaiting => Waiting.Length > 0;

    public string Notes => Line?.Notes ?? "";
    public bool HasNotes => Notes.Length > 0;

    /// <summary>The customer a to-do names, when no client on the phone matches it.</summary>
    public string Customer { get; private set; } = "";
    public bool HasCustomer => Customer.Length > 0;

    public string ClientName => client?.Name ?? "";
    public bool HasClient => client is not null;

    public string DocumentName { get; private set; } = "";
    public bool HasDocument => document is not null;

    public bool CanChange => Line is not null && Services.CanChange;

    /// <summary>Delete was tapped: it asks first.</summary>
    [ObservableProperty] public partial bool AskingToDelete { get; private set; }

    private Client? client;
    private StoredDocument? document;

    /// <summary>The last reading; the tests wait for it.</summary>
    internal Task Reading { get; private set; } = Task.CompletedTask;

    private int reading;

    public override Task ShownAsync() => Reading = ReadAsync();

    // Read away from the thread that draws the screen, which is free to bring the page in meanwhile: the tasks and the
    // clients are unlocked for it.
    private async Task ReadAsync()
    {
        var mine = ++reading;
        (MyWorkLine? Line, IReadOnlyList<Client> Clients, StoredDocument? Document) read = await Task.Run(() =>
        {
            var found = Services.MyWork()?.Lines.FirstOrDefault(l => l.Id == lineId);
            return (found, found is null ? [] : Services.Store.ListClients(), found?.DocumentId is { } id ? Services.Store.Get(id) : null);
        });
        // A newer reading is on its way.
        if (mine != reading)
            return;
        Line = read.Line;
        if (Line is not { } line)
        {
            Say("This is done, or no longer on the PC.", problem: true);
            OnPropertyChanged(string.Empty);
            return;
        }
        var today = DateOnly.FromDateTime(Services.Now.DateTime);
        Due = line.Due is { } due
            ? "Due " + TaskEditViewModel.Lower(ProjectRules.DueLabel(due, today)) + (line.DueTime is { } time ? " at " + time.ToString("t", CultureInfo.CurrentCulture) : "")
            : "No due date";
        IsOverdue = line.Due < today;
        Waiting = MyWorkCopies.WaitingLine(line, today) ?? "";
        var clients = read.Clients;
        client = line.ClientId is { } clientId ? clients.FirstOrDefault(c => c.Id == clientId)
            : line.Customer is { } named ? ClientDirectory.Find(clients, named) : null;
        Customer = client is null ? line.Customer ?? "" : "";
        document = read.Document;
        DocumentName = document is null ? ""
            : (document.Document.Kind == DocumentKind.Quote ? "Quote " : "Invoice ") + (OwnInvoicing.NumberOf(document) is { Length: > 0 } n ? n : "draft");
        OnPropertyChanged(string.Empty);
    }

    internal static PhoneChange Done(MyWorkLine line, DateTimeOffset now) => new()
    {
        Id = PhoneChange.NewId(), At = now, Kind = PhoneChangeKind.TaskDone, Target = line.Id, Name = line.Title,
    };

    [RelayCommand]
    private void Tick()
    {
        if (Line is not { } line)
            return;
        Shell.Back();
        Shell.Change(Done(line, Services.Clock.GetUtcNow()), $"Ticked off {line.Title}");
    }

    /// <summary>Tomorrow or next week, at the time it had.</summary>
    [RelayCommand]
    private void Move(string to)
    {
        if (Line is not { } line)
            return;
        var today = DateOnly.FromDateTime(Services.Now.DateTime);
        var day = to switch
        {
            "today" => today,
            "tomorrow" => today.AddDays(1),
            // The coming Monday, as "next week" typed in the add box and on the PC, wherever the phone's week starts.
            _ => TaskTyping.NextWeekday(today, DayOfWeek.Monday),
        };
        if (line.Due == day)
            return;
        Shell.Change(new PhoneChange
        {
            Id = PhoneChange.NewId(), At = Services.Clock.GetUtcNow(), Kind = PhoneChangeKind.TaskEdit, Target = line.Id, Name = line.Title,
            Sets = PhoneFields.When, Day = day, Time = line.DueTime,
        }, "Moved to " + TaskEditViewModel.Lower(ProjectRules.DueLabel(day, today)) + ".");
    }

    [RelayCommand]
    private void Edit()
    {
        if (Line is { } line)
            Shell.Go(new TaskEditViewModel(Shell, line));
    }

    [RelayCommand]
    private void Delete() => AskingToDelete = true;

    [RelayCommand]
    private void KeepIt() => AskingToDelete = false;

    [RelayCommand]
    private void ConfirmDelete()
    {
        if (Line is not { } line)
            return;
        Shell.Back();
        Shell.Change(new PhoneChange
        {
            Id = PhoneChange.NewId(), At = Services.Clock.GetUtcNow(), Kind = PhoneChangeKind.TaskDelete, Target = line.Id, Name = line.Title,
        }, $"Deleted {line.Title}");
    }

    [RelayCommand]
    private void OpenClient()
    {
        if (client is not null)
            Shell.Go(new ClientViewModel(Shell, client.Id));
    }

    [RelayCommand]
    private void OpenDocument()
    {
        if (document is not null)
            Shell.Go(new DocumentViewModel(Shell, document.Id));
    }
}
