using Webignite.Core.Accounts;
using Webignite.Core.Sync;

namespace Webignite.Server;

/// <summary>The account and sync endpoints, under /api.</summary>
public static class AccountEndpoints
{
    public static void Map(WebApplication app)
    {
        var open = app.MapGroup("/api").RequireRateLimiting("sign-in");
        open.MapPost("/kdf", (EmailRequest request, AccountService accounts) => Results.Ok(accounts.Kdf(request.Email ?? "")));
        open.MapPost("/accounts", (SignUpRequest request, AccountService accounts) => Reply(accounts.SignUp(request)));
        open.MapPost("/sessions", (HttpContext http, SignInRequest request, AccountService accounts) => Reply(accounts.SignIn(request, Address(http))));
        open.MapPost("/sessions/refresh", (RefreshRequest request, AccountService accounts) => Reply(accounts.Refresh(request)));
        open.MapPost("/sessions/pair/redeem", (RedeemPairRequest request, AccountService accounts) => Reply(accounts.RedeemPairing(request)));
        open.MapPost("/invites/open", (OpenInviteRequest request, AccountService accounts) => Reply(accounts.OpenInvite(request.Code)));
        open.MapPost("/recovery/key", (RecoveryRequest request, AccountService accounts) => Reply(accounts.RecoveryKey(request)));
        open.MapPost("/recovery/reset", (HttpContext http, ResetRequest request, AccountService accounts) => Reply(accounts.Reset(request, Address(http))));

        var signedIn = app.MapGroup("/api").RequireRateLimiting("signed-in");
        signedIn.MapDelete("/sessions/current", (HttpContext http, AccountService accounts) =>
            SignedIn(http, accounts, session => { accounts.SignOut(session); return Results.NoContent(); }));
        signedIn.MapPost("/sessions/others/sign-out", (HttpContext http, AccountService accounts) =>
            SignedIn(http, accounts, session => { accounts.SignOutOthers(session); return Results.NoContent(); }));
        signedIn.MapPost("/sessions/pair", (HttpContext http, PairRequest request, AccountService accounts) =>
            SignedIn(http, accounts, session => Reply(accounts.StartPairing(session, request.WrappedKey))));
        signedIn.MapPost("/account/password", (HttpContext http, ChangePasswordRequest request, AccountService accounts) =>
            SignedIn(http, accounts, session => Reply(accounts.ChangePassword(session, request, Address(http)), noContent: true)));
        signedIn.MapPost("/workspace/members/remove", (HttpContext http, RemoveMemberRequest request, AccountService accounts) =>
            SignedIn(http, accounts, session => Reply(accounts.RemoveMember(session.AccountId, request.Email))));
        signedIn.MapGet("/account", (HttpContext http, AccountService accounts) =>
            SignedIn(http, accounts, session => Results.Ok(accounts.Info(session.AccountId))));
        signedIn.MapPost("/two-factor", (HttpContext http, AccountService accounts) =>
            SignedIn(http, accounts, session => Reply(accounts.StartTwoFactor(session.AccountId))));
        signedIn.MapPost("/two-factor/confirm", (HttpContext http, CodeRequest request, AccountService accounts) =>
            SignedIn(http, accounts, session => Reply(accounts.ConfirmTwoFactor(session.AccountId, request.Code ?? ""))));
        signedIn.MapPost("/two-factor/off", (HttpContext http, CodeRequest request, AccountService accounts) =>
            SignedIn(http, accounts, session => Reply(accounts.StopTwoFactor(session, request.Code ?? "", Address(http)), noContent: true)));
        signedIn.MapPost("/workspace/invites", (HttpContext http, InviteRequest request, AccountService accounts) =>
            SignedIn(http, accounts, session => Reply(accounts.Invite(session.AccountId, request.WrappedKey, request.SecretCheck))));
        signedIn.MapGet("/licence", (HttpContext http, AccountService accounts, LicenceService licences) =>
            SignedIn(http, accounts, session => Reply(licences.For(session.AccountId))));
        signedIn.MapPost("/sync/push", (HttpContext http, PushRequest request, AccountService accounts, SyncService sync) =>
            SignedIn(http, accounts, session => Reply(sync.Push(session.AccountId, request))));
        signedIn.MapPost("/sync/pull", (HttpContext http, PullRequest request, AccountService accounts, SyncService sync) =>
            SignedIn(http, accounts, session => Reply(sync.Pull(session.AccountId, request))));
        signedIn.MapPost("/numbers/next", (HttpContext http, NumberRequest request, AccountService accounts, NumberService numbers) =>
            SignedIn(http, accounts, session => Reply(numbers.Give(session.AccountId, request))));
        signedIn.MapPost("/activity", (HttpContext http, ActivityRequest request, AccountService accounts, ActivityService activity) =>
            SignedIn(http, accounts, session => Reply(activity.Note(session.AccountId, request), noContent: true)));
        signedIn.MapGet("/workspace/activity", (HttpContext http, AccountService accounts, ActivityService activity) =>
            SignedIn(http, accounts, session => Reply(activity.Team(session.AccountId))));
        signedIn.MapGet("/workspace/space", (HttpContext http, AccountService accounts, SpaceService space) =>
            SignedIn(http, accounts, session => Reply(space.Space(session.AccountId))));
        signedIn.MapPost("/workspace/clear", (HttpContext http, ClearRequest request, AccountService accounts, SpaceService space) =>
            SignedIn(http, accounts, session => Reply(space.Clear(session.AccountId, request))));
        signedIn.MapPost("/workspace/compact", (HttpContext http, AccountService accounts, SpaceService space) =>
            SignedIn(http, accounts, session => Reply(space.Compact(session.AccountId), noContent: true)));
    }

    public sealed record EmailRequest(string? Email);

    // Who's calling, as Caddy passed it on, for counting wrong tries per address.
    private static string Address(HttpContext http) => http.Connection.RemoteIpAddress?.ToString() ?? "unknown";

    private static IResult Reply<T>(Result<T> result, bool noContent = false) =>
        result.Problem is { } problem ? Results.Json(problem, statusCode: result.Status)
        : noContent ? Results.NoContent()
        : Results.Ok(result.Value);

    private static IResult SignedIn(HttpContext http, AccountService accounts, Func<ServerStore.Session, IResult> then)
    {
        var header = http.Request.Headers.Authorization.ToString();
        var token = header.StartsWith("Bearer ", StringComparison.Ordinal) ? header["Bearer ".Length..].Trim() : null;
        return accounts.Authenticate(token) is { } session
            ? then(session)
            : Results.Json(new Problem("Sign in again."), statusCode: StatusCodes.Status401Unauthorized);
    }
}
