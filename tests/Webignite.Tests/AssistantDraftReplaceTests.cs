using System.Security.Cryptography;
using Webignite.Core.Mail;
using Webignite.Data;
using Webignite.Mail;

namespace Webignite.Tests;

/// <summary>
/// Claude or ChatGPT saving the same mail again (create_draft) replaces only its own untouched earlier draft: never one
/// Eddie changed and saved, and never one open in Ignis being written right now. And a draft reopened says who drafted it.
/// </summary>
public sealed class AssistantDraftReplaceTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("webignite-").FullName;
    private readonly LocalStore store;
    private readonly AssistantTools tools;

    private static readonly MailAccount Work = new()
    {
        Id = "work", DisplayName = "Eddie", Address = "eddie@webignite.co.za",
        ImapHost = "mail.webignite.co.za", SmtpHost = "smtp.webignite.co.za", AssistantsMayRead = true,
    };

    private static readonly OutgoingMail Proofs = new()
    {
        AccountId = "work", To = [new("Lucy", "lucy@example.com")], Subject = "Brochure proofs", Body = "Hi Lucy,\n\nThe proofs.",
    };

    public AssistantDraftReplaceTests()
    {
        store = new LocalStore(Path.Combine(folder, "test.db"), new Vault(RandomNumberGenerator.GetBytes(32)));
        // No password is saved, so nothing here can reach a mail server.
        tools = new AssistantTools(store, new MailService(store, new MemorySecretStore()));
        store.SaveMailAccount(Work);
        // Synced just now, so nothing asks the server for Drafts again.
        store.SaveMailFolder(new MailFolder { AccountId = "work", Path = "Drafts", Name = "Drafts", Role = FolderRole.Drafts, Synced = DateTimeOffset.UtcNow });
    }

    public void Dispose()
    {
        store.Dispose();
        Directory.Delete(folder, recursive: true);
    }

    private void Save(uint uid, string? draftedBy, bool edited = false, int minutesAgo = 0)
    {
        var message = MailComposer.Build(Proofs, Work);
        if (draftedBy is not null)
            message.Headers.Add(MailComposer.DraftedByHeader, draftedBy);
        if (edited)
            message.Headers.Add(MailComposer.EditedHeader, "yes");
        store.SaveMailBody("work", "Drafts", uid, MailComposer.ToBytes(message));
        store.SaveMailSummaries([new MailSummary
        {
            AccountId = "work", Folder = "Drafts", Uid = uid, MessageId = message.MessageId, Date = DateTimeOffset.UtcNow.AddMinutes(-minutesAgo),
            From = new MailPerson("Eddie", Work.Address), To = Proofs.To, Subject = Proofs.Subject, Seen = true,
        }]);
    }

    [Fact]
    public async Task Only_an_assistant_s_untouched_draft_is_replaced()
    {
        Save(1, "Claude", minutesAgo: 30);
        Save(2, "Claude", edited: true, minutesAgo: 20);
        Save(3, null, minutesAgo: 10);

        Assert.Equal([1u], await tools.EarlierAssistantDraftsAsync(Work, Proofs, CancellationToken.None));
    }

    [Fact]
    public async Task A_draft_open_in_Ignis_is_left_alone_until_it_is_closed_or_the_note_goes_stale()
    {
        Save(1, "Claude");
        store.SetSetting(DraftsOpen.SettingName, new List<DraftOpen> { new("work", 1, DateTimeOffset.UtcNow) });
        Assert.Empty(await tools.EarlierAssistantDraftsAsync(Work, Proofs, CancellationToken.None));

        store.SetSetting(DraftsOpen.SettingName, new List<DraftOpen> { new("work", 1, DateTimeOffset.UtcNow - DraftsOpen.Stale - TimeSpan.FromMinutes(1)) });
        Assert.Equal([1u], await tools.EarlierAssistantDraftsAsync(Work, Proofs, CancellationToken.None));
    }

    [Fact]
    public void A_reopened_draft_says_who_drafted_it_and_one_written_here_says_nobody()
    {
        var drafted = MailComposer.Build(Proofs, Work);
        drafted.Headers.Add(MailComposer.DraftedByHeader, "ChatGPT");

        Assert.Equal("ChatGPT", MailComposer.FromDraft(MailComposer.ToBytes(drafted), Work, 4).DraftedBy);
        Assert.Null(MailComposer.FromDraft(MailComposer.ToBytes(MailComposer.Build(Proofs, Work)), Work, 5).DraftedBy);
    }

    [Fact]
    public void The_mail_that_goes_never_carries_who_drafted_it()
    {
        var message = MailComposer.Build(Proofs with { DraftedBy = "Claude" }, Work);

        Assert.False(message.Headers.Contains(MailComposer.DraftedByHeader));
    }

    [Fact]
    public void The_list_of_open_drafts_adds_replaces_removes_and_forgets_old_ones()
    {
        var now = DateTimeOffset.UtcNow;
        var open = DraftsOpen.With([new DraftOpen("work", 7, now - TimeSpan.FromDays(1))], new DraftOpen("work", 1, now), now);
        Assert.Equal([new DraftOpen("work", 1, now)], open);

        open = DraftsOpen.With(DraftsOpen.Without(open, "work", 1), new DraftOpen("work", 2, now), now);
        Assert.True(DraftsOpen.IsOpen(open, "work", 2, now));
        Assert.False(DraftsOpen.IsOpen(open, "work", 1, now));
        Assert.Empty(DraftsOpen.Without(open, "work", 2));
    }

    [Fact]
    public void An_address_box_s_trailing_comma_is_not_a_change_but_another_person_is()
    {
        Assert.Equal(Recipients.Key("Lucy <lucy@example.com>"), Recipients.Key("Lucy <lucy@example.com>, "));
        Assert.Equal(Recipients.Key(""), Recipients.Key(" "));
        Assert.NotEqual(Recipients.Key("lucy@example.com"), Recipients.Key("lucy@example.com, sam@example.com"));
        Assert.NotEqual(Recipients.Key("lucy@example.com"), Recipients.Key("lucy@example.com, sam@"));
    }
}
