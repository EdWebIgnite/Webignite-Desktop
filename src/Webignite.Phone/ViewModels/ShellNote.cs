using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Webignite.Phone.ViewModels;

/// <summary>
/// A short note along the bottom of the app, over whatever screen is showing: "Sent.", "Moved to Trash" with Undo,
/// or a problem. It goes by itself after a few seconds, or when the next one comes.
/// </summary>
public sealed partial class ShellNote(string text, bool isProblem, string? actionText, Func<Task>? action) : ObservableObject
{
    public string Text { get; } = text;
    public bool IsProblem { get; } = isProblem;
    public string? ActionText { get; } = actionText;
    public bool HasAction => action is not null;

    /// <summary>Set when the action has been taken, so a second tap does nothing.</summary>
    [ObservableProperty] public partial bool Taken { get; private set; }

    [RelayCommand]
    public async Task Act()
    {
        if (action is null || Taken)
            return;
        Taken = true;
        await action();
    }
}
