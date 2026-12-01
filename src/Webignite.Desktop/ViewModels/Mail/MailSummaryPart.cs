using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Mail;

namespace Webignite.Desktop.ViewModels;

/// <summary>
/// Summarise this conversation: a few lines about the open conversation (who wants what, what was agreed, what is
/// still open, the dates), worked out on this PC by <see cref="ThreadSummaries"/> and shown above the mail, with Copy
/// and Draft a brief to each person worked for (a draft in Mail through services.Drafts; nothing is sent). The app has
/// no assistant of its own to call, so a better summary comes from Claude through the connector's thread_summary_request.
/// </summary>
public sealed partial class MailSummaryPart(AppServices services, MailViewModel page) : ViewModelBase
{
    /// <summary>The panel above the mail, or null so nothing is built.</summary>
    [ObservableProperty] public partial ThreadSummaryCard? Card { get; private set; }

    [ObservableProperty] public partial bool IsWorking { get; private set; }

    /// <summary>Done once the summary is worked out, for tests and the screenshot tool.</summary>
    public Task Working { get; private set; } = Task.CompletedTask;

    /// <summary>Summarises the conversation open in the reader.</summary>
    [RelayCommand]
    public Task Summarise()
    {
        if (page.Reader is not { } reader || reader.Thread.Count == 0)
            return Task.CompletedTask;
        Working = SummariseAsync(reader);
        return Working;
    }

    private async Task SummariseAsync(MailReaderViewModel reader)
    {
        IsWorking = true;
        try
        {
            var thread = reader.Thread;
            var account = reader.Account;
            var messages = new List<ThreadMessage>();
            foreach (var mail in thread)
            {
                byte[] mime;
                try
                {
                    mime = await services.Mail.GetMessageAsync(account, mail.Folder, mail.Uid);
                }
                catch (Webignite.Mail.MailException)
                {
                    messages.Add(new ThreadMessage(mail.From?.Name, mail.From?.Address ?? "", mail.Date, mail.Preview));
                    continue;
                }
                var text = await Task.Run(() => Webignite.Mail.MailReader.Text(Webignite.Mail.MailReader.Parse(mime)));
                messages.Add(new ThreadMessage(mail.From?.Name, mail.From?.Address ?? "", mail.Date, text));
            }
            var own = page.Accounts.Select(a => a.Address);
            var summary = ThreadSummaries.Summarise(messages, own, Webignite.Core.Tasks.DueFromText.DayFirst(CultureInfo.CurrentCulture.DateTimeFormat.ShortDatePattern));
            if (page.Reader == reader)
                Card = new ThreadSummaryCard(services, this, summary, reader.Subject);
        }
        finally
        {
            IsWorking = false;
        }
    }

    [RelayCommand]
    internal void Close() => Card = null;

    internal Task Copy(string text) => page.CopyText?.Invoke(text) ?? Task.CompletedTask;
}

/// <summary>The summary shown above the mail: its lines, Copy, and Draft a brief to each person worked for.</summary>
public sealed partial class ThreadSummaryCard : ObservableObject
{
    private readonly AppServices services;
    private readonly MailSummaryPart part;

    public ThreadSummaryCard(AppServices services, MailSummaryPart part, ThreadSummary summary, string subject)
    {
        this.services = services;
        this.part = part;
        Summary = summary;
        Subject = subject;
        Text = ThreadSummaries.Text(summary);
        Briefs = [.. services.Team().People.Where(p => !p.Family).Select(p => new BriefTarget(p.Name, this))];
    }

    public ThreadSummary Summary { get; }
    public string Subject { get; }

    /// <summary>The few lines, as plain text.</summary>
    public string Text { get; }

    /// <summary>"Draft a brief to Sam", one for each person worked for.</summary>
    public IReadOnlyList<BriefTarget> Briefs { get; }

    public string Note => "Worked out on this PC from the mail. Claude can write a fuller one when connected.";

    [ObservableProperty] public partial string Message { get; private set; } = "";

    [RelayCommand]
    private async Task Copy()
    {
        await part.Copy(Text);
        Message = "Copied.";
    }

    [RelayCommand]
    private void Close() => part.Close();

    /// <summary>Opens a short mail to one of the people worked for with the summary in it. Nothing is sent until Send.</summary>
    internal void DraftBrief(string name)
    {
        if (services.Drafts.EverydayMailbox is not { } mailbox)
        {
            Message = MailDrafts.NoMailbox;
            return;
        }
        var person = services.Contacts.List().FirstOrDefault(c => c.Name.StartsWith(name, StringComparison.OrdinalIgnoreCase));
        var (subject, body) = ThreadSummaries.Brief(Summary, Subject, person?.Name ?? name);
        var opened = services.Drafts.Open(new MailDraft(mailbox, person?.Email, subject, body)
        {
            Note = "A summary of the conversation, worked out from the mail. Read it through before you send it.",
            NoAddress = $"Type {name}'s address in To.",
        });
        Message = opened ? $"The brief to {name} is open in Mail. Nothing goes until you click Send." : MailDrafts.AnotherOpen;
    }
}

/// <summary>One person a brief can go to.</summary>
public sealed partial class BriefTarget(string name, ThreadSummaryCard card)
{
    public string Label => $"Draft a brief to {name}";

    [RelayCommand]
    private void Draft() => card.DraftBrief(name);
}
