namespace Webignite.Core;

/// <summary>
/// One update's note: what was added, each in a line of plain words, and the areas that had fixes (said as "Fixes
/// for Mail", never the detail). <see cref="Id"/> is new for each note, so the note shows once.
/// </summary>
public sealed record WhatsNewNote(string Id, IReadOnlyList<string> Added, IReadOnlyList<string> FixedIn)
{
    /// <summary>"Fixes for Mail, and Quotes and invoices." or empty when nothing was fixed.</summary>
    public string Fixes => FixedIn.Count switch
    {
        0 => "",
        1 => $"Fixes for {FixedIn[0]}.",
        _ => $"Fixes for {string.Join(", ", FixedIn.Take(FixedIn.Count - 1))} and {FixedIn[^1]}.",
    };

    public bool HasAdded => Added.Count > 0;
    public bool HasFixes => FixedIn.Count > 0;
}

/// <summary>
/// What's new, the note shown once after an update. Only the newest note shows, even when updates were skipped.
/// A change that people would notice adds its line to the newest note, or starts a new note (newest first) when
/// the one on top has already gone out. Lines are plain South African English with no em dashes.
/// </summary>
public static class WhatsNew
{
    // The areas fixes are named by.
    public const string Mail = "Mail", Billing = "Quotes and invoices", Clients = "Clients", Planner = "Planner",
        Files = "Files", Settings = "Settings", Assistants = "Claude and ChatGPT", Phone = "the phone app",
        Overview = "Overview", Tools = "PDFs, pictures, Mark-up and recording",
        Web = "the web tools", Shell = "windows, tabs and the menu";

    public static IReadOnlyList<WhatsNewNote> Notes { get; } =
    [
        new("2027-01-02-phases",
        [
            "A project's Timeline zooms out from weeks to months and quarters, for projects that run a year or more. Each heading is a phase with a bar of its own and how much is done, and folds up with a click. Milestones are diamonds.",
            "Meetings on a project's Client tab, with notes and who was there. Mark a line of the notes as an action and the actions become tasks in one click, and the notes go out as a mail you check first. A meeting already in the calendar: right-click it, Link to a project.",
            "Prepare a brief on such a meeting also shows what is still open from the earlier ones.",
            "A new project template, Client programme (12 months), with phases, milestones and what waits on what. It opens on the Timeline.",
            "Letters, under Computer: write on your own letterhead with the client's name and address filled in, see the pages as you type, and save as a PDF or mail it. Right-click a client, Write a letter.",
        ],
        [Planner]),
        new("2027-01-02-private-pdfs",
        [
            "In PDF tools, Black out hides names, ID, bank and card numbers or anything you draw a box over. What is under the black is taken out of the file when you save.",
            "PDF tools can lock a PDF with a password, and open one that has a password.",
            "Folder tidy-up, under Computer, goes through the files lying loose in Downloads (or any folder) and shows where each belongs, by the client, project or invoice number in its name and by rules of your own. Nothing moves until you click, and it can be put back.",
            "My pages on the top bar opens a list with a page on each line, and New page always in view.",
        ],
        [Settings]),
        new("2027-01-02-feedback",
        [
            "When you tick off a milestone, or the last task under a heading, Ignis offers a mail that asks the client how it went. Right-click their reply and pick This is feedback for, then type the rating on the project's Client tab. All projects shows the latest rating.",
            "A client's page has all their mail under Mail: every folder, with older mail fetched as you scroll, All, Received, Sent and Unread, and a search. Read, reply, archive and file it there without leaving the page.",
            "Timeline on a client's page lists their mail, quotes, invoices, payments, meetings and notes by date.",
            "On My pages, a mail widget is a mailbox you can read and answer mail in. Pick whose mail it shows: the whole inbox, a client's or a project's. Drag mail onto a project's mailbox to file it there.",
            "A task can wait on a task in another project. Under Blocked by, type part of its name or the project's. The Timeline marks it beside the bar, and a click opens the other task.",
        ],
        []),
        new("2027-01-02-back-button",
        [
            "The back arrow works like a browser's: each press goes one step further back through where you have been, whichever page, client, invoice, project or mail that was. Alt+Left and Alt+Right and the mouse's side buttons do the same, and Esc still closes what is open.",
            "A project has a Client tab with what you still need from the client: who you asked, by when, and a mail with the list. Tick each as it comes in. What is late also shows on My day.",
            "The Client tab also keeps the project's forms and surveys, such as Google Forms: who each is for, when it closes, a mail with the link, and a summary of the answers once you attach the results as a CSV or Excel file.",
        ],
        []),
        new("2027-01-02-mail-buttons",
        [
            "Mail's buttons in the ribbon (Archive, Delete, Flag and the rest) sit right above the open mail, and move with it when you drag the line or change the window's size.",
            "Drag anything in the ribbon to another place, on any tab. Right-click the ribbon to put it back in the usual order.",
        ],
        []),
        new("2027-01-02-side-menu-dock",
        [
            "On the side menu a click on a heading folds it, also Work and Plan on Planner's list, and a folded heading or an icon still shows what is unread inside.",
            "Entries on the side menu can be dragged to another place.",
            "The side menu has buttons for the Browser and for every page, and says when an update is ready at any width.",
            "With the dock or the side menu and no tabs, the whole menu (Ctrl+M) has the bell, the Browser, chat, the version and everything in Business, Computer and Tools.",
            "A full dock fits a small window, and groups and Planner on it show their counts.",
        ],
        [Shell]),
        new("2027-01-02-small-items",
        [
            "With the tabs across the top, Mail's buttons for the open mail (Archive, Delete, Flag and the rest) sit in the ribbon, so the mail starts higher up.",
            "The client and contact beside a mail's sender fold away with the small arrow next to them.",
            "Money calculators under Computer: VAT on or off, markup and margin, loan repayments, and what to charge per hour.",
            "A converter under Computer: currencies at the day's rate, sizes, weights, temperatures and more.",
            "Alarms and clock under Computer: alarms, a countdown, a stopwatch and the time in other countries.",
            "Open programs under Computer: your own programs, folders and websites, a click each.",
            "My pages has a Project progress widget, and widgets for the four new tools.",
            "A client's page starts with At a glance: what they owe, when you were last in touch, the next meeting, and who is waiting on whom.",
        ],
        []),
        new("2026-12-31-business-third-pass",
        [
            "The PDF drawn for an invoice or quote in Xero says what Xero has now, also when it was changed there.",
            "A client or project picked while the timer runs is who the time is kept for.",
            "Quotes and invoices brought in from a spreadsheet keep their own currency, and credit notes and bills in it are left out and listed.",
            "Bank statements saved from Excel with semicolons or tabs can be read.",
            "A company with its own quote or invoice design can go back to the shared one.",
            "A login half typed on a client's page is kept when you go somewhere else, and so is what was typed about the client when you add someone.",
            "A cleared checklist on a client's page can be put back with Undo.",
            "A final invoice that its deposits paid in full can be voided, so it can be made again.",
            "Snoozing a mail can be undone.",
            "A repeating task says when it is back, with Undo, wherever you tick it off.",
            "A repeating meeting that began long ago is added to your calendar from today on, and a single one added from a mail can be undone.",
            "Removing a notebook can be undone, with the notes that were in its Deleted.",
            "A photo put in a PDF is at most an A4 page, and a see-through logo in one is on white.",
            "Claude and ChatGPT can read the dates in an Excel file.",
            "Several pictures picked in Files open together, with the arrow keys going through just those.",
            "The speed test says what would help again, such as smaller pictures, now that Google gives its advice another way.",
            "A diary you rename in Settings keeps its colour and Google calendar, and one you take out can be put back with Undo.",
            "Connecting Xero has Stop waiting, for when you closed the browser.",
            "Ctrl+K finds projects and the tasks in them.",
            "A tab or window with only a client, project, invoice or Settings open closes when you close it, and what you typed is saved.",
            "On the phone, going back from a half-typed task or calendar entry asks first.",
        ], [Billing, Clients, Assistants, Mail, Planner, Files, Tools, Web, Settings, Overview, Shell, Phone]),
        new("2026-12-31-undo-everywhere",
        [
            "The phone app has a new, brighter look, and it's yours to change: pick a style (Bright, Classic or Airy) and one of seven colours in its Settings.",
            "A person, client, quote or invoice you delete and put back with Undo is put back on your other PC too.",
            "Scrolling down the mail list on the phone shows all the mail already on it, with or without a connection.",
            "A backup you unlocked to restore can be taken back: Don't restore in Settings leaves your data as it is.",
        ], [Phone, Mail, Billing, Clients, Settings]),
        new("2026-12-31-microsoft-mail",
        [
            "Outlook.com, Hotmail, Live and Microsoft 365 mailboxes can now be added. Pick it under Which mail do you use?, click Sign in with Microsoft and sign in on Microsoft's page in your browser. Ignis never sees the password.",
            "A phone signed in from your PC gets a Microsoft mailbox by itself, like your others.",
        ],
        []),
        new("2026-12-31-phone-scrolling",
        [
            "The mail list and the calendar on the phone scroll again under a slow finger, and so does an open mail that locks its own page.",
        ], [Phone, Mail]),
        new("2026-12-31-phone-bug-run",
        [
            "A quote or invoice changed on the phone keeps its quantities and prices to the last decimal, and takes the currency of the company you pick.",
            "An invoice made final on the PC keeps its lines, whatever was changed on a phone that hadn't heard yet.",
            "An invoice's mail sent later from Drafts on the phone marks the invoice as emailed, and Email isn't offered twice while it goes.",
            "A mail that didn't go is said on the phone until you tap OK, not only for a few seconds.",
            "Sent and Drafts on the phone show who a mail goes to, and opening a conversation reads all of it.",
            "Pull down on Mailboxes on the phone to read your folders and what is unread again.",
            "When the sync server signs the phone out, the phone says so and how to sign in again, and your business's details go from it.",
            "Settings on the phone says when Android keeps Ignis's notifications back, with a button to turn them on.",
            "The phone's reminders follow each task's own reminder time.",
            "Archive in a Gmail mailbox puts mail in All Mail, as Gmail does, unless the mailbox already has an Archive folder.",
        ], [Phone, Mail, Billing, Planner]),
        new("2026-12-30-phone-fixes",
        [
            "Swiping a mail on the phone works as in Gmail: the list no longer scrolls away under your thumb halfway through, and a quick flick does it without dragging the mail a third of the way.",
            "Swiping across the calendar on the phone turns the month, week or day every time, also when your thumb drifts up or down.",
            "An open mail on the phone reads as in Gmail: laid out at the phone's width with writing of a size to read, in the mail's own layout for a phone when it has one, and darkened in the dark look, instead of a desktop page made small.",
            "The top of an open mail is kept small, so the mail has the screen: the subject, who it's from and when. Tap the sender for their address, everyone it went to and the full date.",
            "A mail you are writing on the phone is kept in Drafts when you switch to another app, and one that can't be sent or kept for want of signal comes back up as you typed it.",
            "When your PC couldn't do something you asked on the phone, such as emailing an invoice, the phone goes on saying so until you tap OK, and the PC says it too.",
            "Quotes, invoices and what's owed stay out of the picture Android shows in its list of recent apps (Android 13 and newer).",
        ], [Phone, Mail, Billing]),
        new("2026-12-29-second-pass",
        [
            "Click an email address in a mail to write to it here.",
            "Mail moved from Important, a category or a search stays on that list.",
            "When a mail changes a meeting's end or place, or the dates of one that repeats, it offers to change it in your calendar.",
            "Going through mail one at a time shows each mail's files, to open with a click.",
            "A mailbox whose password was refused is tried less and less often, so the mail host doesn't block your PC. Type the password again to try at once.",
            "Words typed and not sent yet, such as a comment, a new task's name or a message, stay with their task or project, also after the app closes.",
            "Meetings that repeat by Outlook's rules, or every year, go into the calendar on every date.",
            "Calendar and Find a time read Google as far ahead as you look, and a time taken since it was offered is said before you book it.",
            "Your own to-dos show in the My tasks widget on My pages, and at their time on the calendar.",
            "Undo puts back a file taken off a task, a link taken off a project, and a to-do ticked off or moved.",
            "A deleted note's words can be picked and copied.",
            "What was typed in a PDF form shows everywhere, and stays when you turn pages, take some out or put PDFs together.",
            "After Save as, the PDF tools go on with the new file and leave the first one alone.",
            "Phone photos stand upright in previews, chat, projects and Mark-up.",
            "Rename or move a client's folder in Files and the client, projects, Favourites and tags follow.",
            "Cut in Files and paste in File Explorer, or the other way round, moves the files.",
            "Rich text files (.rtf) show their words.",
            "A link meant for a new tab opens in its own tab in the Browser, next to the page you were on, and sign-in windows find their way back.",
            "Clear what sites keep in the Browser, such as cookies and sign-ins, from the address bar.",
            "Site check tells a site that is only on www, and a lookup that failed, from one that is down or a record that is missing.",
            "Taking a site off the watch can be undone, with its 30 days.",
            "DNS records counts the lookups inside an SPF record, and says when DMARC reports to another domain won't arrive.",
            "Smaller pictures, social images and logos come out smooth, and phone photos keep their colours.",
            "Settings changed on both PCs come together: each keeps what the other changed, instead of one copy replacing the other.",
            "If the sync server is ever put back from a backup, your PCs notice and send it what it's missing.",
            "A company can go back to the shared mail branding with one click, and what you typed for one company stays while you look at another.",
            "Backups say which PC they're from, so two PCs can share a folder, and Settings shows what an old restore still takes up.",
            "Copy buttons for your recovery key and two-factor codes, and a warning if you close Ignis before keeping them.",
            "The program behind the ChatGPT connection updates itself.",
            "Ctrl+B folds the side menu, as its tip says.",
            "Closing Ignis names everything that isn't saved, each time, not only the first.",
            "A chat message you haven't sent waits for you when the chat or Ignis closes.",
            "After you restore a backup, syncing waits until you press Sync now, so the mistake you undid doesn't come straight back.",
            "A page in a window of its own has a Back arrow, and Esc, F5, Ctrl+N, Ctrl+Z and Ctrl+K work there.",
            "The tabs across the top work with the keyboard and with a screen reader.",
            "To-dos added, changed or ticked by Claude and ChatGPT show under what they changed.",
            "On the phone, a mail address in a mail starts a mail in Ignis, and To suggests your clients and Contacts.",
            "On the phone, a mailbox you take off stays off, and a signature you write there is kept.",
        ], [Mail, Planner, Files, Tools, Web, Settings, Shell, Overview, Clients, Assistants, Phone]),
        new("2026-12-30-phone-smooth",
        [
            "On the phone one screen now takes the place of another cleanly: the old one fades out before the new one shows, as in Android's own apps, and an open mail comes in with it.",
            "Sort a mail list on the phone: tap the order chip after the filters for newest first, oldest first, unread first or by sender. It's kept for every list.",
            "The phone answers a tap sooner: opening Mailboxes, a task, a calendar entry, a quote or an invoice, and Reply and Forward, no longer hold the screen up while they read.",
            "A reminder to chase an overdue invoice shows on the phone's My day and home screen without the amount, as those open without a fingerprint. The amount is on the invoice.",
        ], [Phone]),
        new("2026-12-29-mail-services",
        [
            "Adding a mailbox now asks which mail you use, and picks it from your address where it can. iCloud, Gmail and Google Workspace, Yahoo, AOL, Fastmail, Zoho, GMX and Mweb get their servers filled in, and where a service wants an app password Ignis says so and links to where you make one.",
            "iCloud mailboxes sign in: Apple wants one name for incoming mail and another for sending, and Ignis finds both.",
            "A mailbox on your own domain is easier to add. Ignis sees when the domain's mail is with Google or Microsoft, and when the usual server names don't answer it tries the others and port 587 before asking you.",
            "Under Show server settings you can type the sign-in name, and another for sending, for hosts that don't use the email address.",
        ],
        []),
        new("2026-12-29-phone",
        [
            "Ignis on Android opens straight on your mail, without a fingerprint. Only quotes, invoices and what's owed ask for it: once, and again after five minutes away.",
            "Make quotes and invoices on the phone and email them with their PDF from where you are. If you use Xero, your PC puts them in, or approves and emails them, the next time Ignis is open there.",
            "Tick off, add, change and delete tasks and calendar entries on the phone, with Undo. Your PC does it the next time Ignis is open there, in Google Calendar too when that's where the entry is.",
            "New mail shows on the phone as it lands while Ignis is open, and you can reply, delete or archive from the notification.",
            "On the phone, hold a mail to pick several, filter the list, snooze a mail or send one later, search the mail server for what isn't on it, see a conversation as one row, and choose what a swipe does.",
            "The phone reminds you before an appointment or a task with a time, and says in the morning what's due. Set when in the phone's Settings.",
            "Put Ignis on the phone's home screen: today, unread mail, your next appointment, or a row of quick buttons. Share a page, photo or file from another app to Ignis as a mail, a task or an appointment.",
            "Ignis on Android has a fresh look, with the sender's initials beside each mail, and screens and swiped mails that move with your finger.",
        ], [Phone]),
        new("2026-12-28-phone-speed",
        [
            "Ignis on Android is much quicker: it opens faster, scrolling is smoother, a mail opens at the tap, and going back or changing tabs shows the screen as you left it.",
            "Archive or delete a mail on the phone and you're back in the list straight away, with Undo, while the mail server catches up. Scroll down for older mail and it keeps coming.",
        ],
        [Phone]),
        new("2026-12-28-business-fixes",
        [
            "A retainer shows when it ends. Clear the date to let it go on, or to start one again that has ended.",
            "Undo takes a card statement you brought in out again.",
            "Money in another currency is shown on its own, never added in with the rest.",
        ], [Billing, Clients, Overview, Assistants]),
        new("2026-12-28-recurring-send",
        [
            "On Recurring, pick another day for a client's next invoice right in the list. Only that one moves; the months after it stay on their usual day.",
            "Send now on a recurring invoice makes it final and emails it there and then, and it doesn't go again on its usual day.",
        ],
        [Billing]),
        new("2026-12-28-document-design",
        [
            "Lay out your quotes and invoices yourself: drag the logo, details, totals and banking details where you want them, make columns, and pick the colours, letters and table columns on a live page. Open it from Settings, Quotes and invoices, or Change how it looks beside See as PDF.",
        ],
        []),
        new("2026-12-28-one-restart",
        [
            "An update now always takes you to the newest version in one restart, even when another came out after Ignis had one ready.",
        ], []),
        new("2026-12-28-mail-layouts",
        [
            "Mail that came up blank, jumbled or off to one side now shows as it was sent: newsletters, invitations, invoices and receipts, with their columns, buttons and cards in the right place.",
        ], [Mail]),
        new("2026-12-27-three-clicks", [], [Mail]),
        new("2026-12-27-drafts", [], [Mail]),
        new("2026-12-27-copy-text",
        [
            "Pick and copy almost any words on a page: a mail's subject, a client's details, an invoice number, a total, a message. Drag over them, double-click a word or click three times for the lot, then Ctrl+C or right-click, Copy. In a list a click still opens the row.",
            "Right-click a mail in the list, More options, to copy its subject.",
        ],
        []),
        new("2026-12-23-mac",
        [
            "Ignis runs on a Mac too (macOS 14 or newer, Intel or Apple chip), with your mail, clients, quotes, invoices, planner, files and the browser with its phone preview. Screenshots, recording and the other tools that work on the whole screen stay on Windows.",
        ],
        []),
        new("2026-12-23-mail-and-invites",
        [
            "Answer an invite from its mail with Accept, Maybe or Decline. The answer opens for you to send, and the meeting goes in or out of your calendar once it has gone.",
            "A meeting added from a mail goes into Google too, when the diary is one read from Google. Pick which diary it goes in.",
            "A client's page and a contact's page show mail from the mail server too, not only what is kept on this PC.",
            "Keep in touch and mail waiting for a reply also look on the mail server, so you aren't reminded about someone who has answered.",
        ],
        [Mail, Planner]),
        new("2026-12-23-app-fixes",
        [
            "Older chat messages can be read again: Show earlier messages is at the top of the chat.",
            "A reminder follows the task, meeting or renewal it is for as soon as that changes.",
            "Overview says when no backup has ever worked, and what is owed even when nothing is late yet.",
            "Undo after replacing a receipt brings the old file back.",
            "PDFs and attachments you opened are cleared off this PC as Ignis closes, unless you changed them.",
            "Claude and ChatGPT go by your own name, and a to-do's notes they replaced can be put back.",
            "When the shared space on the server is full, only files wait. Everything else keeps syncing.",
            "On the phone, pictures in a mail load only when you say so, and an event's place opens the map.",
            "Buttons and links that were hard to read in some colour sets are clear now.",
            "Removing a file tag or a mail sorting group has Undo, and a tag goes back on the files that had it.",
            "Send test under your mail layout no longer saves it first.",
            "A company starts charging VAT once its number and registration date are filled in.",
            "Backing up by hand many times in a day no longer pushes older days' backups out.",
            "The recording shortcut can be turned off, and a sign-in to Google can be stopped while it waits.",
            "A currency picked on one PC shows on the other as soon as it syncs.",
        ],
        [Settings, Assistants, Phone, Overview]),
        new("2026-12-23-computer-fixes",
        [
            "Undo for notes deleted for good, a removed snippet, a cleared palette and a recording closed without saving.",
            "Copies in Files keep their dates and marks, and one that fails leaves no half a file behind.",
            "Blur in Mark-up covers completely: nothing of what was under it can be worked back.",
            "Words typed on a PDF land where you clicked on a cropped page, and take letters such as Ł and Ж.",
            "AltGr types its letters again where a shortcut has the same keys, such as ß on AltGr+S.",
            "The word password maker starts at five words and measures them as strictly as the other one.",
            "The website watch says when a home page is missing, and copes with a site without https.",
        ],
        [Files]),
        new("2026-12-23-planner-fixes",
        [
            "Find a time skips public holidays, and says which days it left out and why. A birthday or a renewal in the diary no longer blocks a day.",
            "What you're typing in the diary or on a day in the week is still there after you turn the page.",
            "Undo after moving a task puts it back under its heading, with its subtasks and what it was waiting for.",
            "A time typed with a quick to-do is its due time, so its reminder comes.",
            "A timer started on a task goes under its project, at that project's rate.",
            "Cards on a project's board can be dragged while the list is grouped.",
            "Files of deleted tasks are cleared off this PC after 30 days.",
        ],
        [Planner]),
        new("2026-12-23-mail-fixes",
        [
            "Run now under Mail rules says what would change before it does anything, and can be undone.",
            "When the connection drops as a mail goes, It did go marks it as sent without sending it twice.",
            "A mail still waiting out its Undo seconds when Ignis or the PC stops is in Drafts the next time.",
            "Mail snoozed on another PC shows in a Snoozed folder.",
        ],
        [Mail, Clients]),
        new("2026-12-23-business-fixes",
        [
            "The books can start from what was in the bank before Ignis: type it under the balance sheet on Money, Books.",
            "Refunds on a card statement come off the card's spending and its budget.",
            "Marking a domain or hosting as renewed can be undone.",
        ],
        [Billing, Clients, Overview]),
        new("2026-12-23-bug-review",
        [
            "Searching your mail can look on the mail server too, for mail older than what is kept on this PC. The link is under the results.",
            "A meeting invite that repeats can go into the calendar on every date, and a mail that moves or cancels the meeting can move it there or take it out.",
            "Leave, trips and anything else over several days in Google Calendar shows on each of its days.",
            "Before a meeting is moved, Ignis says when Google will mail its guests.",
            "Changes to clients, contacts, quotes, invoices and spending reach the other person's PC in seconds. If you both change the same one, both changes are kept.",
            "Deleting mail for good asks first.",
        ],
        [Billing, Mail, Planner, Files, Clients, Settings, Assistants, Phone]),
        new("2026-12-23-fixes",
        [
            "Writing a mail with three or more files attached, they fold to one line, so the mail gets the room. Click the line to see them all or take one off, and again to fold them away.",
        ],
        [Mail]),
        new("2026-12-18-companies",
        [
            "Settings, People and companies is now Companies. The people you work for show there only with the personal assistant tools on, and the words suit any business.",
        ],
        []),
        new("2026-12-18-pa-removed",
        [
            "Trips, Family, ClickUp, voice notes into tasks, the welcome card, the assistant's diary set-up, the Demo data section and its showcase tour are gone: they were for running a family's admin and live on in Clerkwell. Ignis is lighter for it. A PC left on demo data opens on its own data again.",
        ],
        []),
        new("2026-12-18-pa-switch",
        [
            "The personal assistant tools switch is now in Settings, Features, still for this PC only. Lists, the Friday reconcile and the month-end (card spends and receipts) are part of it, so with it off they don't run or show, and Claude and ChatGPT aren't offered them.",
            "The Planner's examples suit any business now, not a personal assistant's day.",
        ],
        []),
        new("2026-12-18-fixes", [], [Overview]),
        new("2026-12-17-overview-tab",
        [
            "Overview has a tab of its own, first across the top before Mail, and is first on the side menu and the dock. It has no ribbon under it, so the page has more room, and it is no longer on Planner's ribbon.",
        ],
        []),
        new("2026-12-17-from-assistants",
        [
            "Mail has From Claude and ChatGPT at the top of the folders while anything waits there: the mail they prepared and the drafts they saved, newest first. Click one to open it, or Decline or Delete draft, with Undo. What you confirm or decline here goes from Overview too.",
        ],
        []),
        new("2026-12-17-assistant-drafts",
        [
            "A draft Claude or ChatGPT saved in Drafts opens straight into the editor with one click, on the PC and the phone, with who drafted it said above it. If Claude saves the same mail again while you have it open, yours is left as it is and you're told.",
        ],
        [Mail]),
        new("2026-12-17-walkthrough",
        [
            "Settings, Help and what's new has a demo walkthrough: Ignis shown step by step on a made-up web studio, in a window of its own, waiting for you to click Next on each step. Handy for showing the app to someone without showing your own data.",
        ],
        []),
        new("2026-12-17-all-projects",
        [
            "Projects has All projects: every running project in one table, with its client, status, next milestone, progress, due date, last update, overdue tasks and who's on it. Click a heading to sort, filter by client or status, or group by either. Switch it off in Settings, Features.",
        ],
        []),
        new("2026-12-17-project-people",
        [
            "A project's Overview has People: the client's people on it, each with their role and a Gets updates tick. Someone new is added to Contacts from there too. Roles you save in a template come back as empty slots to fill. Switch it off in Settings, Features.",
        ],
        []),
        new("2026-12-17-features",
        [
            "Settings, Features: switch off what your business doesn't use, the same for everyone in the workspace. Time is the first: off, its page, the timer and the rates are hidden, and nothing is deleted.",
        ],
        []),
        new("2026-12-16-phone-calendar",
        [
            "On the phone, Calendar shows a month, a week or a day with its hours: pick one at the top, and swipe or use the arrows to go back or on. It now goes back a month too.",
        ],
        [Phone]),
        new("2026-12-16-certificates", [], [Mail, Phone]),
        new("2026-12-16-mail", [], [Mail]),
        new("2026-12-14-back",
        [
            "A back arrow before the tabs across the top (in the side menu under Search, or on the dock) takes you back within the page you're on, keeping what you typed. Esc and your mouse's back button do the same.",
            "In Mail, a folder with folders inside it has its own arrow, so each one folds away on its own.",
            "Settings, Claude and ChatGPT shows an assistant's changes in runs, with Put back all to undo a run in one go.",
            "This note: after an update, what's new. Read it again in Settings, Help and what's new.",
            "Any quote or invoice can be deleted in Ignis, ones in Xero too. Xero isn't touched and keeps it, and Ignis doesn't bring it back; Settings, Xero lists them to bring one back.",
            "On a client's People, quotes, invoices, statements and project mail can each go to several people: the contact person in To, the rest in Cc. Tick or untick what each person gets, or use Who gets what.",
        ],
        [Mail]),
    ];

    public static WhatsNewNote Newest => Notes[0];

    /// <summary>
    /// The note to show now, or null. <paramref name="seen"/> is the note last shown on this PC; a PC that never saw
    /// one shows the newest, unless it has nothing in it yet (a fresh install has nothing new to it).
    /// </summary>
    public static WhatsNewNote? ToShow(string? seen, bool freshInstall) =>
        seen == Newest.Id || (seen is null && freshInstall) ? null : Newest;
}
