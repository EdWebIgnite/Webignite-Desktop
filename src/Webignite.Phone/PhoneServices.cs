using Webignite.Data;
using Webignite.Mail;
using Webignite.Services;

namespace Webignite.Phone;

/// <summary>
/// Everything the phone's screens share: its own database (the same tables as the PC, kept only on the phone),
/// the mail service the PC uses, the sign-in to the sync server, and the phone itself. Mail goes straight between the
/// phone and the mail server; it never passes through the sync server.
/// </summary>
public sealed class PhoneServices : IAsyncDisposable
{
    /// <param name="syncHandler">How the sync server is reached; the tests hand over one that reaches it in memory.</param>
    public PhoneServices(IPhone phone, TimeProvider? clock = null, HttpMessageHandler? syncHandler = null)
    {
        Phone = phone;
        Clock = clock ?? TimeProvider.System;
        Directory.CreateDirectory(phone.DataFolder);
        Store = new LocalStore(Path.Combine(phone.DataFolder, "ignis-phone.db"), new Vault(phone.VaultKey()), Clock);
        Mail = new MailService(Store, phone.Secrets);
        Account = new AccountClient(Store, phone.Secrets, syncHandler);
    }

    public IPhone Phone { get; }
    public TimeProvider Clock { get; }
    public LocalStore Store { get; }
    public MailService Mail { get; }

    /// <summary>The sign-in to the sync server, as on the PC; the phone signs in from the PC's QR code, never with the password.</summary>
    public AccountClient Account { get; }

    public DateTimeOffset Now => Clock.GetLocalNow();

    /// <summary>GitHub's list of releases, for the update check; the tests hand back their own.</summary>
    public Func<CancellationToken, Task<string>> FetchReleases { get; set; } = FetchFromGitHubAsync;

    private static async Task<string> FetchFromGitHubAsync(CancellationToken cancel)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        // GitHub turns away requests that don't say what's asking.
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Ignis-Phone");
        http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return await http.GetStringAsync(new Uri(Core.Phone.PhoneUpdates.Releases), cancel);
    }

    public async ValueTask DisposeAsync()
    {
        Account.Dispose();
        await Mail.DisposeAsync();
        Store.Dispose();
    }
}
