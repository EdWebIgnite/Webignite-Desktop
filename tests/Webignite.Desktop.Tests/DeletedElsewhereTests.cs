using Webignite.Core.Clients;
using Webignite.Data;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Tests;

/// <summary>Someone deleted on the other PC while their page is open here: only looked at they stay gone, typed over they are kept.</summary>
public sealed class DeletedElsewhereTests
{
    [Fact]
    public Task A_person_only_looked_at_isnt_brought_back() => Ui.Run(() =>
    {
        using var app = new TestApp();
        Person Add(string name) => app.Services.Contacts.Save(new Person { Id = Person.NewId(), Name = name }).Saved!;
        var (anna, sipho, lerato) = (Add("Anna Botha"), Add("Sipho Dube"), Add("Lerato Mokoena"));
        using var page = new ContactsViewModel(app.Services);
        page.OpenPerson(anna.Id);
        app.Store.DeleteContact(anna.Id); // as a sync does it
        page.OpenPerson(sipho.Id);
        Assert.Null(app.Store.GetContact(anna.Id));
        Assert.Equal("Sipho Dube", page.EditName);

        app.Store.DeleteContact(sipho.Id);
        page.Refresh();
        Assert.False(page.IsOpen);

        // Typed over, what was typed isn't lost.
        page.OpenPerson(lerato.Id);
        page.EditRole = "Bookkeeper";
        app.Store.DeleteContact(lerato.Id);
        page.Refresh();
        Assert.True(page.Keep());
        Assert.Equal("Bookkeeper", app.Store.GetContact(lerato.Id)!.Role);
        return Task.CompletedTask;
    });

    [Fact]
    public Task A_client_only_looked_at_isnt_brought_back() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var client = app.Services.Clients.Add("Bosveld Builders");
        var page = new ClientDetailViewModel(client, isNew: false, app.Services, () => { });
        app.Store.DeleteClient(client.Id);
        page.BackCommand.Execute(null);
        Assert.Null(app.Store.GetClient(client.Id));

        var other = app.Services.Clients.Add("Karoo Coffee");
        page = new ClientDetailViewModel(other, isNew: false, app.Services, () => { }) { Phone = "012 345 6789" };
        app.Store.DeleteClient(other.Id);
        page.BackCommand.Execute(null);
        Assert.Equal("012 345 6789", app.Store.GetClient(other.Id)!.Phone);
        return Task.CompletedTask;
    });
}
