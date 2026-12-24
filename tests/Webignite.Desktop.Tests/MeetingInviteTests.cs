using Webignite.Core.Mail;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Tests;

/// <summary>Meeting invites in the mail: repeating ones added on each date, and later mails that move or cancel the meeting.</summary>
public sealed class MeetingInviteTests
{
    private static readonly DateOnly First = DateOnly.FromDateTime(DateTime.Today).AddDays(7);

    private static MailSummary SaveInvite(AppServices demo, uint uid, DateOnly day, string method = "REQUEST", string more = "")
    {
        var account = demo.Store.ListMailAccounts().First(a => a.Id == DemoLoader.MailAccountId);
        var stamp = day.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture);
        var calendar = $"BEGIN:VCALENDAR\r\nMETHOD:{method}\r\nBEGIN:VEVENT\r\nUID:standup@bosveld\r\nSUMMARY:Site stand-up\r\nDTSTART:{stamp}T090000\r\nDTEND:{stamp}T093000\r\n{more}END:VEVENT\r\nEND:VCALENDAR\r\n";
        var message = new MimeKit.MimeMessage
        {
            Subject = "Site stand-up", MessageId = $"invite{uid}@bosveld", Date = DateTimeOffset.Now,
            Body = new MimeKit.MultipartAlternative { new MimeKit.TextPart("plain") { Text = "Please join us." }, new MimeKit.TextPart("calendar") { Text = calendar } },
        };
        message.From.Add(new MimeKit.MailboxAddress("Pieter", "pieter@bosveld.example"));
        demo.Store.SaveMailBody(account.Id, "INBOX", uid, Webignite.Mail.MailComposer.ToBytes(message));
        var summary = new MailSummary
        {
            AccountId = account.Id, Folder = "INBOX", Uid = uid, MessageId = message.MessageId, Date = message.Date, From = new MailPerson("Pieter", "pieter@bosveld.example"),
            To = [new MailPerson(null, account.Address)], Subject = message.Subject, Seen = true,
        };
        demo.Store.SaveMailSummaries([summary]);
        return summary;
    }

    private static async Task<MailReaderViewModel> Open(MailViewModel mail, AppServices demo, MailSummary summary)
    {
        var reader = new MailReaderViewModel(summary, demo.Store.ListMailAccounts().First(a => a.Id == summary.AccountId), demo, mail);
        await reader.Load();
        Assert.True(reader.HasMeeting);
        return reader;
    }

    private static int Entries(AppServices demo) => demo.Store.ListEvents(First.AddDays(-7), First.AddYears(1)).Count(e => e.InviteId == "standup@bosveld");

    [Fact]
    public Task A_meeting_moved_by_mail_moves_in_the_calendar_and_a_cancelled_one_comes_out() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var demo = AppServices.ForDemo(app.Store);
        DemoLoader.LoadIfEmpty(demo, DateOnly.FromDateTime(DateTime.Today));
        using var mail = new MailViewModel(demo);
        var invite = await Open(mail, demo, SaveInvite(demo, 9001, First));
        Assert.False(invite.MeetingRepeats);
        invite.AddMeetingCommand.Execute(null);
        Assert.Equal(1, Entries(demo));

        var moved = await Open(mail, demo, SaveInvite(demo, 9002, First.AddDays(1)));
        Assert.True(moved.MeetingHasChanged);
        Assert.Contains("changed to", moved.MeetingLead, StringComparison.Ordinal);
        moved.MoveMeetingCommand.Execute(null);
        Assert.Equal(First.AddDays(1), Assert.Single(demo.Store.ListEvents(First, First.AddDays(30)), e => e.InviteId == "standup@bosveld").Date);
        Assert.False(moved.MeetingHasChanged);

        var off = await Open(mail, demo, SaveInvite(demo, 9003, First.AddDays(1), "CANCEL"));
        Assert.False(off.MeetingCanBeAdded);
        Assert.Contains("cancelled", off.MeetingLead, StringComparison.Ordinal);
        off.TakeOutMeetingCommand.Execute(null);
        Assert.Equal(0, Entries(demo));
        Assert.True(demo.UndoLast());
        Assert.Equal(1, Entries(demo));
        Assert.True(off.CanTakeOutMeeting);
    });

    [Fact]
    public Task A_repeating_invite_goes_in_on_each_date_and_cancelling_one_takes_out_only_that_one() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var demo = AppServices.ForDemo(app.Store);
        DemoLoader.LoadIfEmpty(demo, DateOnly.FromDateTime(DateTime.Today));
        using var mail = new MailViewModel(demo);
        var invite = await Open(mail, demo, SaveInvite(demo, 9001, First, more: "RRULE:FREQ=WEEKLY;COUNT=4\r\n"));
        Assert.True(invite.MeetingRepeats);
        invite.AddMeetingCommand.Execute(null);
        Assert.Equal(4, Entries(demo));

        var second = First.AddDays(7);
        var off = await Open(mail, demo, SaveInvite(demo, 9002, second, "CANCEL",
            $"RECURRENCE-ID:{second.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture)}T090000\r\n"));
        off.TakeOutMeetingCommand.Execute(null);
        Assert.Equal(3, Entries(demo));
        Assert.DoesNotContain(demo.Store.ListEvents(second, second), e => e.InviteId == "standup@bosveld");

        // Undone one at a time: that date comes back, then all of them go.
        Assert.True(demo.UndoLast());
        Assert.Equal(4, Entries(demo));
        Assert.True(demo.UndoLast());
        Assert.Equal(0, Entries(demo));
    });
}
