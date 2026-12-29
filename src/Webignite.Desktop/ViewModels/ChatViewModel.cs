using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Chat;
using Webignite.Services;
using Webignite.Data;

namespace Webignite.Desktop.ViewModels;

/// <summary>
/// The chat window: messages between the two of you, newest at the bottom, with files and screenshots. What's typed
/// goes with Send (or Enter); files are added with Attach, by dropping them on the window, or by pasting (files copied in
/// Explorer, a screenshot or a picture copied from a web page). A file in a message opens with a click, and can be
/// copied, saved or dragged out to Explorer or another program.
/// Messages reach the other PC with the next sync, about once a minute.
/// </summary>
public sealed partial class ChatViewModel(AppServices services) : ViewModelBase, IDisposable
{
    public ObservableCollection<ChatBubble> Messages { get; } = [];
    public ObservableCollection<PendingFile> Pending { get; } = [];

    /// <summary>The files added before the window was last closed, as they were.</summary>
    public void BringBackFiles()
    {
        foreach (var (name, data) in services.ChatDraft.Files.Where(f => Pending.All(p => !ReferenceEquals(p.Data, f.Data))).ToList())
            Pending.Add(new PendingFile(name, data, this));
        OnPropertyChanged(nameof(HasPending));
    }

    /// <summary>What is being written. It is kept while the window is closed (<see cref="ChatDraft"/>).</summary>
    public string Draft
    {
        get => services.ChatDraft.Text;
        set
        {
            if (value == services.ChatDraft.Text)
                return;
            services.ChatDraft.Text = value ?? "";
            OnPropertyChanged();
        }
    }

    [ObservableProperty] public partial string Note { get; set; } = "";
    [ObservableProperty] public partial bool NoteIsProblem { get; set; }

    /// <summary>Whether this PC is signed in to the sync server; without it there's nobody to chat with.</summary>
    public bool CanChat => services.Account.IsSignedIn;

    public string Title => $"Chat with {services.Chat.PartnerName}";

    /// <summary>The statuses I can pick, and the one picked: Busy keeps pop-ups and sounds away.</summary>
    public IReadOnlyList<PresenceState> StatusChoices => PresenceRules.Choices;

    public PresenceState MyStatus
    {
        get => services.Chat.Chosen;
        set
        {
            if (value == services.Chat.Chosen)
                return;
            services.Chat.Chosen = value;
            OnPropertyChanged();
            ShowPresence();
            services.SyncNowAsync().Forget("Telling your partner your status");
        }
    }

    /// <summary>What I show as now (Away after 10 minutes without using the PC, unless picked otherwise).</summary>
    public PresenceState MyShown => services.Chat.MyShown;

    /// <summary>What my partner shows as now, and in words: "Jaco is away".</summary>
    public PresenceState PartnerShown => services.Chat.PartnerShown;

    public string PartnerStatusText => $"{services.Chat.PartnerName} is {PresenceRules.Word(PartnerShown).ToLowerInvariant()}";

    /// <summary>My partner's name at the top, as WhatsApp's, with the line under it: online, away, or last seen.</summary>
    public string PartnerName => services.Chat.PartnerName;

    public string PartnerLine => services.Chat.PartnerLine;

    /// <summary>Hovering the line: which Webignite their PC is on and when this PC last synced.</summary>
    public string PartnerTip => services.Chat.PartnerTip(services.Sync.State.LastSynced);

    /// <summary>
    /// Said across the top when sync has stopped on this PC: until it is put right nothing written here goes out and
    /// nothing comes in, and what it says about my partner is only as of when it stopped. Null while all is well.
    /// </summary>
    public string? SyncTroubleLine => services.SyncTroubleLine;
    public bool HasSyncTrouble => SyncTroubleLine is not null;

    [RelayCommand]
    private void OpenAccount() => services.Go.Settings("account");

    public string EmptyText => $"Write to {PartnerName} here. Files and screenshots can go too; everything is locked before it leaves this PC.";

    /// <summary>Statuses, names and ticks read again, after a sync or a pick.</summary>
    public void ShowPresence()
    {
        OnPropertyChanged(nameof(MyShown));
        OnPropertyChanged(nameof(PartnerShown));
        OnPropertyChanged(nameof(PartnerStatusText));
        OnPropertyChanged(nameof(PartnerName));
        OnPropertyChanged(nameof(PartnerLine));
        OnPropertyChanged(nameof(PartnerTip));
        OnPropertyChanged(nameof(SyncTroubleLine));
        OnPropertyChanged(nameof(HasSyncTrouble));
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(EmptyText));
        var onServer = services.Chat.OnServer();
        var readUpTo = services.Chat.Partner?.ReadUpTo;
        foreach (var bubble in Messages.Where(b => b.IsMine))
            bubble.Tick = ChatRules.Tick(bubble.Message, onServer.Contains(bubble.Id), readUpTo);
    }

    public bool IsEmpty => Messages.Count == 0;

    private int showing = ChatService.Shown;

    /// <summary>There are messages from before the first one shown.</summary>
    [ObservableProperty] public partial bool HasEarlier { get; private set; }

    /// <summary>Shows further back; the chat opens on the newest again next time.</summary>
    public void ShowEarlier()
    {
        showing += ChatService.Shown;
        Refresh();
    }

    public bool HasPending => Pending.Count > 0;

    /// <summary>
    /// Reads the messages again, keeping the pictures already shown, as WhatsApp lays them out: a chip for each day,
    /// messages from the same person close together grouped, and ticks on mine.
    /// </summary>
    /// <param name="holdPlace">Someone is reading further up: the first message shown stays the first, however many came in.</param>
    public void Refresh(bool holdPlace = false)
    {
        if (holdPlace && Messages.Count > 0)
        {
            var all = services.Chat.Messages(showing + ChatService.Shown);
            var first = all.TakeWhile(m => m.Id != Messages[0].Id).Count();
            if (first < all.Count)
                showing = Math.Max(showing, all.Count - first);
        }
        var shown = Messages.ToDictionary(m => m.Id);
        // One more than is shown says whether there are earlier ones.
        IReadOnlyList<ChatMessage> messages = services.Chat.Messages(showing + 1);
        HasEarlier = messages.Count > showing;
        if (HasEarlier)
            messages = [.. messages.Skip(1)];
        var onServer = services.Chat.OnServer();
        var readUpTo = services.Chat.Partner?.ReadUpTo;
        var now = DateTimeOffset.Now;
        var zone = TimeZoneInfo.Local;
        var culture = System.Globalization.CultureInfo.CurrentCulture;
        Messages.Clear();
        ChatMessage? before = null;
        foreach (var message in messages)
        {
            var bubble = shown.TryGetValue(message.Id, out var kept) && kept.Complete ? kept : new ChatBubble(message, services, this);
            var newDay = before is null || TimeZoneInfo.ConvertTime(before.Sent, zone).Date != TimeZoneInfo.ConvertTime(message.Sent, zone).Date;
            bubble.Day = newDay ? ChatRules.Day(message.Sent, now, zone, culture) : null;
            bubble.IsFirst = !ChatRules.Follows(before, message, zone);
            if (bubble.IsMine)
                bubble.Tick = ChatRules.Tick(message, onServer.Contains(message.Id), readUpTo);
            Messages.Add(bubble);
            before = message;
        }
        // Bubbles made again let go of the pictures they were showing.
        var still = Messages.ToHashSet();
        foreach (var old in shown.Values.Where(b => !still.Contains(b)))
            old.Dispose();
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(CanChat));
        if (!CanChat)
            Say("Sign in under Settings, Account and sync to chat with your partner.", problem: true);
    }

    /// <summary>The window is in front: everything shown has been read.</summary>
    public void Seen()
    {
        // Read just now: my partner's ticks turn blue with the next quick sync, sent straight away.
        if (services.Chat.MarkRead())
            services.SyncNowAsync().Forget("Telling your partner the chat's been read");
        services.ChatRead?.Invoke();
    }

    private int reading; // files still being read, which Send waits for

    /// <summary>Adds files to the message, read without holding up the screen.</summary>
    public async Task AddFilesAsync(IReadOnlyList<string> paths)
    {
        foreach (var path in paths)
        {
            reading++;
            try
            {
                var info = new FileInfo(path);
                if (ChatRules.Problem(info.Name, info.Length) is { } problem)
                {
                    Say(problem, problem: true);
                    continue;
                }
                AddPending(info.Name, await File.ReadAllBytesAsync(path));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Say($"Couldn't read {Path.GetFileName(path)}: {e.Message}", problem: true);
            }
            finally
            {
                reading--;
            }
        }
    }

    /// <summary>A pasted picture, as a PNG named by the time it was pasted.</summary>
    public void AddPicture(byte[] png) => AddPending($"Screenshot {DateTime.Now:yyyy-MM-dd HHmmss}.png", png);

    private void AddPending(string name, byte[] data)
    {
        services.ChatDraft.Files.Add((name, data));
        Pending.Add(new PendingFile(name, data, this));
        OnPropertyChanged(nameof(HasPending));
    }

    internal void Remove(PendingFile file)
    {
        services.ChatDraft.Files.RemoveAll(f => ReferenceEquals(f.Data, file.Data));
        Pending.Remove(file);
        OnPropertyChanged(nameof(HasPending));
    }

    [RelayCommand]
    private void Send()
    {
        if (!CanChat)
        {
            Refresh();
            return;
        }
        if (reading > 0)
        {
            Say("A file is still being added. Send again in a moment.", problem: false);
            return;
        }
        try
        {
            if (services.Chat.Send(Draft, [.. Pending.Select(p => (p.Name, p.Data))]) is null)
                return;
        }
        catch (InvalidOperationException e)
        {
            Say(e.Message, problem: true);
            return;
        }
        Draft = "";
        services.ChatDraft.Files.Clear();
        services.ChatDraft.Keep();
        Pending.Clear();
        OnPropertyChanged(nameof(HasPending));
        Say("", problem: false);
        Refresh();
        // Sent straight away rather than waiting for the minute's sync.
        services.SendChatNowAsync().Forget("Sending a chat message");
    }

    private void Say(string text, bool problem)
    {
        Note = text;
        NoteIsProblem = problem;
    }

    /// <summary>Opens a file from a message: a picture in the picture viewer, anything else in its own program.</summary>
    internal void Open(ChatFile file)
    {
        if (LocalCopy(file) is not { } path)
            return;
        // A program or script is never started from here, as with mail attachments: it is shown in its folder, where
        // Windows asks before running it.
        if (Webignite.Core.Mail.AttachmentPreview.IsProgram(file.Name))
        {
            Say($"{file.Name} is a program, so it isn't opened from here. It's shown in its folder.", problem: false);
            services.Go.ShowFile(path);
            return;
        }
        try
        {
            if (ChatRules.IsPicture(file.Name))
                services.Go.Picture(path);
            else
                AppServices.OpenFile(path);
        }
        catch (System.ComponentModel.Win32Exception e)
        {
            Say($"Couldn't open {file.Name}: {e.Message}", problem: true);
        }
    }

    // Taken off when the workspace's owner cleared old files, so it isn't coming.
    private bool Cleared(ChatFile file) =>
        services.Clearing.Current is { } clearing && services.Chat.Messages().FirstOrDefault(m => m.Files.Contains(file)) is { } message
        && Webignite.Core.Sync.FileClearingRules.IsCleared(message.Sent, clearing);

    /// <summary>
    /// The file from a message as a file on this PC (under chat-files in the data folder), to open, copy, save or drag
    /// somewhere; null, with a note, when it hasn't all arrived or can't be written.
    /// </summary>
    internal string? LocalCopy(ChatFile file)
    {
        // The id names a folder below, and it came from another PC.
        if (!Webignite.Core.Sync.SyncLimits.IdIsFine(file.Id))
        {
            Say($"{file.Name} can't be opened. Ask {services.Chat.PartnerName} to send it again.", problem: true);
            return null;
        }
        if (services.Chat.FileBytes(file) is not { } data)
        {
            Say(Cleared(file)
                ? $"{file.Name} was cleared with the other old files, so it's no longer kept."
                : $"{file.Name} is still on its way. Try again in a minute.", problem: false);
            return null;
        }
        try
        {
            var folder = Path.Combine(DataPaths.Root(), "chat-files", file.Id);
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, string.Join("_", file.Name.Split(Path.GetInvalidFileNameChars())));
            if (!File.Exists(path) || new FileInfo(path).Length != data.Length)
                File.WriteAllBytes(path, data);
            return path;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Say($"Couldn't get {file.Name} ready: {e.Message}", problem: true);
            return null;
        }
    }

    /// <summary>A file from a message saved where the person picked.</summary>
    internal void SaveAs(ChatFile file, string target)
    {
        if (LocalCopy(file) is not { } path)
            return;
        try
        {
            File.Copy(path, target, overwrite: true);
            Say($"Saved {Path.GetFileName(target)}.", problem: false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Say($"Couldn't save {file.Name}: {e.Message}", problem: true);
        }
    }

    internal void Told(string text, bool problem) => Say(text, problem);

    public void Dispose()
    {
        services.ChatDraft.Keep();
        foreach (var bubble in Messages)
            bubble.Dispose();
        HideStickers();
    }
}

/// <summary>One message as shown: who, when, the words, its files, and on mine the ticks.</summary>
public sealed partial class ChatBubble : ObservableObject, IDisposable
{
    public ChatBubble(ChatMessage message, AppServices services, ChatViewModel owner)
    {
        Message = message;
        Id = message.Id;
        Time = ChatRules.Time(message.Sent, TimeZoneInfo.Local, System.Globalization.CultureInfo.CurrentCulture);
        IsMine = message.From == services.Chat.MyId;
        Who = services.Chat.NameOf(message.From);
        When = ChatRules.When(message.Sent, DateTimeOffset.Now, TimeZoneInfo.Local, System.Globalization.CultureInfo.CurrentCulture);
        Text = message.Text;
        var clearing = services.Clearing.Current;
        if (StickerRules.IsSticker(message))
        {
            // A sticker shows from the stickers kept here, or from the picture sent with it once it's been removed.
            var picture = services.Chat.StickerById(message.StickerId!) is { Picture.Length: > 0 } kept ? kept.Picture
                : message.Files.Count == 1 ? services.Chat.FileBytes(message.Files[0]) : null;
            StickerPicture = Decode(picture, 280);
            IsSticker = true;
            Files = [];
            Complete = StickerPicture is not null || (message.Files.Count == 1 && Webignite.Core.Sync.FileClearingRules.IsCleared(message.Sent, clearing));
            return;
        }
        Files = [.. message.Files.Select(f => new ChatFileRow(f, services, owner, Webignite.Core.Sync.FileClearingRules.IsCleared(message.Sent, clearing)))];
        // A cleared file won't come, so the bubble is as complete as it gets.
        Complete = Files.All(f => f.Arrived || f.Cleared);
    }

    /// <summary>A picture read at the width given (twice what it's shown at, for sharp screens); null when it can't be read.</summary>
    internal static Bitmap? Decode(byte[]? data, int width)
    {
        if (data is not { Length: > 0 })
            return null;
        try
        {
            return Desktop.Files.UprightPicture.ToWidth(data, width);
        }
#pragma warning disable CA1031 // Whatever is wrong with the picture, it simply isn't shown.
        catch (Exception)
#pragma warning restore CA1031
        {
            return null;
        }
    }

    /// <summary>A sticker sent on its own: shown big, without a bubble, as WhatsApp does.</summary>
    public bool IsSticker { get; }

    public Bitmap? StickerPicture { get; }

    /// <summary>A sticker whose picture hasn't arrived, or was cleared with old files.</summary>
    public bool StickerMissing => IsSticker && StickerPicture is null;

    public bool IsBubble => !IsSticker;

    public ChatMessage Message { get; }
    public string Id { get; }

    /// <summary>The time inside the bubble.</summary>
    public string Time { get; }

    /// <summary>The day chip above it, on the first message of each day.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDay))]
    public partial string? Day { get; set; }

    public bool HasDay => Day is not null;

    /// <summary>The first of a run from the same person: a little more room above and the bubble's point.</summary>
    [ObservableProperty] public partial bool IsFirst { get; set; } = true;

    /// <summary>On mine: a clock while it's still on this PC, one tick on the server, two once read.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TickText), nameof(IsRead), nameof(TickTip))]
    public partial ChatTick Tick { get; set; }

    public string TickText => Tick switch { ChatTick.Waiting => "◷", ChatTick.Sent => "✓", _ => "✓✓" };
    public bool IsRead => Tick == ChatTick.Read;
    public string TickTip => Tick switch { ChatTick.Waiting => "Still on this PC; it goes with the next sync", ChatTick.Sent => "Sent", _ => "Read" };

    public bool IsMine { get; }
    public bool IsTheirs => !IsMine;
    public string Who { get; }
    public string When { get; }
    public string Text { get; }
    public bool HasText => Text.Length > 0;
    public IReadOnlyList<ChatFileRow> Files { get; }
    public bool HasFiles => Files.Count > 0;

    /// <summary>Every file has arrived, so this bubble needn't be made again.</summary>
    public bool Complete { get; }

    public void Dispose()
    {
        foreach (var file in Files)
            file.Dispose();
        StickerPicture?.Dispose();
    }
}

/// <summary>A file in a message: a small picture for screenshots, else its name and size; a click opens it.</summary>
public sealed partial class ChatFileRow : IDisposable
{
    private readonly ChatFile file;
    private readonly ChatViewModel owner;

    public ChatFileRow(ChatFile file, AppServices services, ChatViewModel owner, bool oldEnoughToClear = false)
    {
        this.file = file;
        this.owner = owner;
        Name = file.Name;
        Size = file.Bytes < 1024 * 1024 ? $"{Math.Max(1, file.Bytes / 1024)} KB" : $"{file.Bytes / (1024d * 1024):0.0} MB";
        var data = services.Chat.FileBytes(file);
        Arrived = data is not null;
        Cleared = !Arrived && oldEnoughToClear;
        if (data is not null && ChatRules.IsPicture(file.Name, data))
        {
            try
            {
                // Twice the width it is shown at, so it is sharp on a screen set to 150 or 200 percent.
                Picture = Desktop.Files.UprightPicture.ToWidth(data, 640);
            }
#pragma warning disable CA1031 // Whatever is wrong with the picture (cut short, a kind this PC can't read), it is shown as a file to open instead.
            catch (Exception)
#pragma warning restore CA1031
            {
                Picture = null;
            }
        }
    }

    public string Name { get; }
    public string Size { get; }
    public bool Arrived { get; }

    /// <summary>Taken off the sync server and every PC when the workspace's owner cleared old files.</summary>
    public bool Cleared { get; }
    public string SizeText => Arrived ? Size : Cleared ? "File cleared" : "On its way…";
    public Bitmap? Picture { get; }
    public bool HasPicture => Picture is not null;
    public bool IsFile => Picture is null;

    public bool IsPictureFile => ChatRules.IsPicture(Name);

    [RelayCommand]
    private void Open() => owner.Open(file);

    /// <summary>The file as one on this PC, for Copy, Save a copy and dragging it out.</summary>
    public string? LocalCopy() => owner.LocalCopy(file);

    public void SaveAs(string target) => owner.SaveAs(file, target);

    public void Dispose() => Picture?.Dispose();
}

/// <summary>A file added to the message being written, not sent yet.</summary>
public sealed partial class PendingFile(string name, byte[] data, ChatViewModel owner)
{
    public string Name { get; } = name;
    public byte[] Data { get; } = data;

    [RelayCommand]
    private void Remove() => owner.Remove(this);
}
