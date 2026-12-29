using Webignite.Core.Chat;
using Webignite.Core.Projects;
using Webignite.Data;

namespace Webignite.Services;

/// <summary>
/// Chat between the two of you: sending messages with files, reading them back, and how far this PC has read.
/// Messages go to the other PC with the next sync, locked like everything else.
/// </summary>
public sealed class ChatService(LocalStore store, TimeProvider? clock = null)
{
    private const string ReadName = "chat-read";
    private const string AnnouncedName = "chat-announced";
    private readonly TimeProvider clock = clock ?? TimeProvider.System;

    private TeamSettings Team => store.GetSetting<TeamSettings>("team") ?? new TeamSettings();

    public string? MyId => Team.Me?.Id;

    /// <summary>The name to show for a writer: "You", or the partner's name.</summary>
    public string NameOf(string personId) => personId == MyId ? "You" : Team.Partner is { } partner && partner.Id == personId ? partner.Name : "Your partner";

    public string PartnerName => Team.Partner?.Name ?? "your partner";

    /// <summary>Messages shown at first, and how many more Show earlier messages brings each time.</summary>
    public const int Shown = 500;

    /// <summary>The newest messages, oldest first.</summary>
    public IReadOnlyList<ChatMessage> Messages(int most = Shown) => store.ListChatMessages(most);

    /// <summary>When the newest message was written, by either of you; null with none.</summary>
    public DateTimeOffset? LastMessageAt => store.ListChatMessages(1).LastOrDefault()?.Sent;

    /// <summary>Sends a message with any files (each at most 10 MB); returns it, or null with nothing to send.</summary>
    public ChatMessage? Send(string text, IReadOnlyList<(string Name, byte[] Data)> files)
    {
        if (MyId is not { } me || (string.IsNullOrWhiteSpace(text) && files.Count == 0))
            return null;
        var sent = new List<ChatFile>();
        foreach (var (name, data) in files)
        {
            if (ChatRules.Problem(name, data.Length) is { } problem)
                throw new InvalidOperationException(problem);
            var (file, parts) = ChatRules.Split(name, data);
            foreach (var part in parts)
                store.SaveChatPart(part);
            sent.Add(file);
        }
        var message = store.SaveChatMessage(new ChatMessage { Id = ChatMessage.NewId(), From = me, Text = text.Trim(), Files = sent, Sent = clock.GetUtcNow() });
        MarkRead();
        return message;
    }

    /// <summary>The stickers to offer, shared by both of you, oldest first.</summary>
    public IReadOnlyList<Sticker> Stickers() => StickerRules.Kept(store.ListStickers());

    /// <summary>A sticker kept here, removed or not; null when it never came.</summary>
    public Sticker? StickerById(string id) => store.GetSticker(id);

    /// <summary>Keeps new stickers (PNGs already cut and cleared); each goes to the other PC with the next sync.</summary>
    public IReadOnlyList<Sticker> AddStickers(IReadOnlyList<(string Name, byte[] Png)> pictures)
    {
        var now = clock.GetUtcNow();
        var added = new List<Sticker>();
        foreach (var (name, png) in pictures)
        {
            if (png.Length is 0 or > StickerRules.MostBytes)
                continue;
            added.Add(store.SaveSticker(new Sticker
            {
                Id = Sticker.NewId(), Name = name, Picture = png, From = MyId ?? "", Added = now.AddTicks(added.Count), Updated = now,
            }));
        }
        return added;
    }

    /// <summary>Takes a sticker away here and, with the next sync, on the other PC; messages already sent keep theirs.</summary>
    public void RemoveSticker(string id)
    {
        if (store.GetSticker(id) is { Removed: false } sticker)
            store.SaveSticker(StickerRules.Remove(sticker, clock.GetUtcNow()));
    }

    /// <summary>Brings back stickers just removed (Undo).</summary>
    public void RestoreStickers(IEnumerable<Sticker> stickers)
    {
        var now = clock.GetUtcNow();
        foreach (var sticker in stickers)
            store.SaveSticker(sticker with { Removed = false, Updated = now });
    }

    /// <summary>
    /// Sends a sticker on its own. Its picture goes with it too, so it still shows if the sticker is removed later or
    /// my partner's copy of the app doesn't know stickers yet.
    /// </summary>
    public ChatMessage? SendSticker(string id)
    {
        if (MyId is not { } me || store.GetSticker(id) is not { Removed: false, Picture.Length: > 0 } sticker)
            return null;
        var (file, parts) = ChatRules.Split(StickerRules.FileName, sticker.Picture);
        foreach (var part in parts)
            store.SaveChatPart(part);
        var message = store.SaveChatMessage(new ChatMessage { Id = ChatMessage.NewId(), From = me, Files = [file], StickerId = id, Sent = clock.GetUtcNow() });
        MarkRead();
        return message;
    }

    /// <summary>A file's bytes, or null while parts are still on their way.</summary>
    public byte[]? FileBytes(ChatFile file) => ChatRules.Join(file, store.ListChatParts(file.Id));

    public int Unread => MyId is { } me ? ChatRules.Unread(store.ListChatMessages(), me, ReadUpTo) : 0;

    private DateTimeOffset ReadUpTo => store.GetSetting<DateTimeOffset?>(ReadName) ?? DateTimeOffset.MinValue;

    /// <summary>
    /// Everything here has been seen (the chat window is open and in front); true when that's news. How far is told by
    /// my partner's newest message, never by mine: messages carry the time of the PC they were written on, and with
    /// this one's clock running ahead, my own message would have hidden the replies written just after it.
    /// </summary>
    public bool MarkRead()
    {
        if (MyId is not { } me || store.ListChatMessages().LastOrDefault(m => m.From != me)?.Sent is not { } latest || latest == ReadUpTo)
            return false;
        store.SetSetting(ReadName, latest);
        return true;
    }

    // Status: what I picked (this PC only) and what the others' PCs last said (kept as they arrive).
    private const string ChosenName = "presence-mine";
    private const string SeenName = "presence-seen";

    /// <summary>When this person last used the PC; set by the app (Windows says how long since the last key or click).</summary>
    public Func<DateTimeOffset> LastActive { get; set; } = () => DateTimeOffset.UtcNow;

    /// <summary>
    /// How far the sync server's clock is ahead of this PC's. A status travels in the server's time, so two PCs whose
    /// clocks differ still agree on who is online.
    /// </summary>
    public Func<TimeSpan> ServerAhead { get; init; } = () => TimeSpan.Zero;

    /// <summary>The status I picked: Available, Busy or Away.</summary>
    public PresenceState Chosen
    {
        get => store.GetSetting<PresenceState?>(ChosenName) ?? PresenceState.Available;
        set => store.SetSetting(ChosenName, value == PresenceState.Offline ? PresenceState.Available : value);
    }

    /// <summary>My status as it goes to the other PC with this sync; null when the team isn't set up yet.</summary>
    public Presence? Mine() => MyId is { } me
        ? new Presence(me, Chosen, clock.GetUtcNow() + ServerAhead(), LastActive() + ServerAhead(), ReadUpTo == DateTimeOffset.MinValue ? null : ReadUpTo, AppVersion)
        : null;

    /// <summary>This PC's Webignite version, sent with my status so my partner can see it (e.g. "0.2.384").</summary>
    public string? AppVersion { get; init; }

    /// <summary>The tip on my partner's line: their Webignite version and when this PC last synced.</summary>
    public string PartnerTip(DateTimeOffset? mySync) =>
        PresenceRules.Tip(Partner, mySync, clock.GetUtcNow(), TimeZoneInfo.Local, System.Globalization.CultureInfo.CurrentCulture);

    /// <summary>My partner's status as their PC last sent it; null before anything has come.</summary>
    public Presence? Partner => Team.Partner is { } partner && Seen().GetValueOrDefault(partner.Id) is { } seen
        ? seen with { LastSeen = seen.LastSeen - ServerAhead(), LastActive = seen.LastActive - ServerAhead() } : null;

    /// <summary>The ids of my messages already on the server (one tick); the rest are still on this PC.</summary>
    public IReadOnlySet<string> OnServer() =>
        store.SentFingerprints().Keys.Where(k => k.Kind == Webignite.Core.Sync.SyncKinds.Chat).Select(k => k.Id).ToHashSet(StringComparer.Ordinal);

    /// <summary>What I show as now (Away after a while without using the PC, unless I picked otherwise).</summary>
    public PresenceState MyShown => PresenceRules.Shown(Mine(), clock.GetUtcNow() + ServerAhead());

    /// <summary>What my partner shows as now: Offline when their PC hasn't synced for a few minutes.</summary>
    public PresenceState PartnerShown => PresenceRules.Shown(Partner, clock.GetUtcNow());

    /// <summary>The line under my partner's name: online, away, busy, or when they were last seen.</summary>
    public string PartnerLine => PresenceRules.Line(Partner, clock.GetUtcNow(), TimeZoneInfo.Local, System.Globalization.CultureInfo.CurrentCulture);

    /// <summary>A status from another PC, kept unless it's older than the one already here.</summary>
    public void TakeIn(Presence presence)
    {
        if (presence.PersonId == MyId)
            return;
        var seen = Seen();
        if (seen.TryGetValue(presence.PersonId, out var kept) && kept.LastSeen >= presence.LastSeen
            // One from a clock that ran ahead isn't kept over what comes now.
            && kept.LastSeen <= clock.GetUtcNow() + ServerAhead() + TimeSpan.FromMinutes(1))
            return;
        seen[presence.PersonId] = presence;
        store.SetSetting(SeenName, seen);
    }

    private Dictionary<string, Presence> Seen() => store.GetSetting<Dictionary<string, Presence>>(SeenName) ?? [];

    /// <summary>The partner's messages that arrived since this was last asked, for a note each; only the newest few.</summary>
    public IReadOnlyList<ChatMessage> NewlyArrived()
    {
        if (MyId is not { } me)
            return [];
        var since = store.GetSetting<DateTimeOffset?>(AnnouncedName) ?? ReadUpTo;
        var fresh = store.ListChatMessages(50).Where(m => m.From != me && m.Sent > since && m.Sent > ReadUpTo).ToList();
        if (fresh.Count > 0)
            store.SetSetting(AnnouncedName, fresh[^1].Sent);
        return fresh;
    }
}
