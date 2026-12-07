using Webignite.Core.Accounts;

namespace Webignite.Server;

/// <summary>
/// When each person last used Ignis. Everyone's Ignis sends its own time; only the workspace's owner can read them,
/// and nobody else is told they exist.
/// </summary>
public sealed class ActivityService(ServerStore store, TimeProvider clock)
{
    public Result<object> Note(string accountId, ActivityRequest request)
    {
        if (store.MembershipOf(accountId) is null)
            return Outcome.Fail<object>(StatusCodes.Status403Forbidden, "You're not in a workspace.");
        store.NoteActivity(accountId, request.LastUsed, clock.GetUtcNow());
        return new Result<object>(new { });
    }

    public Result<TeamActivity> Team(string accountId) =>
        store.MembershipOf(accountId) is { Role: AccountRoles.Owner } membership
            ? new Result<TeamActivity>(new TeamActivity(store.Activity(membership.WorkspaceId)))
            : Outcome.Fail<TeamActivity>(StatusCodes.Status403Forbidden, "Only the workspace's owner can see this.");
}
