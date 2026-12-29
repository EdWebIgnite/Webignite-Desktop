using System.Collections.ObjectModel;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Clients;
using Webignite.Core.Mail;
using Webignite.Core.Tools;
using Webignite.Data;
using Webignite.Desktop.Controls;

namespace Webignite.Desktop.ViewModels;

/// <summary>Mark up a screenshot of a client's site with numbered notes, arrows and boxes, then mail it to them.</summary>
public sealed partial class MarkupViewModel : ViewModelBase, IHoldsWork, IDisposable
{
    public bool HoldsWork => Image is not null || Recording is not null;

    /// <summary>A screen recording just made, being trimmed and saved; the picture tools step aside meanwhile.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRecording), nameof(ShowsPicture))]
    public partial RecordingViewModel? Recording { get; private set; }

    public bool HasRecording => Recording is not null;
    public bool ShowsPicture => Recording is null;

    public void ShowRecording(string path, TimeSpan length, IVideoTools video, string? soundProblem)
    {
        PutAway("A new recording took the place of the one you hadn't saved", video);
        Recording = new RecordingViewModel(path, length, video, this, services, soundProblem);
        Say(soundProblem ?? "Drag the handles to cut the start and end, then save it.", problem: soundProblem is not null);
    }

    public void CloseRecording(IVideoTools video)
    {
        PutAway("Closed a recording that wasn't saved", video);
        Say("");
    }

    // Closes the recording on screen. One that was never saved can come back with Undo.
    private void PutAway(string said, IVideoTools video)
    {
        if (Recording is not { } old)
            return;
        Recording = null;
        old.Dispose();
        if (!old.HasSaved)
            services.OfferUndo(said, () =>
            {
                if (File.Exists(old.Path))
                    ShowRecording(old.Path, old.Length, video, old.SoundProblem);
            });
    }

    public void Dispose()
    {
        Recording?.Dispose();
        Recording = null;
        LetGo();
        var image = Image;
        Image = null;
        image?.Dispose();
    }

    private readonly AppServices services;

    /// <summary>A recording on screen that was never saved.</summary>
    public bool HasUnsavedRecording => Recording is { HasSaved: false };

    /// <summary>Notes or drawings on the picture that were never saved.</summary>
    public bool HasUnsavedMarks => Image is not null && Marks.Count > 0 && (SavedPath is null || notesChanged);

    // A note was typed or changed since the picture was saved. The picture itself is the same, so its file still holds.
    private bool notesChanged;

    // The picture a new one took the place of with its marks unsaved, kept until the next so Undo can bring it back.
    private (Bitmap Image, IReadOnlyList<Mark> Marks)? replaced;

    private void LetGo()
    {
        replaced?.Image.Dispose();
        replaced = null;
    }

    private void PutBack((Bitmap Image, IReadOnlyList<Mark> Marks) before)
    {
        if (replaced?.Image != before.Image)
            return;
        replaced = null;
        var newer = Image;
        Image = before.Image;
        Marks = before.Marks;
        SavedPath = null;
        SyncPins();
        newer?.Dispose();
    }

    public MarkupViewModel(AppServices services)
    {
        this.services = services;
        ChosenTool = Tools[0];
        ListRecent();
        Pen = Recent.Count > 0 ? Recent[0].Colour : MarkColour.Red;
        ListRecent();
    }

    public IReadOnlyList<ToolChoice> Tools { get; } =
    [
        new(MarkKind.Pin, "Numbered note"), new(MarkKind.Arrow, "Arrow"), new(MarkKind.Box, "Box"),
        new(MarkKind.Highlight, "Highlight"), new(MarkKind.Pen, "Pen"), new(MarkKind.Text, "Text"),
        new(MarkKind.Blur, "Blur, for passwords and details"),
    ];

    /// <summary>The colours picked lately, small, beside the wheel; the one in use is marked.</summary>
    public ObservableCollection<PenChoice> Recent { get; } = [];

    /// <summary>The pen's colour: any colour, from the recent ones, the wheel or a hex code.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PenBrush), nameof(PenHex))]
    public partial Rgb Pen { get; private set; }

    public IBrush PenBrush => new SolidColorBrush(MarkupCanvas.ColourOf(Pen));
    public string PenHex => Pen.Hex;

    /// <summary>The wheel shows the soft (pastel) versions of its colours; kept for next time.</summary>
    public bool Pastel
    {
        get => services.Settings.MarkupPastel;
        set
        {
            if (services.Settings.MarkupPastel == value)
                return;
            services.Settings.MarkupPastel = value;
            OnPropertyChanged();
        }
    }

    /// <summary>Picks a pen colour. Kept among the recent ones unless it is only being tried (dragging on the wheel).</summary>
    public void UsePen(Rgb colour, bool keep = true)
    {
        Pen = colour;
        if (keep)
            services.Settings.MarkupColours = MarkColour.Remember(services.Settings.MarkupColours, colour);
        ListRecent();
    }

    /// <summary>A colour typed as a code, #E03131 or E03131. Says whether it was one.</summary>
    public bool UseHex(string text)
    {
        if (Colours.Parse(text) is not { } colour)
            return false;
        UsePen(colour);
        return true;
    }

    private void ListRecent()
    {
        var colours = services.Settings.MarkupColours.Select(Colours.Parse).OfType<Rgb>().Take(MarkColour.RecentShown).ToList();
        Recent.Clear();
        foreach (var colour in colours)
            Recent.Add(new PenChoice(colour, colour == Pen, this));
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasImage), nameof(ImageSize))]
    [NotifyCanExecuteChangedFor(nameof(UndoCommand), nameof(EmailCommand), nameof(CopyImageCommand), nameof(ClearMarksCommand), nameof(SaveToFolderCommand), nameof(AddToTodoCommand))]
    public partial Bitmap? Image { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UndoCommand), nameof(ClearMarksCommand))]
    public partial IReadOnlyList<Mark> Marks { get; set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Tool))]
    public partial ToolChoice? ChosenTool { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SaveToText))]
    public partial Client? Client { get; set; }

    /// <summary>The last picture saved, so the same one isn't saved twice for a to-do.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSaved))]
    public partial string? SavedPath { get; private set; }

    public bool HasSaved => SavedPath is not null;
    [ObservableProperty] public partial string Page { get; set; } = "";
    [ObservableProperty] public partial string Message { get; set; } = "";
    [ObservableProperty] public partial bool MessageProblem { get; set; }

    public MarkKind Tool => ChosenTool?.Kind ?? MarkKind.Pin;
    public bool HasImage => Image is not null;

    /// <summary>What to do while there is no picture, naming the screenshot shortcut chosen in Settings, if any.</summary>
    public string EmptyHint => "Click Take a screenshot" + (services.Settings.Screenshots.Shortcut is { Length: > 0 } keys ? $", or press {keys} from any program" : "")
        + ". You can also paste a picture or drop an image file on this box.";

    /// <summary>Set up in Settings: the Screenshots section, where the shortcut is chosen.</summary>
    [RelayCommand]
    private void OpenShortcutSettings() => services.Go.Settings("screenshots");
    public string ImageSize => Image is { } i ? $"{i.PixelSize.Width} × {i.PixelSize.Height}" : "";
    public bool HasPins => Pins.Count > 0;

    public ObservableCollection<PinRow> Pins { get; } = [];
    public ObservableCollection<Client> Clients { get; } = [];

    /// <summary>Called when the page is shown, so new clients appear in the list.</summary>
    public void LoadClients()
    {
        // Updated in place: emptying the list would make the client boxes drop the client picked.
        var chosen = Client?.Id;
        var fresh = services.Clients.List();
        foreach (var gone in Clients.Where(c => fresh.All(f => f.Id != c.Id)).ToList())
            Clients.Remove(gone);
        for (var i = 0; i < fresh.Count; i++)
        {
            var at = Clients.ToList().FindIndex(c => c.Id == fresh[i].Id);
            if (at < 0)
                Clients.Insert(Math.Min(i, Clients.Count), fresh[i]);
            else if (Clients[at] != fresh[i] && fresh[i].Id != chosen)
                Clients[at] = fresh[i];
        }
        Client = Clients.FirstOrDefault(c => c.Id == chosen);
    }

    public void Show(Bitmap image)
    {
        var old = Image;
        var unsaved = HasUnsavedMarks && !ReferenceEquals(old, image);
        LetGo();
        if (unsaved)
        {
            var before = (old!, Marks);
            replaced = before;
            services.OfferUndo("A new picture took the place of the one you were marking up", () => PutBack(before));
        }
        Image = image;
        Marks = [];
        SavedPath = null;
        Pins.Clear();
        OnPropertyChanged(nameof(HasPins));
        Say("Click to drop a numbered note, or drag to draw. Type what each number means on the right.");
        if (!unsaved && !ReferenceEquals(old, image))
            old?.Dispose();
    }

    /// <summary>Words typed for a Text mark where the picture was clicked.</summary>
    public void AddText(MarkPoint at, string words) => Add(new Mark(MarkKind.Text, Pen, [at]) { Comment = words });

    public void Add(Mark mark)
    {
        SavedPath = null;
        var before = Marks.Count;
        Marks = Markup.Add(Marks, mark);
        if (Marks.Count > before && Marks[^1].Kind == MarkKind.Pin)
            SyncPins(focusNumber: Marks[^1].Number);
    }

    private void SyncPins(int? focusNumber = null)
    {
        Pins.Clear();
        foreach (var pin in Marks.Where(m => m.Kind == MarkKind.Pin).OrderBy(m => m.Number))
            Pins.Add(new PinRow(pin.Number, pin.Comment, this) { Focus = pin.Number == focusNumber });
        OnPropertyChanged(nameof(HasPins));
    }

    internal void SetComment(int number, string comment)
    {
        Marks = Markup.SetComment(Marks, number, comment);
        notesChanged = true;
    }

    internal void RemovePin(int number)
    {
        SavedPath = null; // the file has a mark this picture doesn't
        Marks = Markup.RemovePin(Marks, number);
        SyncPins();
    }

    private bool CanUndo() => Marks.Count > 0;

    [RelayCommand(CanExecute = nameof(CanUndo))]
    private void Undo()
    {
        SavedPath = null;
        Marks = Markup.Undo(Marks);
        SyncPins();
    }

    [RelayCommand(CanExecute = nameof(CanUndo))]
    private void ClearMarks()
    {
        SavedPath = null;
        Marks = [];
        SyncPins();
    }

    public byte[]? Png() => Image is { } image ? MarkupCanvas.RenderPng(image, Marks) : null;

    public string FileName => Markup.FileName(Client?.Name, DateTime.Now);

    [RelayCommand(CanExecute = nameof(HasImage))]
    private async Task CopyImage(Avalonia.Controls.TopLevel? top)
    {
        if (Png() is not { } png || top?.Clipboard is not { } clipboard)
            return;
        using var stream = new MemoryStream(png);
        using var bitmap = new Bitmap(stream);
        await Avalonia.Input.Platform.ClipboardExtensions.SetBitmapAsync(clipboard, bitmap);
        Say("Copied. Paste it into WhatsApp, Word or anywhere else.");
    }

    /// <summary>Opens a mail with the marked-up picture attached and the numbered notes written out.</summary>
    [RelayCommand(CanExecute = nameof(HasImage))]
    private async Task Email()
    {
        if (services.Drafts.EverydayMailbox is not { } mailbox)
        {
            Say(MailDrafts.NoMailbox, problem: true);
            return;
        }
        if (Png() is not { } png)
            return;
        var picture = await services.Drafts.AttachAsync(FileName, png);
        var (subject, body) = Markup.Mail(Client?.Name, Client?.ContactPerson, Page, Marks, services.SenderName(null));
        var unwritten = Marks.Count(m => m.Kind == MarkKind.Pin && string.IsNullOrWhiteSpace(m.Comment));
        var (to, cc) = services.Contacts.SendTo(Client, Webignite.Core.Clients.MailFor.Projects);
        var opened = services.Drafts.Open(new MailDraft(mailbox, to ?? Client?.Email, subject, body)
        {
            Cc = cc,
            Attachments = [picture],
            Note = unwritten > 0 ? $"{unwritten} numbered note(s) have nothing written, so they're not in the list." : null,
            NoteWarns = true,
        });
        if (!opened)
            Say(MailDrafts.AnotherOpen, problem: true);
    }

    /// <summary>"Save to Bosveld Builders' folder" when the client has one, else "Save to Screenshots".</summary>
    public string SaveToText => ClientFolder() is not null && Client is { } c
        ? $"Save to {c.Name}{(c.Name.EndsWith('s') ? "'" : "'s")} folder"
        : "Save to Screenshots";

    private string? ClientFolder()
    {
        if (Client is not { } client)
            return null;
        var match = Files.FolderOffers.Of(services, client);
        return match.Fit == Webignite.Core.Files.ClientFolders.Fit.Sure && match.Folder is { } folder && Directory.Exists(folder) ? folder : null;
    }

    /// <summary>Where screenshots without a client go: the folder in Settings, else Pictures\Screenshots.</summary>
    public string ScreenshotsFolder()
    {
        if (services.Settings.Screenshots.Folder is { Length: > 0 } chosen)
            return chosen;
        var pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
        return Path.Combine(pictures.Length > 0 ? pictures : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Screenshots");
    }

    /// <summary>Saves the marked-up picture in the client's folder, or in Screenshots.</summary>
    [RelayCommand(CanExecute = nameof(HasImage))]
    private void SaveToFolder() => SaveNow();

    /// <summary>The client's folder when they have one, else Screenshots.</summary>
    public string SaveFolder() => ClientFolder() ?? ScreenshotsFolder();

    private string? SaveNow()
    {
        if (Png() is not { } png)
            return null;
        var folder = SaveFolder();
        try
        {
            Directory.CreateDirectory(folder);
            var name = Webignite.Core.Files.FileNames.Unique(FileName, false, Directory.EnumerateFileSystemEntries(folder).Select(Path.GetFileName).OfType<string>());
            var path = Path.Combine(folder, name);
            File.WriteAllBytes(path, png);
            SavedAs(path);
            Say($"Saved {name} in {folder}.");
            return path;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Say("Couldn't save it: " + e.Message, problem: true);
            return null;
        }
    }

    /// <summary>The picture as it is now is in this file.</summary>
    public void SavedAs(string path)
    {
        SavedPath = path;
        notesChanged = false;
        Say($"Saved {Path.GetFileName(path)}.");
    }

    [RelayCommand]
    private void ShowSaved()
    {
        if (SavedPath is { } path && Path.GetDirectoryName(path) is { } folder)
            services.Go.Folder(folder);
    }

    /// <summary>
    /// The New task panel to come back to it: the first note as its title, where the picture is saved and the notes in
    /// its notes, and the client's project or My tasks for where it goes, shown before it's added.
    /// </summary>
    [RelayCommand(CanExecute = nameof(HasImage))]
    private void AddToTodo()
    {
        var path = SavedPath ?? SaveNow();
        if (path is null)
            return;
        var first = Marks.Where(m => m.Kind == MarkKind.Pin && m.Comment.Trim().Length > 0).OrderBy(m => m.Number).FirstOrDefault()?.Comment.Trim();
        services.Go.NewTask(new Webignite.Core.Tasks.TaskStart
        {
            Title = first ?? (Client is { } c ? $"Look at the screenshot for {c.Name}" : "Look at the screenshot"),
            Notes = "Screenshot: " + path + (Markup.Feedback(Marks) is { Length: > 0 } notes ? "\n\n" + notes : ""),
            ClientId = Client?.Id,
            Customer = Client?.Name,
            From = "From a marked-up picture",
        }, saved => Say(saved.Said + ", with where the screenshot is saved."));
    }

    public void Say(string text, bool problem = false)
    {
        Message = text;
        MessageProblem = problem;
    }
}

public sealed record ToolChoice(MarkKind Kind, string Label)
{
    public override string ToString() => Label;
}

/// <summary>A recent pen colour: a small dot to pick it again.</summary>
public sealed partial class PenChoice(Rgb colour, bool isOn, MarkupViewModel owner)
{
    public Rgb Colour { get; } = colour;
    public bool IsOn { get; } = isOn;
    public string Label => Colour.Hex;
    public IBrush Brush => new SolidColorBrush(MarkupCanvas.ColourOf(Colour));

    [RelayCommand]
    private void Pick() => owner.UsePen(Colour);
}

/// <summary>One numbered note and what it says.</summary>
public sealed partial class PinRow : ViewModelBase
{
    private readonly MarkupViewModel owner;

    public PinRow(int number, string comment, MarkupViewModel owner)
    {
        this.owner = owner;
        Number = number;
        text = comment;
    }

    public int Number { get; }
    public bool Focus { get; init; }

    private string text;

    public string Comment
    {
        get => text;
        set
        {
            if (SetProperty(ref text, value))
                owner.SetComment(Number, value);
        }
    }

    [RelayCommand]
    private void Remove() => owner.RemovePin(Number);
}
