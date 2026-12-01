using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Projects;

namespace Webignite.Desktop.ViewModels;

/// <summary>
/// A voice note made into tasks, opened from My day: the words (written out on this PC from a WAV recording, or
/// pasted from a phone), split into one task each (<see cref="VoiceNotes"/>), each one changeable, ticked to add,
/// and ticked to go to ClickUp too. Nothing is added until Add the ticked ones.
/// </summary>
public sealed partial class VoiceNotePart(AppServices services, Action closed) : ObservableObject
{
    [ObservableProperty] public partial string Words { get; set; } = "";
    [ObservableProperty] public partial string Message { get; set; } = "";
    [ObservableProperty] public partial bool Reading { get; private set; }

    public ObservableCollection<VoiceTaskRow> Rows { get; } = [];
    public bool HasRows => Rows.Count > 0;

    /// <summary>Writing a recording out needs Windows' speech engine; without it the words are pasted.</summary>
    public bool CanRead => OperatingSystem.IsWindows() && Webignite.Tools.VoiceNoteReader.CanRead;

    public bool CanSendToClickUp => services.ClickUp.Client is not null && services.Settings.ClickUp.ListId is not null;

    /// <summary>Writes out a WAV recording the view picked, then makes the tasks.</summary>
    public async Task ReadRecordingAsync(string path)
    {
        if (!OperatingSystem.IsWindows())
            return;
        Reading = true;
        Message = "Listening to the recording…";
        try
        {
            Words = await Webignite.Tools.VoiceNoteReader.ReadAsync(path, CancellationToken.None) ?? "";
            Message = Words.Length == 0 ? "Nothing could be made out. Paste the words if the phone wrote them out." : "";
            MakeTasks();
        }
        catch (Exception e) when (e is InvalidOperationException or FormatException or IOException or TimeoutException or UnauthorizedAccessException)
        {
            Message = "That recording couldn't be read. Save it as a WAV file, or paste the words.";
            Webignite.Data.AppLog.Write("Writing out a voice note", e);
        }
        finally
        {
            Reading = false;
        }
    }

    [RelayCommand]
    private void MakeTasks()
    {
        Rows.Clear();
        foreach (var line in VoiceNotes.Split(Words))
            Rows.Add(new VoiceTaskRow { Text = line });
        OnPropertyChanged(nameof(HasRows));
        if (Words.Trim().Length > 0 && Rows.Count == 0)
            Message = "No tasks found in those words.";
    }

    [RelayCommand]
    private async Task Add()
    {
        var added = 0;
        var problems = new List<string>();
        foreach (var row in Rows.Where(r => r.Keep && r.Text.Trim().Length > 0).ToList())
        {
            if (row.ToClickUp && CanSendToClickUp)
            {
                var project = services.Projects.Projects().FirstOrDefault(p => p.Name == ClickUp.ProjectName)
                    ?? services.Projects.Add(new Project { Id = ProjectRules.NewId(), Name = ClickUp.ProjectName }).Saved;
                if (project is null)
                    continue;
                var (saved, _) = services.Projects.AddTask(new ProjectTask { Id = ProjectRules.NewId(), ProjectId = project.Id, Title = row.Text.Trim() }, first: true);
                if (saved is not null && await services.ClickUp.SendAsync(saved) is { } problem)
                    problems.Add(problem);
                added++;
            }
            else if (TypedTasks.Add(services, row.Text, null).Added)
                added++;
            Rows.Remove(row);
        }
        OnPropertyChanged(nameof(HasRows));
        Message = (added == 0 ? "Nothing was ticked to add." : $"Added {Webignite.Core.Wording.Count(added, "task")}.") + (problems.Count > 0 ? " " + problems[0] : "");
        if (Rows.Count == 0 && problems.Count == 0 && added > 0)
            closed();
    }

    [RelayCommand]
    private void Close() => closed();
}

/// <summary>One task from a voice note: its words (changeable), ticked to add, and ticked to go to ClickUp.</summary>
public sealed partial class VoiceTaskRow : ObservableObject
{
    [ObservableProperty] public partial string Text { get; set; } = "";
    [ObservableProperty] public partial bool Keep { get; set; } = true;
    [ObservableProperty] public partial bool ToClickUp { get; set; }
}
