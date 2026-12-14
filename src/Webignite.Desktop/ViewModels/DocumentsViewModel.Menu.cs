using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Documents;
using Webignite.Core.Xero;

namespace Webignite.Desktop.ViewModels;

// The right-click menu on a quote or invoice in the list: open it, copy it, make an invoice from a quote, open
// it in Xero, start the email, open the client, copy the number. Each opens the document first, then does what
// its own buttons do, so the same checks apply.
public partial class DocumentsViewModel
{
    /// <summary>Puts text on the clipboard; the view hands this in.</summary>
    public Func<string, Task>? CopyText { get; set; }

    private DocumentEditorViewModel? OpenRow(DocumentRow row)
    {
        Open(row);
        return Editor;
    }

    /// <summary>Deletes a quote or invoice, payments and all (one in Xero from Ignis only); the note that follows puts it back.</summary>
    [RelayCommand]
    private void DeleteRow(DocumentRow row) => Delete(row.Stored.Id);

    internal void Delete(string id)
    {
        if (services.Documents.Delete(id, out var problem) is not { } gone)
        {
            if (problem is not null)
                services.ShowNote?.Invoke("It can't be deleted here", problem, null);
            Refresh();
            return;
        }
        Refresh();
        var what = gone.Document.Document.Kind == DocumentKind.Quote ? "quote" : "invoice";
        var which = (OwnInvoicing.NumberOf(gone.Document) ?? gone.Document.Xero.Number ?? gone.Document.FromXero?.Number) is { Length: > 0 } number ? " " + number
            : string.IsNullOrWhiteSpace(gone.Document.Document.Customer.Name) ? "" : " for " + gone.Document.Document.Customer.Name;
        var xero = XeroLeftOuts.IdsOf(gone.Document).Count > 0 ? " from Ignis. Xero still has it" : "";
        services.OfferUndo($"Deleted the {what}{which}{xero}", () =>
        {
            services.Documents.Restore(gone);
            Refresh();
        });
    }

    /// <summary>
    /// The yes to voiding one made final here, from the list's menu: the view asks the same question as the open
    /// invoice's Void button first, and only its yes runs this. Xero isn't touched.
    /// </summary>
    [RelayCommand]
    private void VoidRow(DocumentRow row)
    {
        var all = services.Documents.List(DocumentKind.Invoice);
        if (services.Documents.Get(row.Stored.Id) is not { } now || !OwnInvoicing.CanVoid(now))
        {
            services.ShowNote?.Invoke("It can't be voided", "It has been paid, credited or voided meanwhile. Open it to see.", null);
            Refresh();
            return;
        }
        if (Deposits.Locked(now, all) is { } locked)
        {
            services.ShowNote?.Invoke("It can't be voided", locked, null);
            return;
        }
        services.Documents.Change(now.Id, s => OwnInvoicing.Void(s, DateTimeOffset.Now));
        Refresh();
    }

    [RelayCommand]
    private void MakeCopyOf(DocumentRow row) => OpenRow(row)?.CopyCommand.Execute(null);

    [RelayCommand]
    private void MakeInvoiceFrom(DocumentRow row) => OpenRow(row)?.MakeInvoiceCommand.Execute(null);

    [RelayCommand]
    private Task OpenInXeroFor(DocumentRow row) => OpenRow(row)?.OpenInXeroCommand.ExecuteAsync(null) ?? Task.CompletedTask;

    [RelayCommand]
    private Task EmailFrom(DocumentRow row) => OpenRow(row)?.StartEmailCommand.ExecuteAsync(null) ?? Task.CompletedTask;

    /// <summary>A draft made in Webignite: opened and made final, then its mail opens, as the editor's own button does.</summary>
    [RelayCommand]
    private Task IssueAndEmailFrom(DocumentRow row) => OpenRow(row)?.IssueCommand.ExecuteAsync(null) ?? Task.CompletedTask;

    [RelayCommand]
    private void OpenClientOf(DocumentRow row)
    {
        if (services.Clients.Find(row.CustomerName) is { } client)
            services.Go.Client(client);
    }

    /// <summary>A reminder for an overdue invoice, drafted in Mail (<see cref="Chasing"/>); nothing goes until Send.</summary>
    [RelayCommand]
    private async Task ChaseFor(DocumentRow row)
    {
        var (message, problem) = await Chasing.DraftAsync(services, services.Documents.Get(row.Stored.Id) ?? row.Stored);
        if (message is not null)
            services.ShowNote?.Invoke(problem ? "Couldn't draft the reminder" : "Nothing to chase", message, null);
        Refresh();
    }

    /// <summary>A new mail to the client, to the address quotes or statements go to when one is set.</summary>
    [RelayCommand]
    private void WriteToClient(DocumentRow row)
    {
        var address = services.Contacts.AddressFor(row.CustomerName, row.IsQuote ? Webignite.Core.Clients.MailFor.Quotes : Webignite.Core.Clients.MailFor.Statements)
            ?? services.Clients.Find(row.CustomerName)?.Email;
        if (address is { Length: > 0 })
            services.Go.WriteMail(Webignite.Core.Mail.Recipients.Parse(address).People);
        else
            services.ShowNote?.Invoke("No address", $"{row.Customer} has no email address yet. Add one on their page.", null);
    }

    /// <summary>Opens the invoice at its payment pane; the payment is only recorded from Record payment there.</summary>
    [RelayCommand]
    private Task RecordPaymentFor(DocumentRow row) => OpenRow(row) is { CanRecordPayment: true } editor ? editor.StartPaymentCommand.ExecuteAsync(null) : Task.CompletedTask;

    [RelayCommand]
    private Task CopyNumber(DocumentRow row) =>
        OwnInvoicing.NumberOf(row.Stored) is { Length: > 0 } number && CopyText is { } copy ? copy(number) : Task.CompletedTask;
}
