using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Clients;
using Webignite.Core.Documents;
using Webignite.Core.Files;
using Webignite.Core.Letters;
using Webignite.Core.People;
using Webignite.Core.Writing;
using Webignite.Desktop.Files;
using Webignite.Tools;

namespace Webignite.Desktop.ViewModels;

// Letters on the business's own letterhead: the kept ones on the left, the open one in the middle, and its pages as
// they will come out on the right. Saved a moment after typing stops and when the window closes.
public sealed partial class LettersToolViewModel : ViewModelBase, IDisposable
{
    /// <summary>The most pages shown beside the letter; the PDF has them all.</summary>
    public const int MostPages = 12;

    private readonly AppServices services;
    private readonly DispatcherTimer saveTimer = new() { Interval = TimeSpan.FromSeconds(1.2) };
    private readonly DispatcherTimer drawTimer = new() { Interval = TimeSpan.FromMilliseconds(350) };
    private IReadOnlyList<Letter> all = [];
    private LetterTemplate? untouched; // the letter started from, while nothing in it was typed yet
    private bool loading;
    private bool dirty;
    private bool closed;
    private int draws;

    public LettersToolViewModel(AppServices services)
    {
        this.services = services;
        Clients = [.. services.Clients.List().OrderBy(c => c.Called, StringComparer.CurrentCultureIgnoreCase)];
        Companies = [.. services.Settings.Companies.Companies.Select(c => new Choice<Company>(c.Name, c))];
        saveTimer.Tick += (_, _) => Keep();
        drawTimer.Tick += (_, _) =>
        {
            drawTimer.Stop();
            Redraw().Forget("Drawing a letter");
        };
        all = services.Store.ListLetters();
        List();
        LoadTemplates();
        Show(Rows.Count > 0 ? Rows[0].Letter : null);
    }

    public IReadOnlyList<Client> Clients { get; }
    public IReadOnlyList<Choice<Company>> Companies { get; }
    public bool HasCompanies => Companies.Count > 1;

    public ObservableCollection<LetterRow> Rows { get; } = [];
    public bool NoRows => Rows.Count == 0;
    public string ListEmptyText => Search.Trim().Length > 0 ? "Nothing matches. Try fewer letters." : "Letters you write are kept here.";

    [ObservableProperty] public partial string Search { get; set; } = "";
    [ObservableProperty] public partial LetterRow? Picked { get; set; }

    /// <summary>What a letter can start from: the ones Ignis has, then the person's own.</summary>
    public ObservableCollection<LetterTemplateRow> Templates { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOpen), nameof(NoOpen))]
    public partial Letter? Open { get; private set; }

    public bool HasOpen => Open is not null;
    public bool NoOpen => Open is null;

    [ObservableProperty] public partial Client? OpenClient { get; private set; }
    [ObservableProperty] public partial Choice<Company>? OpenCompany { get; set; }
    [ObservableProperty] public partial string To { get; set; } = "";
    [ObservableProperty] public partial DateTime? Date { get; set; }
    [ObservableProperty] public partial string Reference { get; set; } = "";
    [ObservableProperty] public partial string Subject { get; set; } = "";
    [ObservableProperty] public partial RichDocument? Document { get; private set; }
    [ObservableProperty] public partial int Revision { get; set; }
    [ObservableProperty] public partial string SavedText { get; private set; } = "";

    /// <summary>What is still in [square brackets], so a letter doesn't go out with one in it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasGaps))]
    public partial string GapsText { get; private set; } = "";

    public bool HasGaps => GapsText.Length > 0;

    [ObservableProperty] public partial string Message { get; private set; } = "";
    [ObservableProperty] public partial bool IsProblem { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PagesText))]
    public partial IReadOnlyList<Bitmap> Pages { get; private set; } = [];

    public string PagesText => Pages.Count switch { 0 => "", 1 => "1 page", var n when n >= MostPages => $"The first {n} pages", var n => $"{n} pages" };

    // ---- starting and opening ----

    /// <summary>Starts a letter to a client. Used by the clients list and the client page.</summary>
    public void StartFor(string clientId)
    {
        if (Clients.FirstOrDefault(c => c.Id == clientId) is { } client)
            Begin(LetterRules.BuiltIn[0], client);
    }

    [RelayCommand]
    private void New(LetterTemplateRow? from) => Begin(from?.Template ?? LetterRules.BuiltIn[0], null);

    private void Begin(LetterTemplate template, Client? client)
    {
        Keep();
        var now = DateTimeOffset.Now;
        var companyId = services.Settings.Companies.Companies.Count > 1 ? services.Settings.Companies.Companies[0].Id : null;
        var letter = new Letter
        {
            Id = Guid.NewGuid().ToString("N"),
            ClientId = client?.Id,
            CompanyId = companyId,
            To = client is null ? "" : LetterRules.AddressOf(client),
            Date = DateOnly.FromDateTime(DateTime.Today),
            Subject = template.Subject,
            Created = now,
            Changed = now,
        };
        Show(letter, LetterRules.Fill(template.Html, Names(client, companyId)));
        untouched = template;
        // Kept only once something is typed or picked, so looking at a start leaves nothing behind.
        if (client is not null)
            Typed();
    }

    private LetterNames Names(Client? client, string? companyId) => new(
        client is null ? null : LetterRules.Greets(client), client?.Called, services.Me().Name,
        services.Settings.BrandFor(companyId).CompanyName is { Length: > 0 } business ? business : null);

    private void Show(Letter? letter, RichDocument? body = null)
    {
        saveTimer.Stop();
        loading = true;
        untouched = null;
        dirty = false;
        Say("");
        SavedText = "";
        Open = letter;
        OpenClient = letter?.ClientId is { } id ? Clients.FirstOrDefault(c => c.Id == id) : null;
        OpenCompany = letter?.CompanyId is { } company ? Companies.FirstOrDefault(c => c.Value.Id == company) : Companies.FirstOrDefault();
        To = letter?.To ?? "";
        Date = letter?.Date.ToDateTime(TimeOnly.MinValue);
        Reference = letter?.Reference ?? "";
        Subject = letter?.Subject ?? "";
        Document = letter is null ? null : body ?? Writing(letter.Id);
        Revision = 0;
        Picked = letter is null ? null : Rows.FirstOrDefault(r => r.Letter.Id == letter.Id);
        loading = false;
        LoadPaper();
        Look();
    }

    private RichDocument Writing(string id)
    {
        var html = services.Store.LetterBody(id);
        return html.Length == 0 ? RichDocument.Empty() : RichHtml.Read(html, RichHtml.DataAddress);
    }

    /// <summary>A letter was clicked in the list.</summary>
    public void PickRow(LetterRow row)
    {
        if (loading || row.Letter.Id == Open?.Id)
            return;
        Keep();
        Show(services.Store.FindLetter(row.Letter.Id));
    }

    // ---- typing and keeping ----

    partial void OnToChanged(string value) => Typed();

    partial void OnDateChanged(DateTime? value) => Typed();

    partial void OnReferenceChanged(string value) => Typed();

    partial void OnSubjectChanged(string value) => Typed();

    partial void OnRevisionChanged(int value)
    {
        if (!loading)
            untouched = null;
        Typed();
    }

    partial void OnOpenCompanyChanged(Choice<Company>? value)
    {
        if (loading || value is null)
            return;
        // A list being taken down clears its pick; that isn't a choice.
        if (untouched is { } template)
            Document = LetterRules.Fill(template.Html, Names(OpenClient, value.Value.Id));
        LoadPaper();
        Typed();
    }

    /// <summary>A client was picked: their name and address go on the letter, and into the greeting while nothing was typed.</summary>
    public void ClientPicked(Client? client)
    {
        if (loading || Open is null || client?.Id == OpenClient?.Id)
            return;
        var before = OpenClient is { } was ? LetterRules.AddressOf(was) : "";
        OpenClient = client;
        // An address typed by hand stays.
        if (client is not null && (To.Trim().Length == 0 || To.ReplaceLineEndings("\n").Trim() == before))
            To = LetterRules.AddressOf(client);
        if (untouched is { } template)
        {
            loading = true;
            Document = LetterRules.Fill(template.Html, Names(client, CompanyId));
            Revision = 0;
            loading = false;
        }
        Typed();
    }

    private string? CompanyId => HasCompanies ? OpenCompany?.Value.Id : null;

    private void Typed()
    {
        if (loading || Open is null)
            return;
        dirty = true;
        SavedText = "";
        saveTimer.Stop();
        saveTimer.Start();
        Look();
    }

    private Letter Now(Letter open) => open with
    {
        ClientId = OpenClient?.Id,
        CompanyId = CompanyId,
        To = To,
        Date = Date is { } day ? DateOnly.FromDateTime(day) : open.Date,
        Reference = Reference,
        Subject = Subject,
    };

    /// <summary>Saves the open letter if anything was typed.</summary>
    public void Keep()
    {
        saveTimer.Stop();
        if (!dirty || Open is not { } open || Document is not { } body)
            return;
        var saved = services.Store.SaveLetter(Now(open) with { Changed = DateTimeOffset.Now }, RichHtml.Write(body, RichHtml.ToDataAddress));
        dirty = false;
        Open = saved;
        SavedText = "Saved";
        all = [saved, .. all.Where(l => l.Id != saved.Id)];
        // The row is changed where it is, so the list doesn't jump while typing.
        loading = true;
        var at = Rows.ToList().FindIndex(r => r.Letter.Id == saved.Id);
        if (at >= 0)
            Rows[at] = new LetterRow(saved);
        else
            List();
        Picked = Rows.FirstOrDefault(r => r.Letter.Id == saved.Id);
        loading = false;
    }

    private void List()
    {
        Rows.Clear();
        foreach (var letter in LetterRules.Find(all, Search))
            Rows.Add(new LetterRow(letter));
        OnPropertyChanged(nameof(NoRows));
        OnPropertyChanged(nameof(ListEmptyText));
    }

    partial void OnSearchChanged(string value)
    {
        loading = true;
        List();
        Picked = Rows.FirstOrDefault(r => r.Letter.Id == Open?.Id);
        loading = false;
    }

    // ---- what can be done with a letter ----

    [RelayCommand]
    private void Copy()
    {
        if (Open is not { } open || Document is not { } body)
            return;
        Keep();
        var now = DateTimeOffset.Now;
        Show(Now(open) with { Id = Guid.NewGuid().ToString("N"), Date = DateOnly.FromDateTime(DateTime.Today), Created = now, Changed = now }, body.Clone());
        Typed();
        Keep();
        Say("This is a copy, dated today.");
    }

    [RelayCommand]
    private void Delete()
    {
        if (Open is not { } open)
            return;
        Keep();
        var html = services.Store.LetterBody(open.Id);
        var was = Open!;
        services.Store.DeleteLetter(open.Id);
        all = [.. all.Where(l => l.Id != open.Id)];
        List();
        Show(Rows.Count > 0 ? Rows[0].Letter : null);
        if (html.Length == 0)
            return; // never kept: nothing was typed
        services.OfferUndo($"Deleted the letter {LetterRules.Subject(was)}", () =>
        {
            services.Store.SaveLetter(was, html);
            if (closed)
                return;
            all = [was, .. all];
            List();
            Show(was);
        });
    }

    private LetterSheet Sheet(RichDocument body) => LetterSheet.Of(Now(Open!), body, Paper, services.Settings.BrandFor(CompanyId),
        services.Settings.DocumentDesigns.For(DocumentKind.Invoice, CompanyId));

    /// <summary>What to call the PDF, and the client's folder to save it in when they have one.</summary>
    public (string Name, string? Folder) SaveAs() =>
        (LetterRules.FileName(Now(Open!)), OpenClient is { } client && FolderOffers.Of(services, client) is { Folder: { } folder, Fit: not ClientFolders.Fit.Likely } ? folder : null);

    public async Task SavePdfAsync(string path)
    {
        if (Document is not { } body)
            return;
        Keep();
        var sheet = Sheet(body.Clone());
        try
        {
            await File.WriteAllBytesAsync(path, await Task.Run(() => LetterPdfMaker.Make(sheet)));
            Say("Saved as " + Path.GetFileName(path) + "." + (HasGaps ? " " + GapsText + "." : ""), problem: HasGaps);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Say("It couldn't be saved there. If the PDF is open, close it and try again.", problem: true);
        }
    }

    /// <summary>Opens a mail with the letter's PDF attached, for the person to check and send.</summary>
    [RelayCommand]
    private async Task Mail()
    {
        if (Open is null || Document is not { } body)
            return;
        Keep();
        if (services.Drafts.EverydayMailbox is not { } mailbox)
        {
            Say(MailDrafts.NoMailbox, problem: true);
            return;
        }
        var letter = Now(Open);
        var names = Names(OpenClient, CompanyId);
        var sheet = Sheet(body.Clone());
        var bytes = await Task.Run(() => LetterPdfMaker.Make(sheet));
        var pdf = await services.Drafts.AttachAsync(LetterRules.FileName(letter), bytes);
        var opened = services.Drafts.Open(new MailDraft(mailbox, OpenClient?.Email, LetterRules.Subject(letter), LetterRules.MailWords(letter, names.Name))
        {
            Attachments = [pdf],
            Note = HasGaps ? GapsText + "." : null,
            NoteWarns = HasGaps,
        });
        if (opened)
            services.Go.MainToFront();
        else
            Say(MailDrafts.AnotherOpen, problem: true);
    }

    // ---- the person's own letters to start from ----

    [ObservableProperty] public partial bool NamingTemplate { get; set; }
    [ObservableProperty] public partial string TemplateName { get; set; } = "";

    [RelayCommand]
    private void NameTemplate()
    {
        TemplateName = Subject.Trim();
        NamingTemplate = true;
    }

    [RelayCommand]
    private void CancelTemplate() => NamingTemplate = false;

    [RelayCommand]
    private void SaveTemplate()
    {
        if (Document is not { } body || TemplateName.Trim() is not { Length: > 0 } name)
            return;
        services.Settings.Letters = services.Settings.Letters.WithTemplate(
            new LetterTemplate(Guid.NewGuid().ToString("N"), name, Subject.Trim(), LetterRules.AsTemplate(body, Names(OpenClient, CompanyId))));
        NamingTemplate = false;
        LoadTemplates();
        Say($"{name} is now under New letter.");
    }

    [RelayCommand]
    private void RemoveTemplate(LetterTemplateRow row)
    {
        services.Settings.Letters = services.Settings.Letters.WithoutTemplate(row.Template.Id);
        LoadTemplates();
        services.OfferUndo($"Removed {row.Name} from New letter", () =>
        {
            services.Settings.Letters = services.Settings.Letters.WithTemplate(row.Template);
            if (!closed)
                LoadTemplates();
        });
    }

    private void LoadTemplates()
    {
        Templates.Clear();
        foreach (var own in services.Settings.Letters.Templates.OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase))
            Templates.Add(new LetterTemplateRow(own, true));
        foreach (var built in LetterRules.BuiltIn)
            Templates.Insert(built.Id == "blank" ? 0 : Templates.Count, new LetterTemplateRow(built, false));
    }

    // ---- the letterhead ----

    private LetterPaper Paper { get; set; } = new();

    [ObservableProperty] public partial bool PaperOpen { get; set; }

    public bool IsAcross { get => Paper is { Picture: null, Style: LetterheadStyle.Across }; set => PickStyle(value, LetterheadStyle.Across); }
    public bool IsCentred { get => Paper is { Picture: null, Style: LetterheadStyle.Centred }; set => PickStyle(value, LetterheadStyle.Centred); }
    public bool IsPlain { get => Paper is { Picture: null, Style: LetterheadStyle.Plain }; set => PickStyle(value, LetterheadStyle.Plain); }
    public bool HasPaperPicture => Paper.Picture is not null;
    public bool HasSpace => HasPaperPicture || Paper.Style == LetterheadStyle.Plain;
    public string PaperPictureText => Paper.PictureName;

    public decimal? PaperTop { get => (decimal)Paper.Top; set => ChangePaper(p => p with { Top = LetterPaper.Space((double)(value ?? 50)) }); }
    public decimal? PaperBottom { get => (decimal)Paper.Bottom; set => ChangePaper(p => p with { Bottom = LetterPaper.Space((double)(value ?? 25)) }); }
    public bool PaperEveryPage { get => Paper.EveryPage; set => ChangePaper(p => p with { EveryPage = value }); }

    [RelayCommand]
    private void TogglePaper() => PaperOpen = !PaperOpen;

    [RelayCommand]
    private void OpenDetails() => services.Go.Settings("documents");

    private void PickStyle(bool on, LetterheadStyle style)
    {
        if (on)
            ChangePaper(p => p with { Style = style, Picture = null, PictureName = "" });
    }

    private void LoadPaper()
    {
        Paper = services.Settings.Letters.PaperFor(CompanyId);
        ShowPaper();
    }

    private void ChangePaper(Func<LetterPaper, LetterPaper> change)
    {
        var changed = change(Paper);
        if (changed == Paper)
            return;
        Paper = changed;
        services.Settings.Letters = services.Settings.Letters.WithPaper(CompanyId, changed);
        ShowPaper();
        Look();
    }

    private void ShowPaper()
    {
        foreach (var name in (string[])[nameof(IsAcross), nameof(IsCentred), nameof(IsPlain), nameof(HasPaperPicture), nameof(HasSpace),
                     nameof(PaperPictureText), nameof(PaperTop), nameof(PaperBottom), nameof(PaperEveryPage)])
            OnPropertyChanged(name);
    }

    /// <summary>The person's own letterhead, from a picture or the first page of a PDF, behind the words.</summary>
    public async Task UsePaperAsync(string path)
    {
        try
        {
            var file = await File.ReadAllBytesAsync(path);
            var page = await Task.Run(() => LetterPdfMaker.Paper(file));
            if (page is null)
            {
                Say("That file couldn't be read as a picture or a PDF.", problem: true);
                return;
            }
            ChangePaper(p => p with { Picture = Convert.ToBase64String(page), PictureName = Path.GetFileName(path) });
            Say("Your letterhead is on. Set how far down the words start until they clear it.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Say("That file couldn't be opened.", problem: true);
        }
    }

    // ---- the pages ----

    private void Look()
    {
        GapsText = Document is { } body && Open is not null ? LetterRules.GapsText(LetterRules.Gaps(Subject, body)) : "";
        drawTimer.Stop();
        drawTimer.Start();
    }

    private async Task Redraw()
    {
        var turn = ++draws;
        if (Open is null || Document is not { } body)
        {
            LetPagesGo();
            return;
        }
        var sheet = Sheet(body.Clone());
        var drawn = await Task.Run(() => LetterPdfMaker.Draw(sheet, 1.4, MostPages));
        if (closed || turn != draws)
            return;
        var old = Pages;
        Pages = [.. drawn.Select(p => PictureViewModel.ToBitmap(p.Pixels, p.Width, p.Height))];
        foreach (var page in old)
            page.Dispose();
    }

    private void LetPagesGo()
    {
        var old = Pages;
        Pages = [];
        foreach (var page in old)
            page.Dispose();
    }

    private void Say(string message, bool problem = false) => (Message, IsProblem) = (message, problem);

    public void Dispose()
    {
        if (closed)
            return;
        Keep();
        closed = true;
        saveTimer.Stop();
        drawTimer.Stop();
        LetPagesGo();
    }
}

/// <summary>A letter in the list: its subject, who it is to and its date.</summary>
public sealed class LetterRow(Letter letter)
{
    public Letter Letter => letter;
    public string Subject => LetterRules.Subject(letter);
    public string Detail => string.Join("  ·  ", new[] { LetterRules.FirstLine(letter.To), letter.Date.ToString("d MMM yyyy", System.Globalization.CultureInfo.CurrentCulture) }.Where(w => w.Length > 0));
}

/// <summary>A letter to start from, under New letter.</summary>
public sealed record LetterTemplateRow(LetterTemplate Template, bool IsOwn)
{
    public string Name => Template.Name;
}
