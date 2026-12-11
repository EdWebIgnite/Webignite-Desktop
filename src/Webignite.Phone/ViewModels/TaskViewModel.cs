using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Clients;
using Webignite.Core.Documents;
using Webignite.Core.Projects;

namespace Webignite.Phone.ViewModels;

/// <summary>
/// One of my tasks as the PC sent it: when it's due, where it's from, who it waits on, its notes, and the client or
/// quote or invoice it's about, a tap away. Only to read: ticking it off and changing it stay on the PC.
/// </summary>
public sealed partial class TaskViewModel(PhoneShell shell, string lineId) : PhonePage(shell)
{
    public MyWorkLine? Line { get; private set; }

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

    private Client? client;
    private StoredDocument? document;

    public override Task ShownAsync()
    {
        Line = Services.MyWork()?.Lines.FirstOrDefault(l => l.Id == lineId);
        if (Line is not { } line)
        {
            Say("This is done, or no longer on the PC.", problem: true);
            OnPropertyChanged(string.Empty);
            return Task.CompletedTask;
        }
        var today = DateOnly.FromDateTime(Services.Now.DateTime);
        Due = line.Due is { } due
            ? "Due " + Lower(ProjectRules.DueLabel(due, today)) + (line.DueTime is { } time ? " at " + time.ToString("t", CultureInfo.CurrentCulture) : "")
            : "No due date";
        IsOverdue = line.Due < today;
        Waiting = MyWorkCopies.WaitingLine(line, today) ?? "";
        var clients = Services.Store.ListClients();
        client = line.ClientId is { } clientId ? clients.FirstOrDefault(c => c.Id == clientId)
            : line.Customer is { } named ? ClientDirectory.Find(clients, named) : null;
        Customer = client is null ? line.Customer ?? "" : "";
        document = line.DocumentId is { } documentId ? Services.Store.Get(documentId) : null;
        DocumentName = document is null ? ""
            : (document.Document.Kind == DocumentKind.Quote ? "Quote " : "Invoice ") + (OwnInvoicing.NumberOf(document) is { Length: > 0 } n ? n : "draft");
        OnPropertyChanged(string.Empty);
        return Task.CompletedTask;
    }

    // "Today" reads "Due today"; a day's name or a date stays as it is.
    private static string Lower(string label) => label is "Today" or "Tomorrow" or "Yesterday" ? label.ToLowerInvariant() : label;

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
