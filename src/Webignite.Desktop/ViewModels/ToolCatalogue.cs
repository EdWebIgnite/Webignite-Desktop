namespace Webignite.Desktop.ViewModels;

/// <summary>The areas of the app, as the tabs across the top of the window.</summary>
/// <summary>
/// The areas of the app, a tab each across the top. Business is shown as Accounts; the names here are the ones
/// saved, so they stay. The tabs' order is <see cref="ToolCatalogue.TabOrder"/>.
/// </summary>
public enum AppArea
{
    Mail,
    Business,
    Planner,
    Computer,
    Tools,
}

/// <summary>
/// One page or tool as its area's page shows it: a small tool in its own window (<see cref="Kind"/>), a page
/// (<see cref="Page"/>) or Planner with its own sidebar (<see cref="Section"/>), with its name, icon, the heading it
/// sits under there and a line on what it does. <see cref="Starts"/> says whether it is on the sidebar to begin with.
/// </summary>
public sealed record AppEntry(string Title, string Icon, AppArea Area, string Heading, string About, ToolKind? Kind = null, Page? Page = null,
    string? Section = null, bool Starts = false)
{
    /// <summary>Its key on the menus, the same one the sidebar knows it by, so pinning it finds it.</summary>
    public string MenuKey => Kind is { } kind ? SidebarViewModel.KeyOf(kind)
        : Section is { } section ? SidebarViewModel.KeyOfSection(section)
        : SidebarViewModel.KeyOf(Page!.Value);
}

/// <summary>
/// Everything the app has, by area, in the order each area's page shows it. The sidebar is the shortlist: it starts
/// with the few marked <see cref="AppEntry.Starts"/> and holds whatever the person pins. Pages and tools are named
/// here once; the sidebar takes its names from here too.
/// </summary>
public static class ToolCatalogue
{
    private const string Day = "Day to day";
    private const string Clients = "Clients";
    private const string Kept = "Files and notes";
    private const string Small = "Small tools";
    private const string Sites = "Web pages";
    private const string Brand = "Pictures and brand";

    /// <summary>
    /// Whether this computer has a tool. A Mac leaves out those that work on the whole screen and saving a page as a
    /// PDF or picture, which its own browser isn't used for.
    /// </summary>
    public static bool IsHere(ToolKind kind) => !Here.IsMac || kind is not (ToolKind.Ruler or ToolKind.ScreenText or ToolKind.PageCapture);

    // Every tool there is, on any computer. It has to stand above All, which is made from it.
    private static readonly IReadOnlyList<AppEntry> Every =
    [
        new("Mail", "Mail", AppArea.Mail, "Mail", "Every mailbox in one place.", Page: Page.Mail, Starts: true),

        new("Overview", "Overview", AppArea.Planner, Day, "What needs you today: money owed, quotes waiting, overdue tasks and decisions.", Page: Page.Overview, Starts: true),
        new("Planner", "Planner", AppArea.Planner, "Planner", "Projects, tasks, your calendar, diary and time.", Section: "planner", Starts: true),
        new("My pages", "Tiles", AppArea.Planner, Day, "Pages you put together yourself from widgets.", Page: Page.MyPages),
        // A PA's contacts go with mail: they are on the Mail tab, beside Mail.
        new("Contacts", "Contacts", AppArea.Mail, "Mail", "The people you deal with, linked to their clients.", Page: Page.Contacts),
        new("Clients and billing", "Clients", AppArea.Business, Clients, "Clients, their quotes and invoices, money and what recurs, on tabs.",
            Page: Page.Billing, Starts: true),
        new("Studio", "Studio", AppArea.Business, Clients, "How the work links up, from first quote to paid.", Page: Page.Studio),
        new("Quote and invoice design", "Panels", AppArea.Business, Clients, "Lay out your quotes and invoices yourself: what goes where, columns, colours and letters.", ToolKind.Design),

        new("Files", "Folder", AppArea.Computer, Kept, "Your folders and client files, with tags and quick look.", Page: Page.Files, Starts: true),
        new("Notes", "Notes", AppArea.Computer, Kept, "Notebooks, checklists and notes about clients and projects.", Page: Page.Notes, Starts: true),
        new("Letters", "Letter", AppArea.Computer, Kept, "Write on your own letterhead, with the client's details filled in, and save it as a PDF.", ToolKind.Letters),
        new("PDF tools", "Quotes", AppArea.Computer, Kept, "Join, split, sign and shrink PDF files, black out words, or lock one with a password.", Page: Page.Pdf),
        new("Compare", "Compare", AppArea.Computer, Small, "See what differs between two files or two pieces of text.", ToolKind.Compare),
        new("Duplicate files", "Duplicates", AppArea.Computer, Small, "Find copies of the same file in a folder.", ToolKind.Duplicates),
        new("Folder tidy-up", "FolderMove", AppArea.Computer, Small, "Files lying loose in Downloads, each with the folder it belongs in. You say yes first.", ToolKind.Tidy),
        new("Calculator", "Calculator", AppArea.Computer, Small, "Quick sums without leaving Ignis.", ToolKind.Calculator),
        new("Money calculators", "Percent", AppArea.Computer, Small, "VAT on or off, markup and margin, loan repayments and what to charge per hour.", ToolKind.MoneySums),
        new("Converter", "Swap", AppArea.Computer, Small, "Currencies at today's rate, sizes, weights, distances and more.", ToolKind.Converter),
        new("Alarms and clock", "Alarm", AppArea.Computer, Small, "Alarms, a countdown, a stopwatch and the time in other countries.", ToolKind.Clock),
        new("Open programs", "Launch", AppArea.Computer, Small, "Your programs, folders and websites, a click each.", ToolKind.Launcher),
        new("Password generator", "Key", AppArea.Computer, Small, "Word or random passwords, made on this PC and never saved.", ToolKind.Passwords),
        new("Text snippets", "Snippets", AppArea.Computer, Small, "Bits of text you type often, ready to paste.", ToolKind.Snippets),
        new("Screen ruler", "Ruler", AppArea.Computer, Small, "Measure anything on screen in pixels.", ToolKind.Ruler),
        new("Text from the screen", "ScreenText", AppArea.Computer, Small, "Copy the words out of a picture or any part of the screen.", ToolKind.ScreenText),
        new("Mark-up", "Markup", AppArea.Computer, Small, "Draw and write on a screenshot to show someone what you mean.", Page: Page.Markup),

        new("Browser and phone preview", "Browser", AppArea.Tools, Sites, "See a page at phone, tablet and desktop sizes.", ToolKind.Browser),
        new("Site check", "SiteCheck", AppArea.Tools, Sites, "Check that client websites are up and their certificates are in date.", Page: Page.SiteCheck),
        new("Site crawler", "Crawler", AppArea.Tools, Sites, "Go through a whole site for broken links and missing titles.", Page: Page.Crawler),
        new("Page to PDF or picture", "PageCapture", AppArea.Tools, Sites, "Save a whole web page as a PDF or a picture.", ToolKind.PageCapture),
        new("Is a domain free?", "DomainFree", AppArea.Tools, Sites, "Try a name with .co.za, .com and the other endings to see which can still be had.", ToolKind.Domains),
        new("DNS records", "Dns", AppArea.Tools, Sites, "Look up where a domain points and who handles its mail.", ToolKind.Dns),
        new("Web helpers", "Code", AppArea.Tools, Sites, "Placeholder pictures, px to rem and other small helpers.", ToolKind.WebHelpers),
        new("QR code", "Qr", AppArea.Tools, Sites, "A QR code for a link, a Wi-Fi network or a phone number.", ToolKind.Qr),
        new("Smaller pictures", "Picture", AppArea.Tools, Brand, "Make smaller copies of pictures, or change their format.", ToolKind.Images),
        new("Logos and brand sheet", "Logos", AppArea.Tools, Brand, "A logo pack, favicons and a brand sheet from one file.", ToolKind.Logos),
        new("Social images", "Social", AppArea.Tools, Brand, "Pictures cut to the right size for each social network.", ToolKind.Social),
        new("Colours", "Palette", AppArea.Tools, Brand, "Pick a colour from the screen and get its codes, shades and what goes with it.", ToolKind.Colours),
    ];

    public static IReadOnlyList<AppEntry> All { get; } = [.. Every.Where(e => e.Kind is not { } kind || IsHere(kind))];

    /// <summary>The tabs across the top, in order: Mail, Planner, Accounts, Computer, Tools.</summary>
    public static readonly IReadOnlyList<AppArea> TabOrder = [AppArea.Mail, AppArea.Planner, AppArea.Business, AppArea.Computer, AppArea.Tools];

    public static string AreaTitle(AppArea area) => area switch
    {
        AppArea.Mail => "Mail",
        AppArea.Business => "Business",
        AppArea.Planner => "Planner",
        AppArea.Computer => "Computer",
        _ => "Tools",
    };

    /// <summary>The palette brush an area's icons are drawn in: "AreaMail", "AreaPlanner", "AreaAccounts", "AreaComputer", "AreaTools".</summary>
    public static string AreaTint(AppArea area) => area switch
    {
        AppArea.Mail => "AreaMail",
        AppArea.Planner => "AreaPlanner",
        AppArea.Business => "AreaAccounts",
        AppArea.Computer => "AreaComputer",
        _ => "AreaTools",
    };

    public static string AreaIcon(AppArea area) => area switch
    {
        AppArea.Mail => "Mail",
        AppArea.Business => "Money",
        AppArea.Planner => "Planner",
        AppArea.Computer => "Folder",
        _ => "Tools",
    };

    /// <summary>The page a tab opens: Mail itself, Planner's Home (with Planner's own sidebar), or the area's page of tiles.</summary>
    public static Page AreaPage(AppArea area) => area switch
    {
        AppArea.Mail => Page.Mail,
        AppArea.Planner => Page.Home,
        AppArea.Business => Page.Business,
        AppArea.Computer => Page.Computer,
        _ => Page.Tools,
    };

    /// <summary>
    /// The area a page belongs to, so its tab is lit while the page is open: its own area, an area's page of tiles,
    /// or Planner for the Planner pages. Overview and Settings belong to none.
    /// </summary>
    public static AppArea? AreaOf(Page page, bool inPlanner)
    {
        // Overview is a tab of its own, before the areas.
        if (page == Page.Overview)
            return null;
        if (inPlanner)
            return AppArea.Planner;
        if (All.FirstOrDefault(e => e.Page == page) is { } entry)
            return entry.Area;
        return page switch
        {
            // The tabs of Clients and billing: clients, quotes, invoices, money and what recurs.
            Page.Clients or Page.Quotes or Page.Invoices or Page.Money or Page.Retainers => AppArea.Business,
            Page.Business => AppArea.Business,
            Page.Computer => AppArea.Computer,
            Page.Tools => AppArea.Tools,
            _ => null,
        };
    }

    public static AppEntry Of(ToolKind kind) => Every.First(t => t.Kind == kind);

    public static AppEntry Of(Page page) => All.First(t => t.Page == page);

    /// <summary>A small tool's entry for the sidebar, named as on its area's page.</summary>
    public static ToolLink Link(ToolKind kind)
    {
        var entry = Of(kind);
        return new ToolLink(kind, entry.Title, entry.Icon);
    }

    /// <summary>The menu keys of tools added since the menus became a shortlist: they stay off the menus of an install that is updated. Add a new tool here.</summary>
    public static IReadOnlyList<string> AddedLater { get; } =
        [.. ((ToolKind[])[ToolKind.MoneySums, ToolKind.Converter, ToolKind.Clock, ToolKind.Launcher, ToolKind.Tidy, ToolKind.Letters]).Select(SidebarViewModel.KeyOf)];

    /// <summary>The menu keys of what starts off the sidebar: everything not marked to start there.</summary>
    public static IReadOnlyList<string> OffToStart { get; } = [.. All.Where(t => !t.Starts).Select(t => t.MenuKey)];
}
