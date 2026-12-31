using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Documents;
using Webignite.Tools;

namespace Webignite.Desktop.ViewModels;

/// <summary>
/// Lays out quotes and invoices: the page as it will print, with blocks to drag about, and boxes for the colours,
/// letters and columns of whatever is picked. What is changed is kept as a draft on this PC until Save, so closing the
/// window loses nothing and no client gets half a design. The rules are in <see cref="DesignEditing"/>.
/// </summary>
public sealed partial class DesignToolViewModel : ViewModelBase, IDisposable
{
    private const int MostUndo = 100;

    private readonly AppServices services;
    private readonly List<DocumentDesign> undo = [];
    private readonly List<DocumentDesign> redo = [];

    // What the last change was to, so typing a word or dragging a slider is one step back, not twenty.
    private string? lastChange;
    private double scale = 1.5;

    public DesignToolViewModel(AppServices services)
    {
        this.services = services;
        Companies = [new Choice<string?>("Every company (shared)", null), .. services.Settings.Companies.Companies.Select(c => new Choice<string?>(c.Name, c.Id))];
        company = Companies[0];
        Fonts = [new Choice<string?>("The usual ones", null), .. DocumentPdfMaker.Fonts().Select(f => new Choice<string?>(f, f))];
        Design = new DocumentDesign { Rows = [] };
        PageColours =
        [
            new DesignColour("Title and button", () => Design.Accent, c => Change("accent", d => d with { Accent = c! })),
            new DesignColour("Words", () => Design.Ink, c => Change("ink", d => d with { Ink = c! })),
            new DesignColour("Small headings", () => Design.Muted, c => Change("muted", d => d with { Muted = c! })),
            new DesignColour("Lines", () => Design.Rule, c => Change("rule", d => d with { Rule = c! })),
            new DesignColour("Behind the total", () => Design.TotalFill, c => Change("totalfill", d => d with { TotalFill = c }), DocumentDesign.SoftGrey),
        ];
        TableColours =
        [
            new DesignColour("Behind the headings", () => Design.Table.HeadFill, c => ChangeTable("headfill", t => t with { HeadFill = c }), DocumentDesign.SoftGrey),
            new DesignColour("Headings", () => Design.Table.HeadInk, c => ChangeTable("headink", t => t with { HeadInk = c }), "#6E727A"),
            new DesignColour("Every second line", () => Design.Table.Stripe, c => ChangeTable("stripe", t => t with { Stripe = c }), "#F5F6F8"),
        ];
        RowColour = new DesignColour("Colour behind this row", () => SelectedRow?.Fill, c => ChangeRow("fill", r => r with { Fill = c }), "#1F3A5F");
        BlockColour = new DesignColour("Its own colour", () => Selected?.Colour, c => ChangeBlock("colour", b => b with { Colour = c }), "#5B2A86");
        Load();
    }

    public void Dispose() => LetPagesGo();

    // Which design

    public DocumentKind Kind { get; private set; } = DocumentKind.Invoice;
    public bool IsInvoice => Kind == DocumentKind.Invoice;
    public bool IsQuote => Kind == DocumentKind.Quote;

    [RelayCommand]
    private void ShowKind(DocumentKind kind)
    {
        if (kind == Kind)
            return;
        Kind = kind;
        Load();
    }

    /// <summary>Whose design is shown: the shared one, or a company's own, which its quotes and invoices use instead.</summary>
    public IReadOnlyList<Choice<string?>> Companies { get; }
    public bool HasCompanies => Companies.Count > 1;

    private Choice<string?> company;
    public Choice<string?> Company
    {
        get => company;
        set
        {
            if (value is null || value == company)
                return;
            company = value;
            Load();
        }
    }

    private string Key => DocumentDesigns.Key(Kind, Company.Value);

    private DocumentDesign saved = new() { Rows = [] };

    private void Load()
    {
        var designs = services.Settings.DocumentDesigns;
        saved = designs.For(Kind, Company.Value);
        var draft = services.Settings.DesignDrafts.GetValueOrDefault(Key);
        undo.Clear();
        redo.Clear();
        lastChange = null;
        SelectedId = null;
        SelectedRowId = null;
        Design = draft is null ? saved : DesignEditing.Tidy(draft, Kind);
        HasChanges = draft is not null;
        Say(draft is not null ? "Not saved yet: these are the changes you were busy with."
            : Company.Value is { } id && !designs.HasOwn(Kind, id) ? $"{Company.Label} uses the shared design until you save its own here." : "");
        Redraw();
    }

    // The page

    public DocumentDesign Design { get; private set; }
    public IReadOnlyList<Bitmap> Pages { get; private set; } = [];
    public DesignPlaces Places { get; private set; } = DesignPlaces.None;

    /// <summary>The pages were drawn again, or something else was picked.</summary>
    public event Action? Drawn;

    /// <summary>Shows the sample with enough lines to run onto a second page.</summary>
    [ObservableProperty]
    public partial bool RunsOver { get; set; }

    partial void OnRunsOverChanged(bool value) => Redraw();

    /// <summary>How many pixels a point is drawn with; the page on screen asks for what keeps it sharp.</summary>
    public void DrawAt(double wanted)
    {
        wanted = Math.Clamp(wanted, 0.5, 4);
        if (Math.Abs(wanted - scale) < 0.02)
            return;
        scale = wanted;
        Redraw();
    }

    private DocumentSheet Sample() =>
        DesignSample.Sheet(Kind, services.Settings.BrandFor(Company.Value), Design, DateOnly.FromDateTime(DateTime.Today), RunsOver);

    private void Redraw()
    {
        try
        {
            var (pages, places) = DocumentPdfMaker.Draw(Sample(), scale);
            var old = Pages;
            Pages = [.. pages.Select(p => PictureViewModel.ToBitmap(p.Pixels, p.Width, p.Height))];
            Places = places;
            foreach (var page in old)
                page.Dispose();
        }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException or IOException)
        {
            Webignite.Data.AppLog.Write("Drawing a quote or invoice design", e);
            Say("The page couldn't be drawn: " + e.Message, problem: true);
        }
        ShowAll();
    }

    private void LetPagesGo()
    {
        var old = Pages;
        Pages = [];
        foreach (var page in old)
            page.Dispose();
    }

    // While everything is read again, a slider's limits change before its value does: it corrects the old value and
    // writes that back, which isn't something the person asked for.
    private bool showing;

    // Everything shown reads the design, so after a change all of it is read again.
    private void ShowAll()
    {
        showing = true;
        try
        {
            OnPropertyChanged(string.Empty);
            // Once more with the limits right, as a slider may have held on to its corrected value.
            OnPropertyChanged(nameof(BlockHeight));
        }
        finally
        {
            showing = false;
        }
        foreach (var colour in PageColours.Concat(TableColours).Append(RowColour).Append(BlockColour))
            colour.Show();
        foreach (var column in columns)
            column.Show();
        UndoCommand.NotifyCanExecuteChanged();
        RedoCommand.NotifyCanExecuteChanged();
        Drawn?.Invoke();
    }

    // Changing it

    /// <summary>Makes a change. Several in a row to the same thing (<paramref name="what"/>) are one step to undo.</summary>
    public void Change(string? what, Func<DocumentDesign, DocumentDesign> change)
    {
        var next = change(Design);
        if (ReferenceEquals(next, Design))
            return;
        if (what is null || what != lastChange)
        {
            undo.Add(Design);
            if (undo.Count > MostUndo)
                undo.RemoveAt(0);
        }
        lastChange = what;
        redo.Clear();
        Become(DesignEditing.Tidy(next, Kind));
    }

    /// <summary>Puts back what is being dragged, as it was before the drag began (Esc).</summary>
    public void TakeStepBack()
    {
        if (lastChange is null || undo.Count == 0)
            return;
        var before = undo[^1];
        undo.RemoveAt(undo.Count - 1);
        lastChange = null;
        Become(before);
    }

    private void Become(DocumentDesign design)
    {
        Design = design;
        // Undone all the way back to what was saved: nothing is left to save.
        HasChanges = !ReferenceEquals(design, saved);
        Say("");
        KeepDraft(HasChanges ? design : null);
        if (design.Block(SelectedId) is null)
            SelectedId = null;
        if (SelectedRow is null)
            SelectedRowId = null;
        Redraw();
    }

    private void KeepDraft(DocumentDesign? design)
    {
        var drafts = services.Settings.DesignDrafts.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        if (design is null ? !drafts.Remove(Key) : !Set(drafts, design))
            return;
        services.Settings.DesignDrafts = drafts;
    }

    private bool Set(Dictionary<string, DocumentDesign> drafts, DocumentDesign design)
    {
        drafts[Key] = design;
        return true;
    }

    private void ChangeBlock(string what, Func<DesignBlock, DesignBlock> change)
    {
        if (SelectedId is { } id)
            Change(what + id, d => DesignEditing.Change(d, id, change));
    }

    private void ChangeRow(string what, Func<DesignRow, DesignRow> change)
    {
        if (SelectedRow is { } row)
            Change(what + row.Id, d => DesignEditing.ChangeRow(d, row.Id, change));
    }

    private void ChangeTable(string what, Func<DesignTable, DesignTable> change) => Change(what, d => d with { Table = change(d.Table) });

    private bool CanUndo() => undo.Count > 0;
    private bool CanRedo() => redo.Count > 0;

    [RelayCommand(CanExecute = nameof(CanUndo))]
    private void Undo() => Step(undo, redo);

    [RelayCommand(CanExecute = nameof(CanRedo))]
    private void Redo() => Step(redo, undo);

    private void Step(List<DocumentDesign> from, List<DocumentDesign> to)
    {
        to.Add(Design);
        var design = from[^1];
        from.RemoveAt(from.Count - 1);
        lastChange = null;
        Become(design);
    }

    /// <summary>What can still be put on the page.</summary>
    public IReadOnlyList<DesignPart> Parts => [.. DesignEditing.CanAdd(Design, Kind).Select(k => new DesignPart(k, DesignEditing.Label(k)))];

    /// <summary>Adds a block and picks it. Without a spot it goes under the row picked, or at the end.</summary>
    public void Add(DesignBlockKind kind, DesignSpot? spot = null)
    {
        var id = Guid.NewGuid().ToString("N")[..8];
        var at = Design.Rows.ToList().FindIndex(r => r.Id == SelectedRow?.Id);
        Change(null, d => DesignEditing.Add(d, kind, spot ?? DesignSpot.OwnRow(at < 0 ? d.Rows.Count : at + 1), id));
        if (Design.Block(id) is not null)
            Pick(id);
    }

    [RelayCommand]
    private void AddPart(DesignPart part) => Add(part.Kind);

    public void Move(string id, DesignSpot spot)
    {
        Change(null, d => DesignEditing.Move(d, id, spot));
        Pick(id);
    }

    [RelayCommand]
    private void Remove()
    {
        if (Selected is not { } block)
            return;
        if (DesignEditing.IsNeeded(block.Kind))
        {
            Say($"{DesignEditing.Label(block.Kind)} can't come off a quote or invoice. You can move it.");
            return;
        }
        Change(null, d => DesignEditing.Remove(d, block.Id));
    }

    /// <summary>Moves what is picked one place up (-1) or down (1): within its column first, then into a row of its own.</summary>
    [RelayCommand]
    private void Nudge(string by)
    {
        if (SelectedRow is not { } row)
            return;
        var step = by == "-1" ? -1 : 1;
        var cell = row.Cells.FirstOrDefault(c => c.Blocks.Any(b => b.Id == SelectedId));
        if (Selected is not { } block || cell is null || row.Cells.Count == 1 && cell.Blocks.Count == 1)
        {
            Change(null, d => DesignEditing.MoveRow(d, row.Id, step));
            return;
        }
        var rowAt = Design.Rows.ToList().IndexOf(row);
        var at = cell.Blocks.ToList().IndexOf(block);
        var to = at + step;
        Move(block.Id, to < 0 ? DesignSpot.OwnRow(rowAt) : to >= cell.Blocks.Count ? DesignSpot.OwnRow(rowAt + 1)
            : new DesignSpot(rowAt, row.Cells.ToList().IndexOf(cell), step < 0 ? to : to + 1));
    }

    [RelayCommand]
    private void MoveRow(string by) => ChangeWholeRow(by == "-1" ? -1 : 1);

    private void ChangeWholeRow(int by)
    {
        if (SelectedRow is { } row)
            Change(null, d => DesignEditing.MoveRow(d, row.Id, by));
    }

    /// <summary>Drags the edge between two columns: of a row, or of the table of lines when there is no row.</summary>
    public void Resize(int? row, int cell, double share)
    {
        if (row is { } at)
            Change($"edge{at}-{cell}", d => DesignEditing.Resize(d, d.Rows[at].Id, cell, share));
        else
            Change($"column{cell}", d => DesignEditing.ResizeColumn(d, cell, share));
    }

    /// <summary>A drag has ended, so the next one is a step of its own.</summary>
    public void EndStep() => lastChange = null;

    // What is picked: a block with its row, a row on its own, or nothing, which shows the page's own boxes.

    public string? SelectedId { get; private set; }
    public string? SelectedRowId { get; private set; }
    public DesignBlock? Selected => Design.Block(SelectedId);
    public DesignRow? SelectedRow => Design.RowOf(SelectedId) ?? Design.Rows.FirstOrDefault(r => r.Id == SelectedRowId);

    public void Pick(string? blockId, string? rowId = null)
    {
        SelectedId = blockId;
        SelectedRowId = blockId is null ? rowId : null;
        lastChange = null;
        ShowAll();
    }

    [RelayCommand]
    private void PickPage() => Pick(null);

    public bool IsPage => SelectedRow is null;
    public bool IsBlock => Selected is not null;
    public bool IsRow => SelectedRow is not null && !IsLines;
    public bool IsLines => Selected?.Kind == DesignBlockKind.Lines;
    public string SelectedTitle => Selected is { } block ? DesignEditing.Label(block.Kind) : SelectedRow is not null ? "Row" : "The whole page";
    public bool CanRemove => Selected is { } block && !DesignEditing.IsNeeded(block.Kind);

    public string Hint => Selected?.Kind switch
    {
        DesignBlockKind.Logo => "Your logo is picked in Settings, Email wording. Without one, your business name shows.",
        DesignBlockKind.From or DesignBlockKind.Terms => "The words come from Settings, Email wording.",
        DesignBlockKind.Bank => IsQuote ? "The words come from Settings, Email wording. Handy on a quote that asks for a deposit." : "The words come from Settings, Email wording.",
        DesignBlockKind.PayButton => "Shows only on an invoice in Rand with something still to pay, once your PayFast merchant ID is in Settings, Email wording.",
        DesignBlockKind.Notes => "Shows only when a quote or invoice has notes.",
        DesignBlockKind.Number => "Also says Draft, PAID or VOID, so it always stays on the page.",
        DesignBlockKind.Lines => "Always has a row to itself, as it can run over several pages. Drag the edges between its columns on the page.",
        _ => "",
    };
    public bool HasHint => Hint.Length > 0;

    // The block picked

    public bool HasAlign => Selected is { Kind: not (DesignBlockKind.Lines or DesignBlockKind.Totals or DesignBlockKind.Divider or DesignBlockKind.Space) };
    public bool AlignLeft => Selected?.Align == DesignAlign.Left;
    public bool AlignCentre => Selected?.Align == DesignAlign.Centre;
    public bool AlignRight => Selected?.Align == DesignAlign.Right;

    [RelayCommand]
    private void Align(DesignAlign align) => ChangeBlock("align", b => b.Align == align ? b : b with { Align = align });

    public bool HasLetters => Selected is { Kind: not (DesignBlockKind.Logo or DesignBlockKind.Divider or DesignBlockKind.Space or DesignBlockKind.PayButton) };
    public bool HasColour => Selected is { Kind: not DesignBlockKind.Space };
    public bool HasBold => HasLetters && Selected?.Kind != DesignBlockKind.Title;

    public decimal? BlockSize
    {
        get => (decimal)Math.Round(Selected?.Size ?? Selected?.Kind switch
        {
            DesignBlockKind.Title => 22 * Design.TextSize / 9.5,
            DesignBlockKind.Number => 11 * Design.TextSize / 9.5,
            DesignBlockKind.Notes or DesignBlockKind.Terms => Design.TextSize - 0.5,
            _ => Design.TextSize,
        }, 1);
        set
        {
            if (value is { } size && size != BlockSize)
                ChangeBlock("size", b => b with { Size = (double)size });
        }
    }

    public bool BlockBold
    {
        get => Selected?.Bold == true;
        set
        {
            if (value != BlockBold)
                ChangeBlock("bold", b => b with { Bold = value });
        }
    }

    public DesignColour BlockColour { get; }

    public bool HasHeading => Selected is { } block && (DesignEditing.UsualHeading(block.Kind).Length > 0 || block.Kind == DesignBlockKind.Text);
    public string BlockHeading
    {
        get => Selected is { } block ? block.Heading ?? DesignEditing.UsualHeading(block.Kind) : "";
        set
        {
            if (value is not null && value != BlockHeading)
                ChangeBlock("heading", b => b with { Heading = value });
        }
    }

    public bool HasText => Selected?.Kind is DesignBlockKind.Text or DesignBlockKind.Title;
    public string TextLabel => Selected?.Kind == DesignBlockKind.Title ? "What it says (empty for the usual)" : "What it says";
    public string TextUsual => IsQuote ? "QUOTE" : "INVOICE";
    public string BlockText
    {
        get => Selected?.Text ?? "";
        set
        {
            if (value is not null && value != BlockText)
                ChangeBlock("text", b => b with { Text = value });
        }
    }

    public bool HasHeight => Selected?.Kind is DesignBlockKind.Logo or DesignBlockKind.Space;
    public string HeightLabel => Selected?.Kind == DesignBlockKind.Logo ? "How tall it may be" : "How much room";
    public double HeightLeast => Selected?.Kind == DesignBlockKind.Logo ? 16 : 4;
    public double HeightMost => Selected?.Kind == DesignBlockKind.Logo ? 160 : 120;
    public double BlockHeight
    {
        get => Selected?.Height ?? (Selected?.Kind == DesignBlockKind.Logo ? 56 : 12);
        set
        {
            if (!showing && HasHeight && Math.Abs(value - BlockHeight) > 0.4)
                ChangeBlock("height", b => b with { Height = Math.Round(value) });
        }
    }

    public bool HasAcross => Selected?.Kind == DesignBlockKind.Facts;
    public bool BlockAcross
    {
        get => Selected?.Across == true;
        set
        {
            if (value != BlockAcross)
                ChangeBlock("across", b => b with { Across = value });
        }
    }

    // Its row

    public DesignColour RowColour { get; }
    public bool RowHasFill => SelectedRow?.Fill is not null;
    public bool RowEdge
    {
        get => SelectedRow?.EdgeToEdge == true;
        set
        {
            if (value != RowEdge)
                ChangeRow("edge", r => r with { EdgeToEdge = value });
        }
    }

    public double RowGap
    {
        get => SelectedRow?.Gap ?? 0;
        set
        {
            if (!showing && SelectedRow is not null && Math.Abs(value - RowGap) > 0.4)
                ChangeRow("gap", r => r with { Gap = Math.Round(value) });
        }
    }

    public bool RowHasColumns => SelectedRow?.Cells.Count > 1;
    public bool PlaceTop => SelectedRow?.Place == DesignPlace.Top;
    public bool PlaceMiddle => SelectedRow?.Place == DesignPlace.Middle;
    public bool PlaceBottom => SelectedRow?.Place == DesignPlace.Bottom;

    [RelayCommand]
    private void Place(DesignPlace place) => ChangeRow("place", r => r.Place == place ? r : r with { Place = place });

    // The table of lines

    public IReadOnlyList<DesignColour> TableColours { get; }

    /// <summary>The columns shown, in order, then the ones that aren't. The same rows while the order stays, so a box being typed in is kept.</summary>
    public IReadOnlyList<DesignColumnRow> Columns
    {
        get
        {
            var kinds = Design.Table.Columns.Select(c => c.Kind).ToList();
            kinds.AddRange(Enum.GetValues<DesignColumnKind>().Except(kinds).ToList());
            if (!columns.Select(c => c.Kind).SequenceEqual(kinds))
                columns = [.. kinds.Select(k => new DesignColumnRow(this, k))];
            return columns;
        }
    }

    private IReadOnlyList<DesignColumnRow> columns = [];

    public bool TableRules
    {
        get => Design.Table.Rules;
        set
        {
            if (value != TableRules)
                ChangeTable("rules", t => t with { Rules = value });
        }
    }

    // The page as a whole

    public IReadOnlyList<DesignPreset> Presets => DesignPresets.All;

    /// <summary>Starts again from one of Ignis's own designs. Undo brings the last one back.</summary>
    [RelayCommand]
    private void StartFrom(DesignPreset preset)
    {
        Pick(null);
        Change(null, _ => preset.Make(Kind));
    }

    /// <summary>Takes the saved design of the other kind, with how to pay taken off for a quote or put in for an invoice.</summary>
    [RelayCommand]
    private void MatchOther()
    {
        var other = services.Settings.DocumentDesigns.For(IsQuote ? DocumentKind.Invoice : DocumentKind.Quote, Company.Value);
        Pick(null);
        Change(null, _ => DesignEditing.TurnedInto(other, Kind));
        Say(IsQuote ? "Laid out like your saved invoice, without how to pay." : "Laid out like your saved quote, with how to pay under the totals.");
    }

    public string MatchLabel => IsQuote ? "Make it like my invoice" : "Make it like my quote";

    public IReadOnlyList<DesignColour> PageColours { get; }

    public IReadOnlyList<Choice<string?>> Fonts { get; }
    public Choice<string?> Font
    {
        // Letters picked on the other PC that this one doesn't have are named, not swapped.
        get => Fonts.FirstOrDefault(f => f.Value == Design.Font) ?? Fonts[0];
        set
        {
            if (value is not null && value.Value != Design.Font && value != Font)
                Change("font", d => d with { Font = value.Value });
        }
    }

    public string FontNote => Design.Font is { } font && Fonts.All(f => f.Value != font) ? $"{font} isn't on this PC, so it shows in the usual letters here." : "";
    public bool HasFontNote => FontNote.Length > 0;

    public decimal? TextSize
    {
        get => (decimal)Design.TextSize;
        set
        {
            if (value is { } size && size != TextSize)
                Change("textsize", d => d with { TextSize = (double)size });
        }
    }

    public double Margin
    {
        get => Design.Margin;
        set
        {
            if (!showing && Math.Abs(value - Margin) > 0.4)
                Change("margin", d => d with { Margin = Math.Round(value) });
        }
    }

    public bool ShowFooter
    {
        get => Design.ShowFooter;
        set
        {
            if (value != ShowFooter)
                Change("showfooter", d => d with { ShowFooter = value });
        }
    }

    public string Footer
    {
        get => Design.Footer ?? "";
        set
        {
            if (value is not null && value != Footer)
                Change("footer", d => d with { Footer = value.Length == 0 ? null : value });
        }
    }

    public string MissingText => string.Join(" ", DesignEditing.Missing(Design, Kind));
    public bool HasMissing => MissingText.Length > 0;

    // Saving

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand), nameof(PutBackCommand))]
    public partial bool HasChanges { get; private set; }

    [ObservableProperty] public partial string Message { get; private set; } = "";
    [ObservableProperty] public partial bool Problem { get; private set; }

    private void Say(string message, bool problem = false)
    {
        Message = message;
        Problem = problem;
    }

    public string SaveLabel => IsQuote ? "Save for quotes" : "Save for invoices";

    [RelayCommand(CanExecute = nameof(HasChanges))]
    private void Save()
    {
        services.Settings.DocumentDesigns = services.Settings.DocumentDesigns.With(Kind, Company.Value, Design);
        KeepDraft(null);
        saved = Design;
        HasChanges = false;
        OnPropertyChanged(nameof(HasOwnDesign));
        Say($"Saved at {DateTime.Now:HH:mm}. {(IsQuote ? "Quotes" : "Invoices")} look like this from now on, on both PCs.");
    }

    /// <summary>Back to the design as last saved. Undo brings the changes back.</summary>
    [RelayCommand(CanExecute = nameof(HasChanges))]
    private void PutBack()
    {
        Pick(null);
        Change(null, _ => saved);
        KeepDraft(null);
        saved = Design;
        HasChanges = false;
        Say("Back to how it was saved.");
    }

    /// <summary>Whether the company picked has a design of its own, which it can let go of.</summary>
    public bool HasOwnDesign => Company.Value is { } id && services.Settings.DocumentDesigns.HasOwn(Kind, id);
    public string UseSharedLabel => IsQuote ? "Use the shared design for quotes" : "Use the shared design for invoices";

    /// <summary>Lets go of the company's own design, so it uses the shared one again. Undo brings its own back, to save.</summary>
    [RelayCommand]
    private void UseShared()
    {
        if (Company.Value is not { } id || !HasOwnDesign)
            return;
        Pick(null);
        services.Settings.DocumentDesigns = services.Settings.DocumentDesigns.Without(Kind, id);
        var shared = services.Settings.DocumentDesigns.For(Kind, id);
        Change(null, _ => shared);
        KeepDraft(null);
        saved = Design;
        HasChanges = false;
        OnPropertyChanged(nameof(HasOwnDesign));
        Say($"{Company.Label} uses the shared design again. Undo brings its own back, to save.");
    }

    /// <summary>Opens the sample as a real PDF, as a client would get it.</summary>
    [RelayCommand]
    private async Task SeePdf()
    {
        var sheet = Sample();
        try
        {
            var pdf = await Task.Run(() => DocumentPdfMaker.Make(sheet));
            services.Go.Pdf("Sample " + sheet.FileName, pdf);
            services.Go.MainToFront();
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            Webignite.Data.AppLog.Write("Making a sample PDF", e);
            Say("Couldn't make the PDF: " + e.Message, problem: true);
        }
    }

    public bool UsesXero => services.UsesXero;

    /// <summary>Quotes and invoices in Xero are mailed with this design's PDF, not Xero's.</summary>
    public bool InsteadOfXero
    {
        get => services.Settings.DocumentDesigns.InsteadOfXero;
        set
        {
            if (value == InsteadOfXero)
                return;
            services.Settings.DocumentDesigns = services.Settings.DocumentDesigns with { InsteadOfXero = value };
            OnPropertyChanged();
            Say(value ? "Quotes and invoices in Xero now go out with this design's PDF." : "Quotes and invoices in Xero go out with Xero's own PDF.");
        }
    }
}

/// <summary>Something that can be put on the page.</summary>
public sealed record DesignPart(DesignBlockKind Kind, string Label);

/// <summary>
/// A colour in the design tool: its name, the colour, and for one that can be left out a tick for whether there is one.
/// </summary>
public sealed partial class DesignColour(string label, Func<string?> get, Action<string?> set, string? start = null) : ObservableObject
{
    public string Label { get; } = label;
    public string? Code => get() ?? start;

    /// <summary>It can be none, so it has a tick.</summary>
    public bool CanBeNone => start is not null;
    public bool IsOn
    {
        get => get() is not null;
        set
        {
            if (value != IsOn)
                set(value ? start : null);
        }
    }

    [RelayCommand]
    private void Pick(string code) => set(code);

    internal void Show()
    {
        OnPropertyChanged(nameof(Code));
        OnPropertyChanged(nameof(IsOn));
    }
}

/// <summary>A column of the table of lines, shown or not.</summary>
public sealed partial class DesignColumnRow(DesignToolViewModel tool, DesignColumnKind kind) : ObservableObject
{
    public DesignColumnKind Kind { get; } = kind;
    public string Label { get; } = DesignEditing.Label(kind);

    /// <summary>What it is called unless it is given another heading.</summary>
    public string Usual { get; } = DesignEditing.UsualHeading(kind);

    private DesignColumn? Column => tool.Design.Table.Columns.FirstOrDefault(c => c.Kind == Kind);

    public bool IsShown
    {
        get => Column is not null;
        set
        {
            if (value != IsShown)
                tool.Change(null, d => DesignEditing.ShowColumn(d, Kind, value));
            // The last column with words stays, so its tick goes back.
            OnPropertyChanged();
        }
    }

    public string Heading
    {
        get => Column?.Heading ?? "";
        set
        {
            if (value is not null && Column is not null && value != Heading)
                tool.Change("columnheading" + Kind, d => DesignEditing.ChangeColumn(d, Kind, c => c with { Heading = value.Length == 0 ? null : value }));
        }
    }

    [RelayCommand]
    private void MoveLeft() => tool.Change(null, d => DesignEditing.MoveColumn(d, Kind, -1));

    [RelayCommand]
    private void MoveRight() => tool.Change(null, d => DesignEditing.MoveColumn(d, Kind, 1));

    internal void Show() => OnPropertyChanged(string.Empty);
}
