using Webignite.Core.Documents;
using Webignite.Data;

namespace Webignite.Services;

/// <summary>Where a number came from, or why the server didn't give one.</summary>
public enum NumberSource
{
    /// <summary>Not signed in to sync: the PC numbers on its own, as there's nobody to clash with.</summary>
    Here,

    /// <summary>The sync server gave it, from the workspace's one list.</summary>
    Server,

    /// <summary>The sync server is a version from before it gave numbers: the PC numbers on its own until it's updated.</summary>
    ServerTooOld,

    /// <summary>The server couldn't be reached: nothing is numbered until it can be.</summary>
    NoSignal,

    /// <summary>The server said no, in its own words.</summary>
    Refused,
}

/// <summary>A number given, or null with why not: number it here when <see cref="NumberHere"/>.</summary>
public sealed record GivenNumber(string? Number, NumberSource From, string? Problem = null)
{
    /// <summary>The PC gives the number itself, working it out as it always has.</summary>
    public bool NumberHere => From is NumberSource.Here or NumberSource.ServerTooOld;
}

/// <summary>
/// Gets a quote's, invoice's or credit note's number from the sync server while signed in to sync
/// (<see cref="SharedNumbers"/>), so every PC in the workspace counts in one list. Remembers when the server is too old
/// to give numbers, so Settings can say it needs updating.
/// </summary>
public sealed class NumberGiver(LocalStore store, Func<AccountClient> account, Func<bool> signedIn)
{
    private const string TooOldName = "numbers-server-too-old";

    /// <summary>The server answered as one from before it gave numbers; cleared once it gives one.</summary>
    public bool ServerTooOld => store.GetSetting<bool?>(TooOldName) ?? false;

    /// <summary>Whether numbers come from the server: signed in to sync, with the workspace's key on this PC.</summary>
    public bool Shared => signedIn() && account().HasWorkspaceKey;

    /// <summary>
    /// The number for a document, from the number it would get here (<paramref name="next"/>). Not shared, it's
    /// <see cref="NumberSource.Here"/> and the PC numbers it as it always has.
    /// </summary>
    public async Task<GivenNumber> AskAsync(string list, string? companyId, string next, string documentId, CancellationToken cancel = default)
    {
        if (!Shared || account().WorkspaceKey is not { } key)
            return new GivenNumber(null, NumberSource.Here);
        if (SharedNumbers.For(list, companyId, next, documentId, key) is not { } ask)
            return new GivenNumber(null, NumberSource.Here);
        var reply = await account().NextNumberAsync(ask.Request, cancel);
        if (reply.Value is { } given)
        {
            if (ServerTooOld)
                store.SetSetting<bool?>(TooOldName, false);
            return new GivenNumber(ask.Write(given.Value), NumberSource.Server);
        }
        // A server from before numbers has no such address, so it answers 404 with nothing more to say.
        if (reply.Status == 404)
        {
            store.SetSetting<bool?>(TooOldName, true);
            return new GivenNumber(null, NumberSource.ServerTooOld);
        }
        return reply.Unreachable
            ? new GivenNumber(null, NumberSource.NoSignal, NoSignal)
            : new GivenNumber(null, NumberSource.Refused, $"The sync server didn't give it a number: {reply.Problem}");
    }

    public const string NoSignal = "It needs a number from the sync server, which can't be reached. Check your internet connection and try again.";

    public const string UpdateTheServer = "Update the sync server so every PC shares one list of numbers. Until then each PC numbers on its own, and two could use the same number.";
}
