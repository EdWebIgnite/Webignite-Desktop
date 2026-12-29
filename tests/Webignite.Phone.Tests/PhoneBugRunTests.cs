using System.Globalization;
using Webignite.Core.Clients;
using Webignite.Core.Mail;
using Webignite.Phone.ViewModels;

namespace Webignite.Phone.Tests;

/// <summary>Clients, tasks and the screens over them, from the bug run on a real phone: no sync server is needed for these.</summary>
public sealed class PhoneBugRunTests : IAsyncDisposable
{
    private readonly StandInPhone phone = new();
    private readonly PhoneShell shell;

    public PhoneBugRunTests()
    {
        shell = new PhoneShell(new PhoneServices(phone) { FetchReleases = _ => Task.FromResult("[]") }) { Wait = (_, cancel) => Task.Delay(Timeout.Infinite, cancel) };
        shell.Start();
    }

    public async ValueTask DisposeAsync()
    {
        await shell.DisposeAsync();
        phone.Dispose();
    }

    private MailAccount Mailbox(string address, bool invoices = false) => shell.Services.Store.SaveMailAccount(new MailAccount
    {
        Id = Guid.NewGuid().ToString("N"), DisplayName = "Webignite", Address = address, ImapHost = "127.0.0.1", ImapPort = 1, SmtpHost = "127.0.0.1", SmtpPort = 1,
        SendsInvoices = invoices,
    });

    [Theory] // B7
    [InlineData("+27 (0)82 555 1234", "tel:+27825551234")]
    [InlineData("011 555 1234 x12", "tel:0115551234")]
    [InlineData("011 555 1234 / 082 555 1234", "tel:0115551234")]
    public void Call_rings_the_number_as_it_is_dialled(string written, string rung)
    {
        shell.Call(written);
        Assert.Equal(rung, Assert.Single(phone.Links).OriginalString);
    }

    [Fact] // B8
    public async Task Mail_to_a_client_with_two_addresses_goes_to_both_from_the_everyday_mailbox()
    {
        Mailbox("accounts@webignite.example", invoices: true);
        var everyday = Mailbox("eddie@webignite.example");
        shell.Services.Store.SaveClient(new Client { Id = "karoo", Name = "Karoo Coffee Roasters", ContactPerson = "Thandi Mokoena", Email = "accounts@karoo.example; thandi@karoo.example" });
        var page = new ClientViewModel(shell, "karoo");
        shell.Go(page);
        await page.Reading;

        page.MailCommand.Execute(null);

        var mail = Assert.IsType<ComposeViewModel>(shell.Current);
        var (people, bad) = Recipients.Parse(mail.To);
        Assert.Empty(bad);
        Assert.Equal(["accounts@karoo.example", "thandi@karoo.example"], people.Select(p => p.Address));
        Assert.Equal(everyday.Address, mail.From.Address);
    }

    [Fact] // B8
    public async Task Mail_to_a_client_with_one_address_carries_who_to_speak_to()
    {
        Mailbox("eddie@webignite.example");
        shell.Services.Store.SaveClient(new Client { Id = "karoo", Name = "Karoo Coffee Roasters", ContactPerson = "Thandi Mokoena", Email = "thandi@karoo.example" });
        var page = new ClientViewModel(shell, "karoo");
        shell.Go(page);
        await page.Reading;
        page.MailCommand.Execute(null);
        var to = Assert.Single(Recipients.Parse(Assert.IsType<ComposeViewModel>(shell.Current).To).People);
        Assert.Equal(("Thandi Mokoena", "thandi@karoo.example"), (to.Name, to.Address));
    }

    [Fact] // B9
    public void The_next_week_chip_is_the_coming_monday_wherever_the_week_starts()
    {
        var was = CultureInfo.CurrentCulture;
        try
        {
            // Weeks start on a Sunday in the US, and in South Africa as Android has it.
            CultureInfo.CurrentCulture = new CultureInfo("en-US");
            var edit = new TaskEditViewModel(shell);
            edit.PickDayCommand.Execute("week");
            var today = DateOnly.FromDateTime(shell.Services.Now.DateTime);
            var picked = DateOnly.FromDateTime(edit.Day!.Value.Date);
            Assert.Equal(DayOfWeek.Monday, picked.DayOfWeek);
            Assert.InRange(picked.DayNumber - today.DayNumber, 1, 7);
        }
        finally
        {
            CultureInfo.CurrentCulture = was;
        }
    }

    [Fact]
    public void A_row_tapped_twice_opens_its_screen_once()
    {
        shell.Services.Store.SaveClient(new Client { Id = "karoo", Name = "Karoo Coffee Roasters" });
        shell.Services.Store.SaveClient(new Client { Id = "bosveld", Name = "Bosveld Lodge" });
        var depth = shell.Depth;
        shell.Go(new ClientViewModel(shell, "karoo"));
        shell.Go(new ClientViewModel(shell, "karoo"));
        Assert.Equal(depth + 1, shell.Depth);

        // Another client over this one is another screen, and so is a new task twice in a row only once.
        shell.Go(new ClientViewModel(shell, "bosveld"));
        Assert.Equal(depth + 2, shell.Depth);
        shell.Go(new TaskEditViewModel(shell));
        shell.Go(new TaskEditViewModel(shell));
        Assert.Equal(depth + 3, shell.Depth);
        Assert.True(shell.Back());
        Assert.IsType<ClientViewModel>(shell.Current);
    }
}
