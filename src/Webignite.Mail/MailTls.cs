using System.Collections.Concurrent;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using MailKit;
using MailKit.Security;

namespace Webignite.Mail;

/// <summary>
/// How a mail server's certificate is checked, the same on a PC and a phone. A certificate is accepted when it is
/// valid, or when the only doubt is that whether it was withdrawn couldn't be found out (the authority's list
/// couldn't be reached, which Android often can't do for certificates that only offer a list to download, as Let's
/// Encrypt's now do); browsers accept those too. A withdrawn, expired, untrusted or wrongly named certificate is
/// refused, and the reason is kept so the note on screen can say it.
/// </summary>
public static class MailTls
{
    private static readonly ConcurrentDictionary<string, string> Reasons = new();

    /// <summary>Puts this check on a mail client before it connects.</summary>
    public static T Checked<T>(T client) where T : MailKit.MailService
    {
        client.ServerCertificateValidationCallback = Check;
        return client;
    }

    /// <summary>
    /// How the connection is encrypted: from the start on the ports for that (993, 465), else by STARTTLS, and never
    /// not at all, as the password goes over it. A server that offers no encryption is refused rather than trusted
    /// (<see cref="NotEncrypted"/>); so is a network that hides the offer. Only a server on this very PC may go without.
    /// </summary>
    public static SecureSocketOptions Security(string host, int port) =>
        port is 993 or 465 ? SecureSocketOptions.SslOnConnect
        : host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || (System.Net.IPAddress.TryParse(host, out var address) && System.Net.IPAddress.IsLoopback(address))
            ? SecureSocketOptions.StartTlsWhenAvailable
        : SecureSocketOptions.StartTls;

    public const string NotEncrypted = "The mail server doesn't offer an encrypted connection on that port, so your password wasn't sent to it. "
        + "Try port 993 for incoming mail and 465 for outgoing, or ask whoever hosts the mailbox.";

    private static bool Check(object sender, X509Certificate? certificate, X509Chain? chain, SslPolicyErrors errors)
    {
        var flags = chain?.ChainStatus.Select(status => status.Status) ?? [];
        if (Problem(errors, flags) is not { } problem)
            return true;
        if (certificate is not null)
        {
            if (Reasons.Count > 20)
                Reasons.Clear();
            Reasons[certificate.GetCertHashString()] = problem;
        }
        return false;
    }

    /// <summary>Why a refused certificate was refused, for the note on screen; null if it isn't known.</summary>
    public static string? Reason(SslHandshakeException e) =>
        e.ServerCertificate is { } certificate && Reasons.TryGetValue(certificate.GetCertHashString(), out var reason) ? reason : null;

    /// <summary>What is wrong with a certificate in plain words, or null when it can be trusted.</summary>
    public static string? Problem(SslPolicyErrors errors, IEnumerable<X509ChainStatusFlags> chain)
    {
        if (errors == SslPolicyErrors.None)
            return null;
        if (errors.HasFlag(SslPolicyErrors.RemoteCertificateNotAvailable))
            return "The server sent no certificate.";
        if (errors.HasFlag(SslPolicyErrors.RemoteCertificateNameMismatch))
            return "The certificate is for a different server name, so check the server name in the mailbox's settings.";
        var flags = chain.Aggregate(X509ChainStatusFlags.NoError, (all, flag) => all | flag)
                    & ~(X509ChainStatusFlags.RevocationStatusUnknown | X509ChainStatusFlags.OfflineRevocation);
        if (flags == X509ChainStatusFlags.NoError)
            return null;
        if (flags.HasFlag(X509ChainStatusFlags.Revoked))
            return "The certificate has been withdrawn by the authority that issued it.";
        if (flags.HasFlag(X509ChainStatusFlags.NotTimeValid))
            return "The certificate has expired, or the date on this device is wrong.";
        if (flags.HasFlag(X509ChainStatusFlags.PartialChain))
            return "The server doesn't send the certificates that link its own to a trusted authority.";
        if (flags.HasFlag(X509ChainStatusFlags.UntrustedRoot))
            return "The certificate isn't from an authority this device trusts (it may be made by the server itself).";
        return "The certificate isn't valid (" + flags + ").";
    }
}
