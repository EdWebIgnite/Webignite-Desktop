using Webignite.Core.Mail;

namespace Webignite.Tests;

/// <summary>Step 11: inbox triage groups that learn from corrections.</summary>
public sealed class TriageTests
{
    private static MailSummary Mail(string subject, string from = "leah@greenway.example", string preview = "", bool flagged = false, params string[] keywords) => new()
    {
        AccountId = "a", Folder = "INBOX", Uid = 1, Subject = subject, Preview = preview, From = new MailPerson("Leah Patel", from), Flagged = flagged, Keywords = keywords,
    };

    private static readonly TriageLearning Nothing = new();

    private static readonly IReadOnlyList<TriageGroupDef> WithFamily = Triage.Groups(null, family: true);

    [Theory]
    [InlineData("Could we find time for a call next week?", Triage.Meetings)]
    [InlineData("Invoice 1088 is overdue", Triage.Money)]
    [InlineData("Can you approve the new kitchen layout?", Triage.Decision)]
    [InlineData("Could you quote us for a new website?", Triage.Quotes)]
    [InlineData("The contact form is not working", Triage.Support)]
    [InlineData("Our newsletter for December", Triage.Fyi)]
    public void Words_suggest_a_group(string subject, string expected) =>
        Assert.Equal(expected, Triage.Suggest(Mail(subject), Nothing, []));

    [Fact]
    public void Family_is_a_group_only_with_the_personal_assistant_tools()
    {
        Assert.DoesNotContain(Triage.Default, g => g.Keyword == Triage.Family);
        Assert.Equal(Triage.Family, Triage.Suggest(Mail("Half term club dates"), Nothing, [], WithFamily));
        Assert.Equal(Triage.Fyi, Triage.Suggest(Mail("Half term club dates"), Nothing, []));
    }

    [Fact]
    public void Family_addresses_go_to_family_whatever_the_words()
    {
        Assert.Equal(Triage.Family, Triage.Suggest(Mail("Invoice for swimming", "office@stannes.example"), Nothing, ["office@stannes.example"], WithFamily));
    }

    [Fact]
    public void A_group_of_the_persons_own_sorts_by_its_words_and_sits_before_fyi()
    {
        var hosting = new TriageGroupDef(Triage.OwnKeyword("Hosting"), "Hosting", "cyan") { Own = true, Words = ["xneelo", "cPanel"] };
        var groups = Triage.Groups([hosting]);
        Assert.Equal("own-hosting", hosting.Keyword);
        Assert.Equal(Triage.Fyi, groups[^1].Keyword);
        Assert.Equal("own-hosting", groups[^2].Keyword);
        Assert.Equal("own-hosting", Triage.Suggest(Mail("Your xneelo invoice"), Nothing, [], groups));
        Assert.Equal("Hosting", Triage.Name("own-hosting", groups));
    }

    [Fact]
    public void Learning_saved_before_the_groups_were_a_list_still_counts()
    {
        var old = new TriageLearning { Senders = new Dictionary<string, string> { ["a@northfield.example"] = "wants_money" } };
        Assert.Equal(Triage.Money, Triage.Suggest(Mail("Anything", "a@northfield.example"), old, []));
    }

    [Fact]
    public void The_old_group_names_become_the_new_ones_unless_renamed()
    {
        var renamed = Triage.RenameOld([new MailCategory("wants-time", "Wants time", "blue"), new MailCategory("wants-money", "Money stuff", "orange")]);
        Assert.Equal(["Meetings and calls", "Money stuff"], renamed.Select(c => c.Name));
    }

    [Fact]
    public void A_correction_is_learned_for_the_sender_and_after_two_for_the_domain()
    {
        var learned = Triage.Learn(Nothing, Mail("Newsletter", "a@northfield.example"), Triage.Decision);
        Assert.Equal(Triage.Decision, Triage.Suggest(Mail("Anything at all", "a@northfield.example"), learned, []));
        Assert.Equal(Triage.Fyi, Triage.Suggest(Mail("Anything at all", "c@northfield.example"), learned, []));

        learned = Triage.Learn(learned, Mail("Another", "b@northfield.example"), Triage.Decision);
        Assert.Equal(Triage.Decision, Triage.Suggest(Mail("Anything at all", "c@northfield.example"), learned, []));
    }

    [Fact]
    public void A_later_correction_to_another_group_is_kept_for_mail_like_it_only()
    {
        // A client's support mail is in Support; one of their invoices is put in Invoices and payments.
        var learned = Triage.Learn(Nothing, Mail("Contact form broken", "leah@greenway.example"), Triage.Support);
        learned = Triage.Learn(learned, Mail("Tax invoice 88213 - November 2026", "leah@greenway.example"), Triage.Money);
        Assert.Equal(Triage.Money, Triage.Suggest(Mail("Tax Invoice 90114 - December 2026", "leah@greenway.example"), learned, []));
        Assert.Equal(Triage.Support, Triage.Suggest(Mail("Newsletter sign-up", "leah@greenway.example"), learned, []));
        Assert.Equal(Triage.Support, learned.Senders["leah@greenway.example"]);

        // Put back in their usual group, the exception goes.
        learned = Triage.Learn(learned, Mail("Tax invoice 90114 - December 2026", "leah@greenway.example"), Triage.Support);
        Assert.Empty(learned.Lessons);
        Assert.Equal(Triage.Support, Triage.Suggest(Mail("Tax invoice 91000 - January 2027", "leah@greenway.example"), learned, []));
    }

    [Fact]
    public void Learning_saved_before_lessons_still_holds_and_a_correction_adds_an_exception()
    {
        var old = new TriageLearning { Senders = new Dictionary<string, string> { ["a@northfield.example"] = Triage.Support } };
        Assert.Equal(Triage.Support, Triage.Suggest(Mail("Anything", "a@northfield.example"), old, []));
        var learned = Triage.Learn(old, Mail("Quote for the new site", "a@northfield.example"), Triage.Quotes);
        Assert.Equal(Triage.Quotes, Triage.Suggest(Mail("Quote for the new site", "a@northfield.example"), learned, []));
        Assert.Equal(Triage.Support, Triage.Suggest(Mail("Anything", "a@northfield.example"), learned, []));
    }

    [Fact]
    public void Big_mail_providers_are_never_learned_as_one_business()
    {
        var learned = Triage.Learn(Nothing, Mail("x", "a@gmail.com"), Triage.Family);
        learned = Triage.Learn(learned, Mail("y", "b@gmail.com"), Triage.Family);
        Assert.Empty(learned.Domains);
    }

    [Fact]
    public void Only_mail_not_yet_in_a_group_is_sorted_and_the_groups_are_added_as_categories()
    {
        var toSort = Triage.ToSort([Mail("A call?"), Mail("FYI", keywords: "fyi")], Nothing, []);
        Assert.Equal(Triage.Meetings, Assert.Single(toSort).Group);
        var categories = Triage.WithGroups([new MailCategory("fyi", "For info", "teal")]);
        Assert.Equal(6, categories.Count);
        Assert.Equal("For info", categories.Single(c => c.Keyword == "fyi").Name);
    }
}
