using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Notes;
using Webignite.Core.Tools;

namespace Webignite.Desktop.ViewModels;

// Settings, Notes: the quick-note shortcut that works from any program, and the notebook quick notes go into.
public partial class SettingsViewModel
{
    [ObservableProperty] public partial string QuickNoteShortcut { get; private set; } = "";
    [ObservableProperty] public partial string QuickNoteMessage { get; private set; } = "";
    [ObservableProperty] public partial bool QuickNoteProblem { get; private set; }
    [ObservableProperty] public partial Notebook? QuickNotebook { get; private set; }

    public ObservableCollection<Notebook> Notebooks { get; } = [];

    private void LoadNotes()
    {
        ShowShortcut(GlobalShortcut.QuickNote);
        RefreshNotebooks();
    }

    private readonly ReadBefore notebooksRead = new();

    // Again when the page is gone back to, as notebooks are made and renamed on the Notes page.
    private void RefreshNotebooks()
    {
        var notebooks = services.Notes.Notebooks();
        if (notebooksRead.IsSame(notebooks))
            return;
        Notebooks.Clear();
        foreach (var notebook in notebooks)
            Notebooks.Add(notebook);
        QuickNotebook = Notebooks.FirstOrDefault(n => n.Id == services.Settings.Notes.QuickNotebookId) ?? Notebooks.FirstOrDefault();
    }

    /// <summary>The notebook picked for quick notes; the list is one-way, so only a real pick counts.</summary>
    public void PickQuickNotebook(Notebook notebook)
    {
        services.Settings.Notes = services.Settings.Notes with { QuickNotebookId = notebook.Id };
        QuickNotebook = notebook;
    }

    [RelayCommand]
    private void OpenQuickNote() => services.Go.QuickNote();

    private void QuickNoteSay(string message, bool problem)
    {
        QuickNoteMessage = message;
        QuickNoteProblem = problem;
    }
}
