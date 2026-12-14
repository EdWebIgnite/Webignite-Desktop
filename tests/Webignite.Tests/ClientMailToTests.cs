using Webignite.Core.Clients;

namespace Webignite.Tests;

public class ClientMailToTests
{
    private static readonly Client G3 = new() { Id = "c", Name = "Francois Booysens", Company = "G3", MainContactId = "owner", BillingContactId = "accounts" };

    private static Person? Who(string id) => new() { Id = id, Name = id, Emails = [new ContactWay("Work", id + "@g3.co.za")] };

    [Fact]
    public void Quotes_and_statements_follow_the_invoices_until_given_their_own_person()
    {
        Assert.Equal("accounts@g3.co.za", ClientMailTo.Address(G3, MailFor.Quotes, Who));
        Assert.Equal("accounts@g3.co.za", ClientMailTo.Address(G3, MailFor.Statements, Who));

        var changed = ClientMailTo.Send(G3, MailFor.Quotes, "owner");

        Assert.Equal("owner@g3.co.za", ClientMailTo.Address(changed, MailFor.Quotes, Who));
        Assert.Equal("accounts@g3.co.za", ClientMailTo.Address(changed, MailFor.Invoices, Who));
    }

    [Fact]
    public void Project_mail_goes_to_the_contact_person_unless_someone_else_is_picked()
    {
        Assert.Equal("owner@g3.co.za", ClientMailTo.Address(G3, MailFor.Projects, Who));
        Assert.Equal("designer@g3.co.za", ClientMailTo.Address(ClientMailTo.Send(G3, MailFor.Projects, "designer"), MailFor.Projects, Who));
    }

    [Fact]
    public void Moving_the_invoices_leaves_quotes_and_statements_where_they_were_going()
    {
        var changed = ClientMailTo.Send(G3, MailFor.Invoices, "bookkeeper");

        Assert.Equal("bookkeeper", ClientMailTo.ContactId(changed, MailFor.Invoices));
        Assert.Equal("accounts", ClientMailTo.ContactId(changed, MailFor.Quotes));
        Assert.Equal("accounts", ClientMailTo.ContactId(changed, MailFor.Statements));
    }

    [Fact]
    public void Nobody_picked_or_no_address_gives_nothing()
    {
        Assert.Null(ClientMailTo.Address(G3 with { BillingContactId = null }, MailFor.Invoices, Who));
        Assert.Null(ClientMailTo.Address(G3, MailFor.Invoices, id => new Person { Id = id, Name = id }));
    }

    [Fact]
    public void Someone_who_leaves_is_no_longer_pointed_at()
    {
        var changed = ClientMailTo.Without(ClientMailTo.Send(G3, MailFor.Statements, "accounts"), "accounts");

        Assert.False(ClientMailTo.PointsAt(changed, "accounts"));
        Assert.Equal("owner", changed.MainContactId);
    }

    [Fact]
    public void Says_what_a_person_gets()
    {
        Assert.Equal("quotes, invoices, statements and reminders", ClientMailTo.Gets(G3, "accounts"));
        Assert.Equal("project mail", ClientMailTo.Gets(G3, "owner"));
    }

    [Fact]
    public void Several_people_get_invoices_with_the_contact_person_in_To_and_the_rest_in_Cc()
    {
        // Modic: invoices to accounts, the project manager (the contact person) and a director.
        var modic = ClientMailTo.Add(ClientMailTo.Add(G3 with { MainContactId = "pm", BillingContactId = "pm" }, MailFor.Invoices, "accounts"), MailFor.Invoices, "director");

        var (to, cc) = ClientMailTo.Recipients(modic, MailFor.Invoices, Who);

        Assert.Equal("pm", to!.Id);
        Assert.Equal(["accounts", "director"], cc.Select(p => p.Id));
        Assert.Equal(["pm", "accounts", "director"], ClientMailTo.People(modic, MailFor.Invoices));
    }

    [Fact]
    public void Without_the_contact_person_the_first_picked_is_in_To()
    {
        var client = ClientMailTo.Add(G3, MailFor.Invoices, "director");

        var (to, cc) = ClientMailTo.Recipients(client, MailFor.Invoices, Who);

        Assert.Equal("accounts", to!.Id);
        Assert.Equal(["director"], cc.Select(p => p.Id));
    }

    [Fact]
    public void Someone_without_an_address_is_left_out_and_the_next_goes_in_To()
    {
        var client = ClientMailTo.Add(G3, MailFor.Invoices, "director");

        var (to, cc) = ClientMailTo.Recipients(client, MailFor.Invoices, id => id == "accounts" ? new Person { Id = id, Name = id } : Who(id));

        Assert.Equal("director", to!.Id);
        Assert.Empty(cc);
    }

    [Fact]
    public void Adding_to_quotes_that_follow_the_invoices_keeps_the_invoices_people()
    {
        var client = ClientMailTo.Add(G3, MailFor.Quotes, "pm");

        Assert.Equal(["accounts", "pm"], ClientMailTo.People(client, MailFor.Quotes));
        Assert.False(ClientMailTo.Follows(client, MailFor.Quotes));
        Assert.Equal(["accounts"], ClientMailTo.People(client, MailFor.Invoices));
    }

    [Fact]
    public void Adding_to_the_invoices_reaches_quotes_and_statements_that_follow_them()
    {
        var client = ClientMailTo.Add(G3, MailFor.Invoices, "director");

        Assert.Equal(["accounts", "director"], ClientMailTo.People(client, MailFor.Quotes));
        Assert.Equal(["accounts", "director"], ClientMailTo.People(client, MailFor.Statements));
    }

    [Fact]
    public void Taking_everyone_off_a_kind_falls_back_to_the_invoices_people()
    {
        var client = ClientMailTo.Remove(ClientMailTo.Send(G3, MailFor.Quotes, "pm"), MailFor.Quotes, "pm");

        Assert.True(ClientMailTo.Follows(client, MailFor.Quotes));
        Assert.Equal(["accounts"], ClientMailTo.People(client, MailFor.Quotes));
        Assert.False(ClientMailTo.CanRemove(client, MailFor.Quotes, "accounts"));
    }

    [Fact]
    public void Taking_someone_off_keeps_the_others_in_order()
    {
        var client = ClientMailTo.Add(ClientMailTo.Add(G3, MailFor.Invoices, "pm"), MailFor.Invoices, "director");

        var changed = ClientMailTo.Remove(client, MailFor.Invoices, "accounts");

        Assert.Equal("pm", changed.BillingContactId);
        Assert.Equal(["director"], changed.InvoiceAlso);
        Assert.True(ClientMailTo.CanRemove(client, MailFor.Invoices, "accounts"));
    }

    [Fact]
    public void Someone_who_leaves_comes_off_every_list()
    {
        var client = ClientMailTo.Add(ClientMailTo.Add(G3, MailFor.Invoices, "director"), MailFor.Projects, "director");

        var changed = ClientMailTo.Without(client, "director");

        Assert.False(ClientMailTo.PointsAt(changed, "director"));
        Assert.Equal(["accounts"], ClientMailTo.People(changed, MailFor.Invoices));
        Assert.Equal(["owner"], ClientMailTo.People(changed, MailFor.Projects));
    }

    [Fact]
    public void Project_mail_with_no_contact_person_goes_to_the_invoices_people()
    {
        Assert.Equal(["accounts"], ClientMailTo.People(G3 with { MainContactId = null }, MailFor.Projects));
        Assert.Equal("the contact person", ClientMailTo.FollowsWhat(G3, MailFor.Projects));
        Assert.Equal("invoices", ClientMailTo.FollowsWhat(G3, MailFor.Statements));
    }
}
