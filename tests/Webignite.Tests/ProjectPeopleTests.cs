using Webignite.Core.Clients;
using Webignite.Core.Projects;
using Webignite.Core.Sync;

namespace Webignite.Tests;

/// <summary>The client's people on a project: roles, who gets updates, templates and merging two PCs' changes.</summary>
public sealed class ProjectPeopleTests
{
    private static readonly Project Blank = new() { Id = "p1", Name = "Strategy review", ClientId = "c1" };

    private static Person Contact(string id, string name, string? email = null, string? role = null) => new()
    {
        Id = id, Name = name, ClientId = "c1", Role = role, Emails = email is null ? [] : [new ContactWay("Work", email)],
    };

    [Fact]
    public void Someone_is_added_once_and_fills_a_waiting_role_of_the_same_name()
    {
        var project = Blank with { People = ProjectPeople.Slots(["Decision maker", "Finance"]) };

        var added = ProjectPeople.Add(project, "thandi", "decision maker", getsUpdates: true);
        Assert.Equal(2, added.People.Count);
        Assert.Equal(("thandi", "Decision maker", true), (added.People[0].ContactId, added.People[0].Role, added.People[0].GetsUpdates));

        // On it already: nothing changes.
        Assert.Same(added, ProjectPeople.Add(added, "thandi", "Finance", getsUpdates: false));

        var more = ProjectPeople.Add(added, "pieter", "Day-to-day contact", getsUpdates: false);
        Assert.Equal(["Decision maker", "Finance", "Day-to-day contact"], more.People.Select(p => p.Role));
    }

    [Fact]
    public void Someone_taken_off_comes_back_where_they_were_with_undo()
    {
        var project = ProjectPeople.Add(ProjectPeople.Add(ProjectPeople.Add(Blank, "a", "One", false), "b", "Two", false), "c", "Three", false);
        var middle = project.People[1];

        var without = ProjectPeople.Remove(project, middle.Id);
        Assert.Equal(["a", "c"], without.People.Select(p => p.ContactId));

        var back = ProjectPeople.PutBack(without, middle, 1);
        Assert.Equal(["a", "b", "c"], back.People.Select(p => p.ContactId));
        // Undo twice changes nothing more.
        Assert.Same(back, ProjectPeople.PutBack(back, middle, 1));
    }

    [Fact]
    public void Roles_suggested_are_those_used_most_then_peoples_own_then_the_usual_ones()
    {
        var used = new[]
        {
            ProjectPeople.Add(ProjectPeople.Add(Blank, "a", "Sponsor", false), "b", "Finance", false),
            ProjectPeople.Add(Blank with { Id = "p2" }, "a", "sponsor", false),
        };
        var suggested = ProjectPeople.Suggestions(used, [Contact("x", "Lindiwe", role: "Owner")]);
        Assert.Equal(["Sponsor", "Finance", "Owner", "Decision maker", "Day-to-day contact"], suggested);
    }

    [Fact]
    public void A_template_keeps_the_roles_without_the_people_and_a_new_project_has_them_to_fill()
    {
        var project = ProjectPeople.Add(ProjectPeople.Add(Blank, "a", "Decision maker", true), "b", "Finance", false);
        Assert.Equal(["Decision maker", "Finance"], ProjectPeople.TemplateRoles(project));

        var template = new ProjectTemplate { Id = "t1", Name = "Engagement", Roles = ProjectPeople.TemplateRoles(project) };
        var (made, _, _) = ProjectRules.FromTemplate(template, "New engagement", new DateOnly(2027, 1, 4), 1);
        Assert.Equal(["Decision maker", "Finance"], made.People.Select(p => p.Role));
        Assert.All(made.People, p => Assert.Null(p.ContactId));

        // Laid on a project that has people already, only the roles it doesn't have come.
        var existing = ProjectPeople.Add(Blank, "z", "finance", true);
        var (onto, _, _) = ProjectRules.OntoProject(existing, template, new DateOnly(2027, 1, 4));
        Assert.Equal(["finance", "Decision maker"], onto.People.Select(p => p.Role));
    }

    [Fact]
    public void Mail_goes_to_the_people_ticked_for_updates_the_first_in_To()
    {
        var people = new[] { Contact("a", "Thandi", "thandi@example.com"), Contact("b", "Pieter", "pieter@example.com"), Contact("c", "Sam") };
        var project = ProjectPeople.Add(ProjectPeople.Add(ProjectPeople.Add(ProjectPeople.Add(Blank, "a", "Decision maker", true), "b", "Finance", true), "c", "Admin", true), "d", "Other", false);
        var client = new Client { Id = "c1", Name = "Example Co", MainContactId = "b" };

        var (to, cc) = ProjectPeople.Recipients(project, client, id => people.FirstOrDefault(p => p.Id == id));

        Assert.Equal("Thandi", to?.Name);
        // Sam has no address, so is left out.
        Assert.Equal(["Pieter"], cc.Select(p => p.Name));
    }

    [Fact]
    public void While_nobody_is_ticked_mail_goes_to_the_clients_people_for_project_mail()
    {
        var people = new[] { Contact("a", "Thandi", "thandi@example.com"), Contact("b", "Pieter", "pieter@example.com") };
        var project = ProjectPeople.Add(Blank, "a", "Decision maker", getsUpdates: false);
        var client = ClientMailTo.Set(new Client { Id = "c1", Name = "Example Co" }, MailFor.Projects, ["b"]);

        Assert.False(ProjectPeople.HasOwnUpdates(project));
        var (to, cc) = ProjectPeople.Recipients(project, client, id => people.FirstOrDefault(p => p.Id == id));
        Assert.Equal("Pieter", to?.Name);
        Assert.Empty(cc);
        Assert.Null(ProjectPeople.Recipients(project, null, _ => null).To);
    }

    [Fact]
    public void Each_person_is_stamped_on_their_own_so_two_pcs_changing_different_people_both_keep_theirs()
    {
        var t0 = new DateTimeOffset(2026, 12, 1, 8, 0, 0, TimeSpan.Zero);
        var start = ProjectRules.Stamped(null, ProjectPeople.Add(ProjectPeople.Add(Blank, "a", "One", false), "b", "Two", false), new Stamp("eddie", t0));
        var a = start.People[0];
        var b = start.People[1];

        // Eddie's PC changes A's role and adds C; the other PC takes B off and ticks A for updates, a minute later.
        var eddie = ProjectRules.Stamped(start, ProjectPeople.Add(ProjectPeople.WithRole(start, a.Id, "Sponsor"), "c", "Three", false), new Stamp("eddie", t0.AddMinutes(1)));
        var partner = ProjectRules.Stamped(start, ProjectPeople.Remove(start, b.Id), new Stamp("partner", t0.AddMinutes(2)));

        var merged = RecordMerge.Merge(eddie, partner);
        Assert.Equal(merged.People, RecordMerge.Merge(partner, eddie).People);
        Assert.Equal(["a", "c"], merged.People.Select(p => p.ContactId).Order());
        Assert.Equal("Sponsor", merged.People.Single(p => p.ContactId == "a").Role);

        // Both changed A: the later change wins, whichever PC merges.
        var later = ProjectRules.Stamped(start, ProjectPeople.WithUpdates(start, a.Id, true), new Stamp("partner", t0.AddMinutes(3)));
        var both = RecordMerge.Merge(eddie, later);
        var person = both.People.Single(p => p.ContactId == "a");
        Assert.True(person.GetsUpdates);
        Assert.Equal("One", person.Role);
        Assert.Equal(both.People, RecordMerge.Merge(later, eddie).People);
    }
}
