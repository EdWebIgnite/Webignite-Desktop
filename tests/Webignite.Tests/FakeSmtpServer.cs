using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Webignite.Tests;

/// <summary>A small server for outgoing mail on this PC for tests: it takes any sign-in and keeps what it is sent.</summary>
internal sealed class FakeSmtpServer : IAsyncDisposable
{
    private readonly TcpListener listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource stop = new();
    private readonly Task serving;
    private readonly List<string> sent = [];

    /// <summary>Whether a sign-in name is let in. Everyone is when null.</summary>
    public Func<string, bool>? LetsIn { get; init; }

    /// <summary>The names that tried to sign in, in order.</summary>
    public IReadOnlyList<string> SignIns
    {
        get
        {
            lock (sent)
                return [.. signIns];
        }
    }

    private readonly List<string> signIns = [];

    /// <summary>Hangs up once it has the whole mail, before saying whether it took it.</summary>
    public bool DropsAfterMail { get; set; }

    public FakeSmtpServer()
    {
        listener.Start();
        serving = Task.Run(ServeAsync);
    }

    public int Port => ((IPEndPoint)listener.LocalEndpoint).Port;

    /// <summary>The mail it was given, whole.</summary>
    public IReadOnlyList<string> Sent
    {
        get
        {
            lock (sent)
                return [.. sent];
        }
    }

    private async Task ServeAsync()
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                using var client = await listener.AcceptTcpClientAsync(stop.Token);
                await ServeOneAsync(client, stop.Token);
            }
            catch (Exception e) when (e is IOException)
            {
                // The client hung up; the next one is served.
            }
            catch (Exception e) when (e is ObjectDisposedException or SocketException or OperationCanceledException)
            {
                return;
            }
        }
    }

    private async Task ServeOneAsync(TcpClient client, CancellationToken cancel)
    {
        using var stream = client.GetStream();
        using var reader = new StreamReader(stream, Encoding.ASCII);
        using var writer = new StreamWriter(stream, Encoding.ASCII) { NewLine = "\r\n", AutoFlush = true };
        await writer.WriteLineAsync("220 ready");
        while (await reader.ReadLineAsync(cancel) is { } line)
        {
            switch (line.Split(' ')[0].ToUpperInvariant())
            {
                case "EHLO":
                    await writer.WriteLineAsync("250-here");
                    await writer.WriteLineAsync("250 AUTH PLAIN");
                    break;
                case "AUTH":
                    // AUTH PLAIN with the name and password in one go, as base64 of "\0name\0password".
                    var who = line.Split(' ') is [_, _, var packed] ? Encoding.UTF8.GetString(Convert.FromBase64String(packed)).Split('\0').ElementAtOrDefault(1) ?? "" : "";
                    lock (sent)
                        signIns.Add(who);
                    await writer.WriteLineAsync(LetsIn?.Invoke(who) == false ? "535 not let in" : "235 in");
                    break;
                case "DATA":
                    await writer.WriteLineAsync("354 go on");
                    var mail = new StringBuilder();
                    while (await reader.ReadLineAsync(cancel) is { } part && part != ".")
                        mail.Append(part).Append('\n');
                    lock (sent)
                        sent.Add(mail.ToString());
                    if (DropsAfterMail)
                        return;
                    await writer.WriteLineAsync("250 taken");
                    break;
                case "QUIT":
                    await writer.WriteLineAsync("221 bye");
                    return;
                default:
                    await writer.WriteLineAsync("250 ok");
                    break;
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        await stop.CancelAsync();
        listener.Stop();
        await Task.WhenAny(serving, Task.Delay(TimeSpan.FromSeconds(3)));
        stop.Dispose();
    }
}
