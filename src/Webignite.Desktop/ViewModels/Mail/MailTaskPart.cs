using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Clients;
using Webignite.Core.Mail;
using Webignite.Core.Tasks;

namespace Webignite.Desktop.ViewModels;

/// <summary>
/// Tasks made from a mail (Make a task of it, Make a task in a project, Focus's Make a task): named after the mail,
/// due on the day the mail asks for ("by Friday", "before the 12th", <see cref="DueFromText"/>, counted from the mail's
/// date). The note says what was found with Undo, and a small line on the Mail page shows the task's due date to
/// change or clear until the next mail is opened.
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
            services.Projects.ChangeTask(taskId, t => t with { Due = day });
        else
        {
            services.Store.ChangeTask(taskId, t => t with { Due = day });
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
        return services.Store.GetMailBody(mail.AccountId, mail.Folder, mail.Uid) is { } mime
            ? Webignite.Mail.MailReader.Text(Webignite.Mail.MailReader.Parse(mime)) : mail.Preview;
    }

    /// <summary>"due Friday 5 Dec", in the PC's own words for the day.</summary>
    internal static string DueWords(DateOnly due) => "due " + due.ToString("dddd d MMM", CultureInfo.CurrentCulture);

    /// <summary>A to-do in My tasks to deal with the mail, naming who it's from and their client, due when it asks.</summary>
    internal TaskItem MakeTodo(MailSummary mail)
    {
        var client = ClientMail.For(services.Clients.List(), mail.From?.Address);
        var subject = string.IsNullOrWhiteSpace(mail.Subject) ? "(no subject)" : mail.Subject;
        var due = DueOf(mail);
        var made = services.Store.SaveTask(new TaskItem
        {
            Id = TaskItem.NewId(),
            Title = subject,
            Notes = $"Mail from {mail.From?.Display ?? "someone"}, {mail.Date.ToLocalTime():d MMM yyyy HH:mm}: \"{subject}\"."
                + (due is { } d ? $" It asks for it \"{d.Phrase}\"." : ""),
            Customer = client?.Name,
            Due = due?.Due,
            Created = DateTimeOffset.UtcNow,
        });
        services.AreasChanged?.Invoke(["todos"]);
        Show(made.Id, false, $"Added {subject} to My tasks", made.Due);
        services.OfferUndo(Said($"Added {subject} to My tasks", made.Due), () =>
        {
            services.Store.DeleteTask(made.Id);
            services.AreasChanged?.Invoke(["todos"]);
            Gone(made.Id);
        });
        return made;
    }

    /// <summary>A task in a project, named after the mail and linked to it, given to me, due when it asks.</summary>
    internal void AddToProject(MailSummary mail, Webignite.Core.Projects.Project project)
    {
        var client = ClientMail.For(services.Clients.List(), mail.From?.Address);
        var task = Webignite.Core.Projects.ProjectRules.FromMail(mail, project.Id, services.Me().Id, client?.Id) with { Due = DueOf(mail)?.Due };
        var (saved, problems) = services.Projects.AddTask(task);
        if (saved is null)
        {
            services.ShowNote?.Invoke("Couldn't add it", string.Join(" ", problems), null);
            return;
        }
        Show(saved.Id, true, $"Added {saved.Title} to {project.Name}", saved.Due);
        services.OfferUndo(Said($"Added {saved.Title} to {project.Name}", saved.Due), () =>
        {
            services.Projects.DeleteTask(saved.Id);
            Gone(saved.Id);
        });
    }

    private static string Said(string added, DateOnly? due) => due is { } d ? $"{added}, {DueWords(d)}" : added;

    private void Show(string id, bool project, string added, DateOnly? due)
    {
        showing = true;
        taskId = id;
        inProject = project;
        Due = due?.ToDateTime(TimeOnly.MinValue);
        Added = due is null ? added + ". No date in the mail; pick one if it needs one." : added + ".";
        showing = false;
    }

    private void Gone(string id)
    {
        if (taskId == id)
            Close();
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
