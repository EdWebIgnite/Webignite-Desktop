using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Webignite.Phone.ViewModels;

/// <summary>
/// A form filled in here and then saved, such as a task or a calendar entry. Back with something typed asks first, as a
/// quote does. Taken off by something else (a notification or a widget tapped), it is kept, and a note opens it again.
/// </summary>
public abstract partial class TypedPage(PhoneShell shell) : PhonePage(shell)
{
    private object? opened;
    private bool finished;

    /// <summary>What is in the boxes now, compared with what was in them as the screen opened.</summary>
    protected abstract object Typed { get; }

    /// <summary>What the note calls it when it was taken off half typed: "Your task".</summary>
    protected abstract string Called { get; }

    /// <summary>"Leave without saving what you typed?" is showing.</summary>
    [ObservableProperty] public partial bool AskingToLeave { get; private set; }

    /// <summary>Called once the boxes are filled for the first time. What another app shared is put in after, so it counts as typed.</summary>
    protected void Opened() => opened = Typed;

    private bool HasTyped => !finished && opened is not null && !Typed.Equals(opened);

    /// <summary>Saved, or nothing to save: the screen goes without asking.</summary>
    protected void Finish()
    {
        finished = true;
        Shell.Back();
    }

    /// <summary>Back again on the question is Leave, as the button under it.</summary>
    public override bool TakesBack()
    {
        if (!HasTyped)
            return false;
        if (AskingToLeave)
        {
            finished = true;
            return false;
        }
        AskingToLeave = true;
        return true;
    }

    [RelayCommand]
    private void Stay() => AskingToLeave = false;

    [RelayCommand]
    private void LeaveIt() => Finish();

    public override void Closed()
    {
        if (!HasTyped)
            return;
        AskingToLeave = false;
        Shell.Tell(Called + " isn't saved yet.", actionText: "Open it", action: () =>
        {
            Shell.Go(this);
            return Task.CompletedTask;
        }, lasts: TimeSpan.FromMinutes(10));
    }
}
