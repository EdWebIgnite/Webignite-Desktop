using System.Net.Sockets;
using MailKit;
using MailKit.Net.Imap;

namespace Webignite.Mail;

/// <summary>When a mail server job is tried once more after the connection dropped.</summary>
internal static class MailRetry
{
    /// <summary>
    /// Once only, and only for a dropped connection (common after the PC sleeps). A job that adds something to
    /// the server is tried again only if it never started, since it may have landed before the line dropped.
    /// </summary>
    /// <param name="reused">
    /// The connection was open from an earlier job. A phone's network forgets a quiet connection without telling either
    /// end, and the next job then waits a minute for an answer that never comes: that one is tried again on a fresh
    /// connection too, when it can be repeated. A server that doesn't answer a fresh connection isn't asked twice.
    /// </param>
    public static bool TryAgain(int attempt, bool jobStarted, bool repeatable, Exception error, bool reused = false) =>
        attempt == 0 && ((repeatable || !jobStarted)
            && error is IOException or SocketException or ServiceNotConnectedException or ImapProtocolException
            || repeatable && reused && error is TimeoutException);
}
