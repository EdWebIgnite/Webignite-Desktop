using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Webignite.Core.Mail;
using Webignite.Data;
using Webignite.Mail;

namespace Webignite.Tests;

/// <summary>
/// The folder list comes from the server whole, folders inside folders included. Folders two levels down (Finance,
/// then Banking &amp; Payments inside it) were once left out, so they and their mail vanished from Ignis while still on
/// the server.
/// </summary>
public sealed class MailFolderListTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("webignite-").FullName;
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Folders_inside_folders_inside_the_inbox_are_listed_and_kept()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var server = Task.Run(() => ServeAsync(listener, Cancel), Cancel);

        using var store = new LocalStore(Path.Combine(folder, "test.db"), new Vault(RandomNumberGenerator.GetBytes(32)));
        var account = new MailAccount { Id = "eddie", DisplayName = "Eddie", Address = "eddie@webignite.co.za", ImapHost = "127.0.0.1", ImapPort = port, SmtpHost = "127.0.0.1" };
        store.SaveMailAccount(account);
        var secrets = new MemorySecretStore();
        secrets.Write(MailService.SecretName(account), "karoo");
        var mail = new MailService(store, secrets);

        await mail.SyncAccountAsync(account, Cancel);

        var paths = store.ListMailFolders("eddie").Select(f => f.Path).ToList();
        Assert.Contains("INBOX.Finance", paths);
        Assert.Contains("INBOX.Finance.Banking & Payments", paths);
        Assert.Contains("INBOX.Development.GitHub", paths);
        Assert.Contains("INBOX.Other.Old", paths);
        Assert.Equal("Banking & Payments", store.ListMailFolders("eddie").Single(f => f.Path == "INBOX.Finance.Banking & Payments").Name);
        Assert.Equal(FolderRole.Trash, store.ListMailFolders("eddie").Single(f => f.Path == "INBOX.Trash").Role);

        await mail.DisposeAsync();
        listener.Stop();
        await Task.WhenAny(server, Task.Delay(TimeSpan.FromSeconds(3), Cancel));
    }

    // A mail server laid out as xneelo's is: every folder under "INBOX." with "." between levels, an ampersand sent as
    // "&-". A LIST with "%" answers one level down only, as servers do; one with "*" answers every level.
    private static readonly string[] Folders =
    [
        "INBOX.Trash", "INBOX.Sent", "INBOX.Drafts", "INBOX.Finance", "INBOX.Finance.Banking &- Payments",
        "INBOX.Development", "INBOX.Development.GitHub", "INBOX.Other", "INBOX.Other.Old",
    ];

    private static async Task ServeAsync(TcpListener listener, CancellationToken cancel)
    {
        while (!cancel.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(cancel);
            }
            catch (Exception e) when (e is ObjectDisposedException or SocketException or OperationCanceledException)
            {
                return;
            }
            using (client)
                await ServeOneAsync(client, cancel);
        }
    }

    private static async Task ServeOneAsync(TcpClient client, CancellationToken cancel)
    {
        using var stream = client.GetStream();
        using var reader = new StreamReader(stream, Encoding.ASCII);
        using var writer = new StreamWriter(stream, Encoding.ASCII) { NewLine = "\r\n", AutoFlush = true };
        const string capabilities = "IMAP4rev1 NAMESPACE UIDPLUS";
        await writer.WriteLineAsync($"* OK [CAPABILITY {capabilities}] Ready");
        try
        {
            while (await reader.ReadLineAsync(cancel) is { } line)
            {
                var space = line.IndexOf(' ', StringComparison.Ordinal);
                if (space < 0)
                    continue;
                var tag = line[..space];
                var command = line[(space + 1)..];
                var verb = command.Split(' ')[0].ToUpperInvariant();
                switch (verb)
                {
                    case "CAPABILITY":
                        await writer.WriteLineAsync($"* CAPABILITY {capabilities}");
                        await writer.WriteLineAsync($"{tag} OK done");
                        break;
                    case "LOGIN":
                        await writer.WriteLineAsync($"{tag} OK [CAPABILITY {capabilities}] Signed in");
                        break;
                    case "NAMESPACE":
                        await writer.WriteLineAsync("* NAMESPACE ((\"INBOX.\" \".\")) NIL NIL");
                        await writer.WriteLineAsync($"{tag} OK done");
                        break;
                    case "LIST" or "LSUB":
                        await ListAsync(writer, verb, command);
                        await writer.WriteLineAsync($"{tag} OK done");
                        break;
                    case "EXAMINE" or "SELECT":
                        await writer.WriteLineAsync("* FLAGS (\\Seen \\Deleted)");
                        await writer.WriteLineAsync("* 0 EXISTS");
                        await writer.WriteLineAsync("* 0 RECENT");
                        await writer.WriteLineAsync("* OK [UIDVALIDITY 1] ok");
                        await writer.WriteLineAsync("* OK [UIDNEXT 1] ok");
                        await writer.WriteLineAsync($"{tag} OK [READ-ONLY] done");
                        break;
                    case "UID" when command.Contains("SEARCH", StringComparison.OrdinalIgnoreCase):
                        await writer.WriteLineAsync("* SEARCH");
                        await writer.WriteLineAsync($"{tag} OK done");
                        break;
                    case "LOGOUT":
                        await writer.WriteLineAsync("* BYE");
                        await writer.WriteLineAsync($"{tag} OK done");
                        return;
                    default:
                        await writer.WriteLineAsync($"{tag} OK done");
                        break;
                }
            }
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException)
        {
            // The client hung up.
        }
    }

    private static async Task ListAsync(StreamWriter writer, string verb, string command)
    {
        // The pattern is the last word: "" for the delimiter, INBOX, INBOX.% or INBOX.*, quoted or not.
        var pattern = command[(command.LastIndexOf(' ') + 1)..].Trim('"');
        if (pattern.Length == 0)
        {
            await writer.WriteLineAsync($"* {verb} (\\Noselect) \".\" \"\"");
            return;
        }
        if (pattern.Equals("INBOX", StringComparison.OrdinalIgnoreCase))
        {
            await writer.WriteLineAsync($"* {verb} (\\HasChildren) \".\" INBOX");
            return;
        }
        var oneLevel = pattern.EndsWith('%');
        var prefix = pattern.TrimEnd('%', '*');
        foreach (var name in Folders.Where(f => f.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            && (!oneLevel || !f[prefix.Length..].Contains('.', StringComparison.Ordinal))))
        {
            var children = Folders.Any(f => f.StartsWith(name + ".", StringComparison.Ordinal)) ? "\\HasChildren" : "\\HasNoChildren";
            await writer.WriteLineAsync($"* {verb} ({children}) \".\" \"{name}\"");
        }
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(folder, recursive: true);
    }
}
