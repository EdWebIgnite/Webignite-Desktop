using Webignite.Core.Accounts;
using Webignite.Core.Sync;

namespace Webignite.Server;

/// <summary>Handing out the next number in a list, only ever within the caller's own workspace.</summary>
public sealed class NumberService(ServerStore store)
{
    public Result<NumberReply> Give(string accountId, NumberRequest request)
    {
        if (store.MembershipOf(accountId) is not { } membership)
            return Outcome.Fail<NumberReply>(StatusCodes.Status403Forbidden, "You're not in a workspace.");
        if (!NumberLimits.NameIsFine(request.List) || !NumberLimits.NameIsFine(request.For))
            return Outcome.Fail<NumberReply>(StatusCodes.Status400BadRequest, "That isn't a list or document the server knows.");
        if (!NumberLimits.AtLeastIsFine(request.AtLeast))
            return Outcome.Fail<NumberReply>(StatusCodes.Status400BadRequest, "That number is out of range.");
        var value = store.GiveNumber(membership.WorkspaceId, request.List!, request.For!, request.AtLeast);
        return value > NumberLimits.Highest
            ? Outcome.Fail<NumberReply>(StatusCodes.Status409Conflict, "This list has run out of numbers.")
            : new Result<NumberReply>(new NumberReply(value));
    }
}
