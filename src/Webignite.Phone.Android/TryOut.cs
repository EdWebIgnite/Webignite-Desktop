using System.Text;
using Webignite.Core.Mail;

namespace Webignite.Phone.Android;

/// <summary>
/// Made-up mail for trying a build on an emulator, where there's no mailbox to sign in to. Only compiled in with
/// -p:TryOut=true, which the android workflow uses to see that the app starts, scrolls and opens mail; it is never in
/// an app people get.
/// </summary>
internal static class TryOut
{
    public static void Fill(AndroidPhone phone)
    {
        if (File.Exists(Path.Combine(phone.DataFolder, "ignis-phone.db")))
            return;
        var services = new PhoneServices(phone);
        var store = services.Store;
        // Nothing listens there, so nothing leaves the emulator.
        var account = store.SaveMailAccount(new MailAccount
        {
            Id = "tryout", DisplayName = "Try out", Address = "tryout@webignite.example",
            ImapHost = "127.0.0.1", ImapPort = 1, SmtpHost = "127.0.0.1", SmtpPort = 1,
        });
        store.SaveMailFolder(new MailFolder { AccountId = account.Id, Path = "INBOX", Name = "Inbox", Role = FolderRole.Inbox });
        store.SaveMailSummaries([.. Enumerable.Range(1, 500).Select(n => new MailSummary
        {
            AccountId = account.Id, Folder = "INBOX", Uid = (uint)n, Date = DateTimeOffset.Now.AddHours(n - 500), Seen = n % 4 != 0,
            HasAttachments = n % 5 == 0, Size = 2000,
            From = new MailPerson("Sender " + n, "sender@example.com"), To = [new MailPerson("Try out", account.Address)],
            Subject = "Mail number " + n,
            Preview = "Hi, the form on the contact page sends nothing since yesterday. I've tried it on my phone and on the PC.",
        })]);
        // Further down than the check ever leaves the list, as a mail without words opens blank.
        for (var n = 350; n <= 500; n++)
            store.SaveMailBody(account.Id, "INBOX", (uint)n, Encoding.UTF8.GetBytes(
                $"From: Sender {n} <sender@example.com>\r\nTo: tryout@webignite.example\r\nSubject: Mail number {n}\r\nMIME-Version: 1.0\r\n" +
                "Content-Type: text/html; charset=utf-8\r\n\r\n" +
                // Every other one locks its page, as newsletters do: it has to scroll all the same.
                (n % 2 == 1 ? "<html><head><style>html,body{height:100%;overflow:hidden}</style></head><body>" : "<html><body>") +
                $"<h1>Mail number {n}</h1><p>{string.Concat(Enumerable.Repeat($"Words of mail {n} to scroll through. ", 200))}</p></body></html>\r\n"));
        services.DisposeAsync().AsTask().GetAwaiter().GetResult();
    }

    private static ViewModels.PhoneShell? followed;

    /// <summary>Says in Android's log which screen is up, and which mail, as a picture of the screen can't tell the check.</summary>
    public static void Follow(ViewModels.PhoneShell? shell)
    {
        if (shell is null || shell == followed)
            return;
        followed = shell;
        shell.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(shell.Current))
                Say(shell);
        };
        Say(shell);
    }

    private static void Say(ViewModels.PhoneShell shell) => global::Android.Util.Log.Info("IgnisTryOut",
        "Shows " + (shell.Current is ViewModels.ReaderViewModel mail ? mail.Summary.Subject : shell.Current?.GetType().Name));
}
