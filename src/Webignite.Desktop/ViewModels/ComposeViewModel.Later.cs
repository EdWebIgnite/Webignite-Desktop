using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Mail;

namespace Webignite.Desktop.ViewModels;

/// <summary>Send later: the mail is saved as a draft and sent at the picked time, at a mail check while Webignite is open.</summary>
public partial class ComposeViewModel
{
    /// <summary>Invoice and quote mail goes straight away, since Xero is told it was sent.</summary>
    public bool CanSendLater => afterSent is null;

    [ObservableProperty] public partial bool PickingSendTime { get; set; }
    [ObservableProperty] public partial DateTime? SendDay { get; set; }
    [ObservableProperty] public partial int SendHour { get; set; } = 8;

    /// <summary>"Nudge me if no reply in 3 days": once sent, the mail waits for a reply (<see cref="Unanswered"/>) whatever it says.</summary>
    [ObservableProperty] public partial bool NudgeMe { get; set; }

    public static string NudgeLabel => $"Nudge me if no reply in {Unanswered.DefaultDays} days";

    // Called once the mail has gone, with the Message-ID it went with.
    private void RememberNudge(string? messageId)
    {
        if (NudgeMe && messageId is { Length: > 0 })
            services.Settings.Waiting = Unanswered.Nudge(services.Settings.Waiting, messageId, Unanswered.DefaultDays, DateTimeOffset.Now);
    }

    public IReadOnlyList<(string Label, DateTimeOffset When)> SendLaterChoices() => SendLater.Choices(DateTimeOffset.Now, TimeZoneInfo.Local);

    public void StartPickSendTime()
    {
        SendDay = DateTime.Today.AddDays(1);
        SendHour = 8;
        PickingSendTime = true;
    }

    [RelayCommand]
    private void CancelSendLater() => PickingSendTime = false;

    [RelayCommand]
    private Task ConfirmSendLater()
    {
        if (SendDay is not { } day)
            return Task.CompletedTask;
        if (Snooze.At(DateOnly.FromDateTime(day), SendHour, DateTimeOffset.Now, TimeZoneInfo.Local) is not { } when)
        {
            Say("That time has already passed. Pick a later one.", true);
            return Task.CompletedTask;
        }
        PickingSendTime = false;
        return SendAt(when);
    }

    // The Message-ID of the copy last saved to Drafts, kept with a send set for later.
    private string draftMessageId = "";

    /// <summary>Saves the mail as a draft and sets it to go at that time.</summary>
    public async Task SendAt(DateTimeOffset when)
    {
        if (!CanSendLater || IsWorking || Ready(checkAttachment: true) is not { } mail)
            return;
        await SaveDraft();
        if (MessageIsProblem || draftUid is not { } uid)
            return;
        var settings = services.Settings.SendLater;
        services.Settings.SendLater = settings with
        {
            Scheduled = [.. settings.Scheduled, new ScheduledSend
            {
                Id = ScheduledSend.NewId(), AccountId = From.Id, DraftUid = uid, MessageId = draftMessageId, SendAt = when,
                To = Recipients.Short(mail.To.Concat(mail.Cc).Concat(mail.Bcc).ToList()), Subject = mail.Subject,
            }],
        };
        owner.Sent(this, $"Set to send to {Recipients.Short(mail.To)} {SendLater.When(when, DateTimeOffset.Now)}. It waits in Drafts until then; Ignis needs to be open, or it goes when Ignis next starts.");
    }
}
