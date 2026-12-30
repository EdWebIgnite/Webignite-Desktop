using Webignite.Core.Mail;
using Webignite.Xero;
using Webignite.Xero.Auth;

namespace Webignite.Services;

/// <summary>
/// Signs a mailbox in on Microsoft's own page (<see cref="MicrosoftMail"/>): the person's browser opens, they sign in
/// there, and Microsoft sends a one-time code back to this PC, which is swapped for the tokens. Ignis never sees the
/// password. No client secret: the code is tied to this sign-in with PKCE, as for any desktop app.
/// </summary>
public sealed class MicrosoftMailSignIn(HttpClient http, string? clientId = null)
{
    private readonly string clientId = clientId ?? MicrosoftMail.ClientId;

    /// <summary>The port to wait on; a free one is found when this is left at 0. Microsoft allows any port on localhost.</summary>
    public int Port { get; init; }

    /// <summary>
    /// Opens Microsoft's sign-in for <paramref name="address"/> and waits for the person to finish. Gives the tokens,
    /// or says in <see cref="MicrosoftTokens.Problem"/> why not.
    /// </summary>
    public async Task<MicrosoftTokens> SignInAsync(string address, Func<Uri, Task> openBrowser, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(openBrowser);
        if (clientId.Length == 0)
            return new MicrosoftTokens { Problem = "This copy of Ignis can't sign in to Microsoft's mail yet." };
        var port = Port > 0 ? Port : LoopbackReceiver.FreePort();
        var redirect = $"http://localhost:{port}";
        var verifier = Pkce.NewVerifier();
        var state = Pkce.NewState();
        string code;
        try
        {
            using var receiver = new LoopbackReceiver(port, "Microsoft", path: "");
            await openBrowser(MicrosoftMail.SignInPage(clientId, redirect, state, Pkce.Challenge(verifier), address));
            code = await receiver.WaitForCodeAsync(state, cancel);
        }
        catch (XeroException e)
        {
            return new MicrosoftTokens { Problem = e.Message };
        }
        catch (System.Net.HttpListenerException e)
        {
            return new MicrosoftTokens { Problem = "Couldn't wait for Microsoft's answer on this PC: " + e.Message };
        }
        try
        {
            using var content = new FormUrlEncodedContent(MicrosoftMail.ForCode(clientId, code, redirect, verifier));
            using var response = await http.PostAsync(MicrosoftMail.TokenAddress, content, cancel);
            var tokens = MicrosoftMail.Read(await response.Content.ReadAsStringAsync(cancel));
            // Without a refresh token the mailbox would stop working within the hour.
            return tokens.Problem is null && tokens.Refresh is null
                ? new MicrosoftTokens { Problem = "Microsoft didn't let Ignis stay signed in. Try again, and say yes when it asks." }
                : tokens;
        }
        catch (Exception e) when (e is HttpRequestException or IOException || (e is OperationCanceledException && !cancel.IsCancellationRequested))
        {
            return new MicrosoftTokens { Problem = "Couldn't reach Microsoft to finish signing in. Check the internet connection." };
        }
    }
}
