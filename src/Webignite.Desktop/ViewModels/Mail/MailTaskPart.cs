using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Clients;
using Webignite.Core.Mail;
using Webignite.Core.Tasks;

namespace Webignite.Desktop.ViewModels;

/// <summary>
/// Tasks made from a mail (Make a task, Make a task in a project, Focus's Make a task), through the New task panel:
/// named after the mail, due on the day the mail asks for ("by Friday", "before the 12th", <see cref="DueFromText"/>,
/// counted from the mail's date), and going where the panel shows. Once added, a small line on the Mail page says
/// where it went and shows its due date to change or clear until the next mail is opened.
/// </summary>
public sealed partial class MailTaskPart(AppServices services, MailViewModel page) : ViewModelBase
{
    private string? taskId;
    private bool inProject;
    private bool showing;

    /// <summary>"Added Kitchen supplier to My tasks, due Friday 5 Dec."</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAdded))]
    public partial string Added { get; private set; } = "";

    public bool HasAdded => Added.Length > 0;

    /// <summary>The task's due day, to change here; changing it changes the task as stored now.</summary>
    [ObservableProperty] public partial DateTime? Due { get; set; }

    partial void OnDueChanged(DateTime? value)
    {
        if (showing || taskId is null)
            return;
        var day = value is { } d ? DateOnly.FromDateTime(d) : (DateOnly?)null;
        if (inProject)
            services.Projects.ChangeTask(taskId, t => t with { Due = day, DueTime = day is null ? null : t.DueTime });
        else
        {
            services.Store.ChangeTask(taskId, t => t with { Due = day, DueTime = day is null ? null : t.DueTime });
            services.AreasChanged?.Invoke(["todos"]);
        }
    }

    /// <summary>The due date a mail asks for, from its subject and newest words, read in the PC's own day and month order.</summary>
    internal DueFound? DueOf(MailSummary mail) =>
        DueFromText.FromMail(mail.Subject, BodyOf(mail), DateOnly.FromDateTime(mail.Date.LocalDateTime),
            DueFromText.DayFirst(CultureInfo.CurrentCulture.DateTimeFormat.ShortDatePattern));

    // The words of the mail: from the reader when it is open, else from the copy kept on this PC.
    private string BodyOf(MailSummary mail)
    {
        if (page.Reader is { } reader && MailViewModel.Key(reader.Summary) == MailViewModel.Key(mail) && reader.BodyText.Length > 0)
            return reader.BodyText;
        try
        {
            return services.Store.GetMailBody(mail.AccountId, mail.Folder, mail.Uid) is { } mime
                ? Webignite.Mail.MailReader.Text(Webignite.Mail.MailReader.Parse(mime)) : mail.Preview;
        }
        catch (Webignite.Mail.MailException)
        {
            return mail.Preview;
        }
    }

    /// <summary>"due Friday 5 Dec", in the PC's own words for the day.</summary>
    internal static string DueWords(DateOnly due) => "due " + due.ToString("dddd d MMM", CultureInfo.CurrentCulture);

    /// <summary>
    /// What the New task panel opens with for a mail: named after it, due when it asks, about its sender's client,
    /// and in <paramref name="projectId"/> when one was picked from the menu (else the client's own project, or My
    /// tasks; <see cref="NewTasks.Suggest"/>).
    /// </summary>
    internal TaskStart StartFor(MailSummary mail, string? projectId = null)
    {
        var client = ClientMail.For(services.Clients.List(), mail.From?.Address);
        var subject = string.IsNullOrWhiteSpace(mail.Subject) ? "(no subject)" : mail.Subject.Trim();
        var due = DueOf(mail);
        var from = mail.From?.Display ?? "someone";
        return new TaskStart
        {
            Title = subject,
            Notes = $"Mail from {from}, {mail.Date.ToLocalTime():d MMM yyyy HH:mm}: \"{subject}\"."
                + (due is { } d ? $" It asks for it \"{d.Phrase}\"." : ""),
            Due = due?.Due,
            ClientId = client?.Id,
            Customer = client?.Name,
            Mail = Webignite.Core.Projects.TaskMail.Of(mail),
            ProjectId = projectId,
            From = $"From a mail from {from}" + (due is { } found ? $", which asks for it \"{found.Phrase}\"" : ""),
        };
    }

    /// <summary>
    /// Opens the New task panel for a mail. Once it's added, a line on the Mail page shows where it went and its due
    /// date to change, and <paramref name="added"/> hears of it (Focus moves on to the next mail then).
    /// </summary>
    internal void Ask(MailSummary mail, string? projectId = null, Action? added = null) =>
        services.Go.NewTask(StartFor(mail, projectId), saved =>
        {
            Show(saved.Id, saved.InProject, saved.Said, saved.Due);
            added?.Invoke();
        }, Close);

    private void Show(string id, bool project, string added, DateOnly? due)
    {
        showing = true;
        taskId = id;
        inProject = project;
        Due = due?.ToDateTime(TimeOnly.MinValue);
        Added = added + ".";
        showing = false;
    }

    /// <summary>The line goes: closed, or another mail opened.</summary>
    [RelayCommand]
    internal void Close()
    {
        showing = true;
        taskId = null;
        Added = "";
        Due = null;
        showing = false;
    }
}
