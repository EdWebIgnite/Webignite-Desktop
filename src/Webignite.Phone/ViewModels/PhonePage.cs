using CommunityToolkit.Mvvm.ComponentModel;
using Webignite.Mail;

namespace Webignite.Phone.ViewModels;

/// <summary>One screen of the phone app. The shell keeps them in a stack; Back takes the top one off.</summary>
public abstract partial class PhonePage(PhoneShell shell) : ObservableObject
{
    protected PhoneShell Shell { get; } = shell;
    protected PhoneServices Services => Shell.Services;

    public abstract string Title { get; }

    /// <summary>A second line under the title, such as the mailbox a folder is in.</summary>
    public virtual string? Subtitle => null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessage))]
    public partial string Message { get; set; } = "";

    [ObservableProperty] public partial bool MessageIsProblem { get; set; }
    [ObservableProperty] public partial bool IsBusy { get; set; }

    public bool HasMessage => Message.Length > 0;

    /// <summary>
    /// What the screen is of, when two of the same would be one screen twice (a task, a client, an invoice): a second
    /// one asked for straight over the first, as by a double tap, isn't opened. Null for a screen that can stack.
    /// </summary>
    public virtual object? Shows => null;

    /// <summary>The whole screen is quotes, invoices or what's owed: it waits for the fingerprint, face or PIN.</summary>
    public virtual bool IsMoney => false;

    /// <summary>The money was locked or unlocked: a screen with an amount among other things shows it or leaves it out.</summary>
    public virtual void MoneyChanged()
    {
    }

    /// <summary>Called each time the screen comes to the top, first time included.</summary>
    public virtual Task ShownAsync() => Task.CompletedTask;

    /// <summary>Called instead while the lock is over the screen: gets what's on the phone ready, so it's there once unlocked.</summary>
    public virtual Task PrepareAsync() => Task.CompletedTask;

    /// <summary>Called when the app comes back in sight on this screen, to bring it up to date.</summary>
    public virtual Task CameBackAsync() => Task.CompletedTask;

    /// <summary>Called when the app goes out of sight on this screen: Android may close it there, so anything typed is kept.</summary>
    public virtual void GoingAway()
    {
    }

    /// <summary>Back, first offered to the screen itself: true when it had something of its own to put away, such as picked mails.</summary>
    public virtual bool TakesBack() => false;

    /// <summary>Called when the screen is taken off for good, to let go of what it holds.</summary>
    public virtual void Closed()
    {
    }

    protected void Say(string message, bool problem = false)
    {
        Message = message;
        MessageIsProblem = problem;
    }

    /// <summary>Runs mail work with the busy mark on, and says a mail problem plainly instead of failing. True when it worked.</summary>
    protected async Task<bool> Busy(Func<Task> work)
    {
        IsBusy = true;
        try
        {
            await work();
            return true;
        }
        catch (MailException e)
        {
            Say(e.Message, problem: true);
            return false;
        }
        finally
        {
            IsBusy = false;
        }
    }
}
