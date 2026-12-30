using System.Text;
using Webignite.Core.Mail;
using Webignite.Mail;
using Webignite.Phone.ViewModels;
using Webignite.Tests;

namespace Webignite.Phone.Tests;

/// <summary>A Microsoft mailbox on the phone, against a made-up mail server and a made-up Microsoft.</summary>
public sealed class PhoneMicrosoftMailTests
{
    // Every answer brings a newer sign-in, as Microsoft's do.
    private sealed class MadeUpMicrosoft : HttpMessageHandler
    {
        private int asked;
        public int Asked => Volatile.Read(ref asked);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var number = Interlocked.Increment(ref asked);
            return Task.FromResult(new HttpResponseMessage
            {
                Content = new StringContent($$"""{"access_token":"access{{number}}","refresh_token":"newer{{number}}","expires_in":3600}""", Encoding.UTF8, "application/json"),
            });
        }
    }

    [Fact]
    public async Task Watching_and_reading_a_microsoft_mailbox_keep_the_sign_in_the_pc_sent()
    {
        using var phone = new StandInPhone();
        using var microsoft = new MadeUpMicrosoft();
        await using var imap = new FakeImapServer("INBOX") { Idles = true, TakesToken = _ => true };
        await using var shell = new PhoneShell(new PhoneServices(phone, microsoftHandler: microsoft) { FetchReleases = _ => Task.FromResult("[]") });
        var box = shell.Services.Store.SaveMailAccount(new MailAccount
        {
            Id = "ms", DisplayName = "Thandi", Address = "thandi@outlook.com", ImapHost = "127.0.0.1", ImapPort = imap.Port, SmtpHost = "127.0.0.1", SmtpPort = 1,
            SignInWith = MicrosoftMail.Name,
        });
        var name = MailService.SecretName(box);
        phone.Secrets.Write(name, "from-the-pc");

        // The watch alone first, then the phone's own reading: both sign in, with one token between them.
        shell.WatchForMail();
        for (var i = 0; i < 1000 && imap.Tokens.Count == 0; i++)
            await Task.Delay(10, TestContext.Current.CancellationToken);
        await shell.Services.Mail.SyncAccountAsync(box, TestContext.Current.CancellationToken);

        Assert.True(imap.Tokens.Count >= 2);
        Assert.All(imap.Tokens, t => Assert.Equal("access1", t));
        Assert.Equal(1, microsoft.Asked);
        Assert.Equal("from-the-pc", phone.Secrets.Read(name));
    }
}
