using Webignite.Core.Accounts;
using Webignite.Core.Sync;

namespace Webignite.Server;

/// <summary>
/// The space the workspace takes on the server, and clearing old file parts. Only the workspace's owner can do
/// either; anyone else is refused and learns nothing.
/// </summary>
public sealed class SpaceService(ServerStore store, string backupsFolder)
{
    private static readonly SemaphoreSlim Compacting = new(1, 1);

    public Result<ServerSpace> Space(string accountId) =>
        Owned(accountId) is { } workspace
            ? new Result<ServerSpace>(new ServerSpace(store.SpaceByKind(workspace), store.DatabaseBytes(), BackupsBytes()))
            : Outcome.Fail<ServerSpace>(StatusCodes.Status403Forbidden, OwnerOnly);

    public Result<ClearReply> Clear(string accountId, ClearRequest request)
    {
        if (Owned(accountId) is not { } workspace)
            return Outcome.Fail<ClearReply>(StatusCodes.Status403Forbidden, OwnerOnly);
        if (!ServerSpaceRules.IsFine(request))
            return Outcome.Fail<ClearReply>(StatusCodes.Status400BadRequest, "Only parts of files can be cleared, a few hundred at a time.");
        return new Result<ClearReply>(store.ClearParts(workspace, request.Parts));
    }

    /// <summary>Hands the space freed back to the disk, once a clear is done. One at a time.</summary>
    public Result<object> Compact(string accountId)
    {
        if (Owned(accountId) is null)
            return Outcome.Fail<object>(StatusCodes.Status403Forbidden, OwnerOnly);
        Compacting.Wait();
        try
        {
            store.Compact();
        }
        finally
        {
            Compacting.Release();
        }
        return new Result<object>(new { });
    }

    private const string OwnerOnly = "Only the workspace's owner can see or clear this.";

    private string? Owned(string accountId) =>
        store.MembershipOf(accountId) is { Role: AccountRoles.Owner } membership ? membership.WorkspaceId : null;

    private long BackupsBytes() =>
        Directory.Exists(backupsFolder) ? Directory.GetFiles(backupsFolder).Sum(f => new FileInfo(f).Length) : 0;
}
