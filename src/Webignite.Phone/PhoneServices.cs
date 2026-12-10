using Webignite.Data;
using Webignite.Mail;

namespace Webignite.Phone;

/// <summary>
/// Everything the phone's screens share: its own database (the same tables as the PC, kept only on the phone),
/// the mail service the PC uses, and the phone itself. Mail goes straight between the phone and the mail server;
/// nothing passes through the sync server.
/// </summary>
public sealed class PhoneServices : IAsyncDisposable
{
    public PhoneServices(IPhone phone, TimeProvider? clock = null)
    {
        Phone = phone;
        Clock = clock ?? TimeProvider.System;
        Directory.CreateDirectory(phone.DataFolder);
        Store = new LocalStore(Path.Combine(phone.DataFolder, "ignis-phone.db"), new Vault(phone.VaultKey()), Clock);
        Mail = new MailService(Store, phone.Secrets);
    }

    public IPhone Phone { get; }
    public TimeProvider Clock { get; }
    public LocalStore Store { get; }
    public MailService Mail { get; }

    public DateTimeOffset Now => Clock.GetLocalNow();

    public async ValueTask DisposeAsync()
    {
        await Mail.DisposeAsync();
        Store.Dispose();
    }
}
