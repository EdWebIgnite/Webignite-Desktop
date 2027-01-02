using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Documents;
using Webignite.Core.Layout;
using Webignite.Core.Projects;

namespace Webignite.Desktop.ViewModels;

/// <summary>
/// Settings, Email wording, Project mails: what a project's mails to its client say (<see cref="ProjectMails"/>), the same
/// on both PCs. Each shows while its feature is on, and is kept as its box is left.
/// </summary>
public sealed class ProjectMailsViewModel : ObservableObject
{
    private readonly AppServices services;
    private readonly IReadOnlyList<ProjectMailRow> all;

    public ProjectMailsViewModel(AppServices services)
    {
        this.services = services;
        all =
        [
            new(services, Feature.ClientNeeds, "Needed from the client", "[List]", m => m.Needs, (m, t) => m with { Needs = t }),
            new(services, Feature.Forms, "Forms and surveys", "[Form]  [Link]  [By] (by the closing date)", m => m.Form, (m, t) => m with { Form = t }),
            new(services, Feature.Feedback, "Feedback", "[Phase]", m => m.Feedback, (m, t) => m with { Feedback = t }),
            new(services, Feature.Sessions, "Meeting notes", "[Meeting]  [Date]  [Notes]  [Actions]", m => m.Meeting, (m, t) => m with { Meeting = t }),
        ];
    }

    public IReadOnlyList<ProjectMailRow> Rows => [.. all.Where(r => services.Settings.Features.Has(r.Feature))];
    public bool Shows => Rows.Count > 0;

    /// <summary>Changed on the other PC, or a feature was switched.</summary>
    internal void Refresh()
    {
        foreach (var row in all)
            row.Refresh();
        OnPropertyChanged(nameof(Rows));
        OnPropertyChanged(nameof(Shows));
    }
}

/// <summary>One project mail's wording.</summary>
public sealed partial class ProjectMailRow(AppServices services, Feature feature, string title, string own,
    Func<ProjectMails, EmailTemplate> get, Func<ProjectMails, EmailTemplate, ProjectMails> set) : ObservableObject
{
    public Feature Feature => feature;
    public string Title => title;
    public string Placeholders => $"[Contact First Name]  [Project]  {own}  [Your Name]  [Trading Name]";

    private EmailTemplate Now => get(services.Settings.ProjectMails);
    private static readonly ProjectMails Standard = new();

    public bool IsChanged => Now != get(Standard);

    public string Subject
    {
        get => Now.Subject;
        set => Keep(Now with { Subject = value.Trim() });
    }

    public string Body
    {
        get => Now.Body;
        set => Keep(Now with { Body = value.Replace("\r", "", StringComparison.Ordinal).TrimEnd() });
    }

    private void Keep(EmailTemplate changed)
    {
        // An emptied box goes back to the standard wording rather than sending nothing.
        var standard = get(Standard);
        if (changed.Subject.Length == 0)
            changed = changed with { Subject = standard.Subject };
        if (changed.Body.Trim().Length == 0)
            changed = changed with { Body = standard.Body };
        if (changed != Now)
            services.Settings.ProjectMails = set(services.Settings.ProjectMails, changed);
        Refresh();
    }

    [RelayCommand]
    private void Reset() => Keep(get(Standard));

    internal void Refresh()
    {
        OnPropertyChanged(nameof(Subject));
        OnPropertyChanged(nameof(Body));
        OnPropertyChanged(nameof(IsChanged));
    }
}
