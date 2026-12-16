using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using Webignite.Mail;

namespace Webignite.Tests;

public class MailTlsTests
{
    [Fact]
    public void A_valid_certificate_is_trusted() =>
        Assert.Null(MailTls.Problem(SslPolicyErrors.None, []));

    [Fact]
    public void A_certificate_whose_withdrawal_list_couldnt_be_reached_is_trusted_as_a_browser_would() =>
        Assert.Null(MailTls.Problem(SslPolicyErrors.RemoteCertificateChainErrors,
            [X509ChainStatusFlags.RevocationStatusUnknown, X509ChainStatusFlags.OfflineRevocation]));

    [Fact]
    public void A_withdrawn_certificate_is_refused_and_says_so() =>
        Assert.Contains("withdrawn", MailTls.Problem(SslPolicyErrors.RemoteCertificateChainErrors,
            [X509ChainStatusFlags.Revoked, X509ChainStatusFlags.RevocationStatusUnknown]), StringComparison.Ordinal);

    [Fact]
    public void A_server_that_leaves_out_the_linking_certificates_is_refused_and_says_so() =>
        Assert.Contains("link", MailTls.Problem(SslPolicyErrors.RemoteCertificateChainErrors,
            [X509ChainStatusFlags.PartialChain, X509ChainStatusFlags.RevocationStatusUnknown]), StringComparison.Ordinal);

    [Fact]
    public void A_certificate_for_another_name_is_refused_even_if_its_chain_is_fine() =>
        Assert.Contains("server name", MailTls.Problem(SslPolicyErrors.RemoteCertificateNameMismatch, []), StringComparison.Ordinal);

    [Fact]
    public void An_expired_certificate_is_refused() =>
        Assert.Contains("expired", MailTls.Problem(SslPolicyErrors.RemoteCertificateChainErrors,
            [X509ChainStatusFlags.NotTimeValid]), StringComparison.Ordinal);
}
