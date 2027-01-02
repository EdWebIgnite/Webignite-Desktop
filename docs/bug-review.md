# Bug review, section by section

A read through the code for bugs, one section of the app at a time. What has been fixed since says so after its number;
the rest is still open. The text of a fixed one describes the app as it was.
Each finding was found by reading the code and was not reproduced in the running app, unless it says so.
"Plausible" means the code allows it but one link in the chain was not traced.

Sections: Business, Mail, Planner, Computer, Tools and Settings are done. The shell and what runs across pages is
at the end: its "Not read" line says what is left (the spacing lines of the layouts and the icon drawings). A second pass follows it, with every section done,
and after that a third, which so far covers Business, Mail, Planner, Computer, Tools, Settings, the shell and the phone app, so all of it.

## Business

Read: quote and invoice rules, the document editor, numbering, deposits, payments, emailing, the Xero client and its
drafts, sending, voids, credit notes and payments, the payment, document and client watches, the books and the
Books tab, retainers, renewals, recurring costs, the bank statement import and its matching, the Money page, supplier
bills and the bill PDF reader, receipts, cards and shops, Reports, Expected, Studio, the quotes and invoices list,
the spreadsheet import, statements and reminders, and the whole client page.

### Serious

- **B1 (fixed). Removing a payment on the Money page leaves the invoice paid.** `MoneyViewModel.cs` `Delete` removes the money
  entry only. There is no way to take a wrong payment off an invoice made in Ignis.
- **B2 (fixed). Changing the customer on a draft keeps the old customer's email and address.** The editor only swaps the name
  (`DocumentEditorViewModel.Build`). The PDF prints the old address (`DocumentSheets.Addressed`), and the mail's To
  falls back to the old email when the new client has none (`OwnDocumentMail.AddressFor`). Happens on a copy of, or a
  draft from an assistant, Xero or a spreadsheet that carries an address or email.

### Medium

- **B3 (fixed). A payment reversed in Xero is never noticed.** Settled invoices are not checked again
  (`Receivables.NeedsChecking`). For invoices made in Xero the amounts refresh but it still says Paid
  (`XeroDocumentWatch`, `Settled = fresh.Settled ?? current.Settled`). A quote marked accepted never becomes Invoiced.
- **B4 (fixed). Deleting the newest invoice frees its number** when not signed in to the sync server
  (`OwnInvoicing.NextNumber` is the highest still in the list plus one). The delete tip says it isn't used again.
- **B5 (fixed). Renaming a client strands their retainers and credit held.** Both go by name (`Retainer.ClientName`,
  `ClientCredit.Held`); the page only warns about quotes and invoices.
- **B6 (fixed). A deleted client comes back from Xero** if it was made by hand and linked to a Xero contact later.
  `XeroClientWatch` only skips ids of the form `xc-…`.
- **B7 (fixed). Removing a paid bill's expense on the Money page leaves the bill paid.** Same cause as B1.
- **B8 (fixed). A zero-rated client on a VAT registered company gets VAT in Xero.** The tax type sent comes from the company
  alone (`CompanyBilling.XeroTaxType`). Ignis then reports a mismatch. Not Webignite itself.
- **B9 (fixed). Books count VAT as income for a VAT registered company.** `Postings.Income` posts the invoice total. Not
  Webignite itself.
- **B10 (fixed). Reports and the income projection ignore the company picked.** The Month tab follows it
  (`ReportsViewModel.Refresh`, `MoneyViewModel.UpdateIncome`). Only with more than one company.

- **B27 (fixed). Personal spends on a card are booked as business expenses.** A spend marked Personal goes to account 6900
  in the books (`ChartOfAccounts.ForExpenseCategory`) and counts in the Money page's and Reports' expenses, though the
  personal sheet treats it as money to be paid back.

### Low

- **B28 (fixed).** A bank line is matched to an invoice, and ticked as sure, when the invoice number appears anywhere in its
  words (`BankMatching.Suggest`). With numbers of different lengths, "INV123" in the line also matches INV-12.
  Plausible; padded numbers like INV-0012 are safe.
- **B29 (fixed).** The books have no opening balances: the bank account in the balance sheet is only the money in and out
  since Ignis was first used.
- **B30 (fixed).** Refunds on a card statement are left out when it is brought in (`Cards.FromStatement` takes money out
  only), so a card's spending and budgets read too high.
- **B31 (fixed).** Adding a receipt to an expense saves the copy of the expense the row was showing
  (`MoneyViewModel.AddReceipt`), which undoes a change made to it meanwhile.
- **B32 (fixed).** Unlinking a person on the client page takes them off as contact person and as who gets invoices, with no
  Undo.
- **B11 (fixed).** Two companies without number prefixes can issue the same number; the clash warning shows when all
  companies are listed together. Plausible.
- **B12 (fixed).** Creating a draft in Xero saves the whole record at each step (`XeroDraftsFor` passes `Documents.Put`), so a
  change made in those seconds is lost.
- **B13 (fixed).** Bank CSV rows that can't be read are skipped silently (`BankStatements.ReadCsv`): amounts in brackets, a
  trailing minus, unlisted date formats.
- **B14 (fixed).** Unticked "Maybe" bank lines are marked seen and never offered again (`MoneyViewModel.AddBankLines`).
- **B15 (fixed).** An invoice reopened after sync keeps its old paid date (`OwnInvoicing.Settle`).
- **B16 (fixed).** Monthly renewals on the 29th to 31st drift to the 28th for good (`RenewalRules.Renewed`).
- **B17 (fixed).** Correcting a renewal's date after its invoice was drafted makes a second draft (`InvoiceKey` holds the
  date).
- **B18 (fixed).** Renewed has no Undo: the date moves on and an expense is added.
- **B19 (fixed).** "Invoiced this year" counts a deposit twice on the client page and in Studio (`ClientMoney`, `StudioMap`).
  Studio also uses a rolling 12 months and includes Xero drafts.
- **B20 (fixed).** Studio shows "Work under way" for as long as an old quote was never answered, expired or not.
- **B21 (fixed).** "Tax year so far" on Reports includes entries dated in the future.
- **B22 (fixed).** A statement can list an invoice twice: one taken over from Xero that Xero still has as approved, with Xero
  switched back on (`Statementing.DraftAsync`). Plausible.
- **B23 (fixed).** The spreadsheet import keeps a Total that differs from the lines, with no tax or discount to explain it
  (`DocumentImport.Build`).
- **B24 (fixed).** The retainer editor saves the copy it opened, so a pause made meanwhile is undone.
- **B25 (fixed).** Renewal expenses and new bank lines carry no company, so they show under every company.
- **B33 (fixed) (Medium, found while reading the layouts). On Recurring, the "Domains and hosting" tab shows a line of
  code text instead of a page.** Clicking it puts the words "Webignite.Desktop.ViewModels.DomainsViewModel" on
  screen: the part behind the tab has no layout mapped to it any more (`RetainersView` shows `Renewals`, and
  `App.axaml` maps no layout to `DomainsViewModel`). Its old layout, `DomainsView.axaml`, is still in the project
  but nothing shows it, and it asks for an icon (`Icon.Domains`) that no longer exists. This tab is the only place
  for domains, hosting and certificates: the Planner's Renewals page leaves website renewals out
  (`RenewalsViewModel.Planner` keeps only what is not a website's) and has no client or "client pays" boxes. So
  renewals a client pays for can't be seen, added or changed on screen, while the background still makes their
  tasks and drafts their invoices, and Claude can still add them. Confirmed with a scratch test that opens the tab
  and reads what is drawn; the rest by reading.
- **B34 (fixed).** On Cards, a budget that is over its limit keeps a normal bar: the bar is marked `over`, but no style
  gives that mark a colour. The line of figures under it does turn to the problem colour.
- **B35 (fixed).** Small wording on Business pages: a project's own rate box says "Own rate, R" whatever currency is
  picked (`ClientDetailView.axaml`), and Cards gives "Capital on Tap", a British card, as its example twice.

### Needs a test against Xero

- **B26 (fixed).** A draft Xero turned down is sent again under the same idempotency key (`<id>-document`) with a changed
  body.
  Now: what is sent is part of the key, so a corrected draft is a new write. Not tried against a real Xero yet.

### Checked and fine

Client logins are encrypted, not synced and not shown to assistants. Voiding from the list asks first. A removed
monthly cost does not come back. Retainer drafts are keyed so two PCs make one. The books balance for deposits,
credits, voids and lapsed discounts. The accountant's CSV escapes commas and quotes. Xero token refresh is serialised
and a failed refresh is caught. A Xero contact is only used when the name matches.

## Mail

Read: the mail service (IMAP and SMTP), connection security, sending with Undo, send later, drafts, the composer,
replies and forwards, outgoing rules, HTML cleaning and link opening, the background mail check, the new-mail
watch, mail rules and the rules page, snooze, conversations, delete, move and archive with Undo, opening a mail,
the reader and attachments, search, triage groups, the Focus view, unanswered-mail nudges, money mail sorting,
thread summaries, meeting requests, folders, categories, mailbox setup, contacts (rules, service, page, import and
export, notes), the address book, who quotes, invoices and statements are addressed to, and the assistant mail,
folder and attachment tools.

Not read here: putting a mailbox on a phone (`MailboxTransfer`, `MyMailboxes`), left for the phone section.

### Medium

- **M1 (fixed). The mailbox password can go out unencrypted.** Connections use `SecureSocketOptions.Auto`
  (`MailService.cs`), which on ports 143 and 587 uses STARTTLS only when the server offers it. A server that doesn't
  offer it, or a network that strips the offer, gets the sign-in in clear text. Nothing insists on encryption.
- **M2 (fixed). Conversations join on subject alone.** `MailThreads.Group` puts any mail whose subject starts with Re: or
  Fwd: with other mail of the same subject in that mailbox, whoever it is from and however far apart. "Re: Invoice"
  from two clients becomes one conversation. Deleting or archiving the row takes both, and opening it marks every
  unread mail in it as read (`MailViewModel.ShowInThread`).
- **M3 (fixed). Delete in Trash removes mail for good with no question and no Undo** (`MailService.DeleteAsync`,
  `MailViewModel.DeleteMail`). The Delete and Backspace keys do it straight away.
- **M4 (fixed). A mail set to send later tells the recipient an assistant drafted it.** The draft is sent as stored
  (`MailCheck.SendScheduled`), and a draft from Claude or ChatGPT saved in the editor carries
  `X-Webignite-Drafted-By` and `X-Webignite-Edited` headers. A mail sent straight away does not carry them.

- **M15 (fixed). Undo after deleting a contact doesn't put their roles back.** Deleting a person takes them off their client
  as contact person and as who gets quotes, invoices and statements (`ContactService.Forget`). Undo saves the person
  again (`Restore`) but the client no longer points at them, so invoices go to whatever address is left.

- **M18 (fixed). Attachments sent inline don't show.** The reader lists `message.Attachments` (`MailReader.Attachments`),
  which leaves out parts marked inline. Apple Mail and phones often send PDFs and pictures that way, so a proof of
  payment can arrive with no attachment to open.
- **M19 (fixed). Money sorting can move a client's mail out of the inbox.** `MoneyMail.Spot` goes by words in the subject
  ("invoice", "statement", "payment received") and does not look at whether the sender is a client. A client's
  "Question about my invoice" with no number of ours in it goes to Supplier invoices, unread.
- **M20 (fixed). Search only finds mail already on this PC**, and only by subject, people and the first line
  (`LocalStore.SearchMail`). That is the newest 300 of Inbox, Sent and Drafts, plus folders that were opened and
  older mail that was loaded. Nothing is asked of the server. The client page's mail, keep in touch and the nudges
  have the same limit.
  Now: Search has a link that asks the mail servers. The client page and Contacts ask them for the rest of the mail with
  someone, and keep in touch and the nudges ask before they say anybody is due or hasn't answered.

### Low

- **M21 (fixed).** A nudge for "no reply" shows when the reply was deleted (Trash is skipped) or sits in a folder this PC
  hasn't read (`MailWaiting.Find`).
- **M22 (fixed).** Taking an email address off the person who gets invoices, or changing it, leaves the old address on the
  client (`ContactRules.Mirror`, `WithFirst`), where it is still the fallback for invoices and is still mailed from
  the client page.
- **M23 (fixed).** Run now on the rules page moves up to 5 000 mails in the open folder with no preview and no Undo
  (`MailRulesPart.RunRulesNow`).
- **M24 (fixed).** Removing a folder from the page doesn't check for rules that move mail into it (the assistant tool
  does). Renaming one updates this PC's rules, but not the other PC's rules, snoozed mail's way back or the money
  folders' names.
- **M25 (fixed).** Groups and categories are kept as keywords on the mail server. A server that doesn't keep keywords
  drops them at the next check, and Sort into groups then sorts the same mail again. Plausible.
- **M26 (fixed).** A brief from a conversation summary is addressed to the first contact whose name starts with the
  person's name (`ThreadSummaryCard.DraftBrief`).
- **M27 (fixed).** The new-mail watch keeps a mailbox's old server settings until Ignis restarts (`MailWatch.Keep`).
- **M16 (fixed).** Contact and bank files are read as UTF-8 only, so a CSV saved by Excel or Outlook in the Windows code page
  comes in with accented names garbled (`ContactsViewModel.ImportAsync`, `MoneyViewModel.StartBankAsync`).
- **M17 (fixed).** Changing a mailbox's address keeps its id, so rules, snoozed mail and cached folders of the old mailbox
  stay attached to the new one until each folder is read again (`MailSetupViewModel.Build`).
- **M5 (fixed).** Snooze and send later are kept per PC (`mail-snooze`, `mail-send-later` are not shared settings). Mail
  snoozed on one PC stays in the Snoozed folder until that PC is open again, and Ignis hides that folder, so on the
  other PC the mail can't be seen at all. Send later says so; snooze does not.
- **M6 (fixed).** A snoozed mail whose folder was renamed or removed can never come back: the move fails at every check and
  is only written to the log (`MailCheck.WakeSnoozed`).
- **M7 (fixed).** A mail moved back into the inbox long after it arrived (more than 500 arrivals ago) has the rules run on
  it again, so it can jump straight back out (`MailRules.Arrived`, `NotRunOn`).
- **M8 (fixed).** A sender rule matches part of an address: a rule for `ann@x.co.za` also takes `joann@x.co.za`.
- **M9 (fixed).** "Not sent: the connection dropped while sending, so it may or may not have gone" starts by saying it
  wasn't sent (`ComposeViewModel.Deliver` catches `MailMayHaveGoneException` with the others). A quote or invoice
  mail that did go is then not marked emailed.
- **M10 (fixed).** A mail waiting out the Undo seconds is held in memory only; a crash in that time loses it.
- **M11 (fixed).** A reply saved to Drafts and opened again has its quoted mail as plain text, and sending it no longer
  marks the original answered.
- **M12 (fixed).** Every reply and forward carries an `X-Webignite-Quote` header to the recipient. Harmless, but it is the
  app's own bookkeeping.
- **M13 (fixed).** Servers that keep sent mail themselves (Outlook.com, Microsoft 365) get a second copy in Sent, as Ignis
  always adds one. Plausible; depends on the provider.
- **M14 (fixed).** A mail that can't be parsed throws something other than `MailException` in the reader, so it shows as an
  unexpected error rather than a line on the mail. Plausible.

### Checked and fine

Assistants have no way to send mail: they search, read, draft, file and save attachments. Attachments an assistant
saves go only under allowed folders, with links refused and programs and scripts turned away. Certificates are
checked on every connection. A send that may have gone is never sent again by itself. Remote pictures are blocked
twice, in the HTML and when a picture is loaded. The reader warns when replies go to another address. The phone's
mail viewer has JavaScript off.

## Planner

Read: repeating tasks, the project service (tasks, headings, comments, messages, templates, moves, deletes and
Undo), how changes are stamped and merged between PCs, task dependencies, the two-person tick, the Planner inbox,
to-dos and automatic to-dos, reading a due date from typed words, moving to-dos and tasks, time tracking, the timer
and invoicing from time, reminders, calendar events, the Google Calendar link, invites in mail, Find a time, free
time, time zones, diary checks and the proposals that move meetings, the Planner's Renewals, Briefs, and every place
the Projects page changes, deletes or undoes something.

Read line by line after that: the whole Projects page (list, board, matrix, timeline, calendar, overview, people,
fields, messages, files, template gallery, the task pane and its feed) with its code-behind, My pages and its
widgets (also Overview's widgets), the week view, the Calendar page, the diary, the two-week view, Plan my day, Lists,
the tasks drawer, the New task panel, the Planner inbox, and the rules behind them (timeline, matrix, custom fields,
typed tasks, day plan, person lists, meeting briefs, the built-in templates, the copies of tasks and calendar a phone
gets).

Not read here: the Morning, Friday and month-end cards, which are left for the section on what runs across pages.

### Medium

- **P1 (fixed). Chase and "finish the draft" to-dos stay open after the work is done.** They are ticked off only when a
  reminder mail goes or Xero says paid (`LocalStore.TickOffChasing` callers). Recording a payment on an invoice made
  in Ignis, the bank import, a void, accepting a quote, or finishing or deleting the draft leaves "Chase overdue
  INV-0012" on the list.
- **P2 (fixed). Undo of a deleted comment or project message doesn't survive sync.** Deleting sets the deleted mark without
  moving the changed time, and Undo clears the mark with the old changed time (`ProjectService.DeleteComment`,
  `RestoreComment`, `DeleteMessage`, `RestoreMessage`). Once the delete has reached the sync server, the merge
  deletes it again (`RecordMerge.Deleted`). Tasks, headings and projects are put back properly.
- **P3 (fixed). Google entries that run over several days show on the first day only.** An event has one date
  (`GoogleEvents.Read`). A week of leave shows on day one, Find a time offers the other days as free, and a
  proposal that moves such a meeting sends it back to Google as a one-day entry (`GoogleEvents.Patch`).
- **P4 (fixed). A forgotten timer keeps up to 16 hours without asking.** Stopping a timer left running overnight or over a
  weekend saves 16 hours on the day it started (`TimeRules.Stop`), ready to be invoiced.
- **P5 (fixed). Invites in mail are only half handled.** A cancellation is offered as an invite to add, a repeating invite
  adds its first date only, the organiser gets no accept or decline, and the entry is kept in Ignis on this PC only,
  not in Google (`MeetingInvites.FromCalendar`, `MailReaderViewModel.AddMeeting`).
  Now: Cancelled, moved and repeating invites are handled, Accept, Maybe and Decline open the answer to the organiser,
  and the entry goes into Google when its diary is read from there.

- **P15 (fixed). Small, Medium and Large on a widget's size menu do nothing.** The menu calls `MyPagesViewModel.ResizeTo`,
  which only acts while a drag is under way (`BeginArranging` sets the page it works from, and the menu never calls
  it). Dragging a corner still sizes a widget. My pages and Overview's widgets both.
- **P17 (fixed). Notes changed in the Tasks drawer are lost on a task whose description has formatting.** The drawer saves
  the plain notes only (`DrawerTaskEditor.Save`); the task pane shows the formatted copy, which is left as it was
  (`RichNotes.Read` prefers it). The drawer then shows one text and the task another.

### Low

- **P6 (fixed).** Undo after moving a task to another project brings it back loose at the bottom: its heading, its parent
  task and what it waited on are not put back (`TaskMoving.ToProject`, `ProjectService.MoveTask`).
- **P7 (fixed).** Find a time skips a whole day for any all-day entry, a birthday or "Renews: domain" included, ignores
  entries added on the Calendar page (they have no diary), and knows no public holidays (`FindTime.Find`).
- **P8 (fixed).** Find a time lists the times in the mail in the PC's time zone but matches the reply against the diaries'
  zone, so "Thursday at 10" picks nothing, or the wrong one, when the two differ (`FindTime.Picked`).
- **P9 (fixed).** Book this without Google connected puts the meeting in the diary and says so, but no invitation goes,
  though the mail said one would (`GoogleDiaries.AddAsync`).
- **P10 (fixed).** The Planner inbox looks back to the day it was first used and keeps 3 000 read marks. Past that, old
  items turn unread again and Mark all read can't clear them (`InboxRules.Keep`, `InboxService.Items`).
- **P11 (fixed).** Entries added on the Calendar page, to-dos and time stay on the PC they were made on. This is the
  documented design, but nothing on those pages says so.
- **P12 (fixed).** A meeting at a time the clocks skip (the hour lost when they go forward) throws when shown in the other
  time zone (`Diaries.InMyTime`). Plausible.
- **P13 (fixed).** Taking back a booking whose Google entry was already deleted there fails and leaves it in Ignis until
  the next read (`GoogleDiaries.RemoveAsync`).
- **P14 (fixed).** A person who didn't make a shared project and unticks Shared loses it from their own PC at the next
  sync, while its maker keeps it (`SyncService`, "taken back"). Plausible; nothing was traced on what the page says.
  Traced since: it stays on both PCs, each a copy of their own that no longer syncs, and the page said nothing of it.
  Now it says so, with Undo.

- **P16 (fixed).** Time started from a task goes under the client only. The projects on the Time page are the client's own
  list, with their rates (`TimeRates`), and Planner projects aren't linked to them, so the project is named in the
  timer's note but a per-project rate is never used for it (`ProjectsViewModel.StartTimer`).
- **P18 (fixed).** A due date changed anywhere but the task pane (the list's Due cell, the timeline, the project's calendar,
  the right-click Due menu, the Tasks drawer, a My tasks widget) leaves a monthly "by weekday" repeat on its old
  weekday, so the label and the next date follow the old pattern (`TaskRow.OnDueChanged`, `ProjectTimeline.Shift`,
  `TaskMenus.Due`). Clearing the date from the list's cell also leaves the task's time on it.
- **P19 (fixed).** In the task pane, emptying the title while the description is also being edited drops the description
  edit when the pane closes (`TaskDetail.SaveTyped` stops at the empty title).
- **P20 (fixed).** Editing a comment that can't be saved (too long, or deleted meanwhile on the other PC) clears what was
  typed and says nothing (`TaskDetail.PostComment`).
- **P21 (fixed).** A comment or project message written by the partner's Claude or ChatGPT counts as mine, so I can edit or
  delete it (`LoadFeed`, `ProjectMessagesPart.ListMessages`: any assistant author).
- **P22 (fixed).** A task added while the list is filtered by who it's for or by company disappears at once: only the
  priority and tag filters are put on the new task (`AddTask`, `AddOnDay`).
- **P23 (fixed).** Save as template replaces a template of the same name without asking and with no Undo
  (`ProjectsViewModel.SaveAsTemplate`).
- **P24 (fixed).** Deleting a task or project leaves its attached files in the data folder for good; nothing clears them
  once Undo has passed.
- **P25 (fixed).** Quick add drops what a to-do can't hold without saying so. With no project named, "Call Sam at 3pm
  @Jaco !high" becomes my own to-do titled "Call Sam at 15:00": the time is words in the title, not the to-do's
  time, so there is no reminder, and the person and priority are dropped (`TypedTasks.Add`,
  `TaskTyping.TitleWithoutProject`).
- **P26 (fixed).** Write on a Client or client Mail widget puts a client with two addresses in To as one address, which
  isn't valid. The client page splits them (`ClientBody.Write`, `MailBody.Write` against `Recipients.Parse`).
- **P27 (fixed).** Monday's agenda draft (Lists) is addressed to the first contact whose name starts with the person's name,
  so "Sam" also matches "Samantha Jones" (`BriefDrafts.Open`). The update to one person matches the name properly.
- **P28 (fixed).** Half-typed lines are dropped without warning: a line being written in the diary when the page turns, a
  day's add line in the week view when it refreshes, and a new task or an edit in the Tasks drawer when a click
  lands outside it.
- **P29 (fixed).** Board cards can't be dragged to another column while the List is grouped by due date, assignee or
  priority, though the Board itself is never grouped. A note says dragging is off, but not why it applies there.
- **P30 (fixed).** Undo of "No date" on a to-do in the Tasks drawer puts the day back but not its time
  (`TasksDrawerPart.SetDue`).
- **P31 (fixed).** A to-do added or ticked on a diary page doesn't tell My day or the Tasks drawer, and the tick has no
  Undo, unlike everywhere else (`DiaryPageViewModel.AddTodo`, `Tick`). Plausible.
- **P32 (fixed).** A renewal on a diary page can't be opened: the code to open it is there, but renewals aren't on the list
  of things that open (`AgendaLinks.HasLink`).
- **P33 (fixed).** An entry added at 23:00 or later on the Calendar page or in the diary ends an hour on, past midnight,
  which is stored as an end before its start (`CalendarViewModel.AddEvent`, `DiaryPageViewModel.AddAt`). Plausible
  effect on Find a time.
- **P34 (fixed).** A project's links are checked when typed, not when opened: the stored address is handed to Windows as it
  is (`LinkRow.Open`, `AppServices.OpenInBrowser`). It only matters if a bad one arrives by sync from the other
  PC. Hardening.
- **P35 (fixed).** The Planner's Renewals page is written for a household, and everyone gets it. Its heading reads "What
  expires or renews for Sam, Alex, the family and the companies: MOT, insurance, passports...", with the two demo
  names typed into the page; the empty state says "Add the car's MOT"; the examples are "the Volvo" and "Direct
  Line"; the kinds to pick are MOT, TV licence, passport and the like (`RenewalsView.axaml`,
  `RenewalRules.PlannerKinds`). It is not behind the personal assistant switch, and Family went to Clerkwell.
  Search (Ctrl+K) describes the page the same way.

### Checked and fine

Repeating tasks keep their day of the month and skip ahead when ticked late. Circles in what waits on what are
refused, and one made by two PCs at once is broken the same way on both. Every task and project field is merged on
its own, so two PCs changing different things both keep theirs. A meeting read from Google can't be moved or
deleted on the Calendar page. Time billed on a draft invoice is free again when the draft is deleted. Meeting
links only open known https meeting hosts, and links in mail and notes only http, https and mailto. Rows and cards drag into
place only while the list is in its own order. A file attached to a task that is a program is shown in its folder,
never started. Pictures, folder watchers, timers and event hooks on the Projects page, My pages and their widgets
are let go when the page closes. Removing a widget, a page, a field, a person or a template laid on a project can
each be undone. A page with something half typed in the diary or a task pane isn't refreshed under the person.
Numbers typed into a custom field are read the PC's way first, so 1.5 stays 1.5.

## Computer

Read line by line: the Files page (lists, tabs, the second pane, search, tags, favourites, quick look, bulk rename,
folder sizes, cut, copy, paste, drag and drop, delete, rename, Undo), the file operations and the copy queue behind
it, the file picker, Windows' icons, menus and the Recycle Bin calls, the picture viewer and its edits, Notes (rules,
service, page, quick note), the PDF tools (arranging, fill in and sign, split, smaller, pictures) and the PDF
library wrapper, Mark-up with screenshots, blur and screen recording, Compare, Duplicate files, the calculator, the
password and passphrase makers, text snippets, the screen ruler and text from the screen.

Not read: the page layouts (XAML), and the windows that the global shortcuts open, which belong with the shell.

### Serious

- **C1 (fixed). Delete in Files can delete for good while saying "in the Recycle Bin".** Delete (the key or the menu) asks
  nothing and sends the files to Windows' Recycle Bin with every Windows question switched off
  (`FileOps.Recycle`, `UIOption.OnlyErrorDialogs`). On a place with no Recycle Bin (a network share or NAS, most USB
  sticks, a file too big for the bin) Windows then deletes for good without asking, and Ignis still says "is in the
  Recycle Bin". Files' Undo doesn't cover deletes. The same call is behind Duplicate files, the picture viewer's
  delete, Undo of a copy and the PDF tools' Save. Needs a test on a USB stick or a network folder.
- **C2 (fixed). Searching Notes stops working once any note has an emoji in it.** The search folds each note's text one
  character at a time, and half an emoji can't be folded, so it throws (`NoteRules.Fold`). Confirmed by running the
  search rule on a note with a cake emoji: it throws on any search word. On the page the list is emptied first and
  the page's "busy listing" mark is then left on, so picking a notebook or a note does nothing until the page is
  opened again (`NotesViewModel.ShowRows`; that part by reading).

### Medium

- **C3 (fixed). Filled-in words and signatures on a PDF can land on the wrong page.** They are kept by page number
  (`PdfViewModel.stamps`). Taking out a page before them doesn't move the numbers, so a signature on page 3 is
  saved onto what was page 4 (`Remove`). Dragging pages into a new order drops them all without saying so
  (`MovePicked`), and Take out and Split leave them out of the new PDFs.
- **C4 (fixed). Turn, flip, crop and resize rewrite the photo.** The file is saved again at 92% and loses its camera details
  (date taken, place, colour profile) (`PictureTools.SaveInPlace`). In the viewer one key does it (R, F), with Undo
  putting the old file back while the note shows. In Files, Undo of Turn only turns it back, saving it a second
  time; the original is gone. On a GIF the viewer writes a PNG under the .gif name and the animation is lost.
- **C5 (fixed). A queued move deletes what it never copied.** Folders, and files over 50 MB, are copied by the queue and the
  originals deleted afterwards (`CopyJob.Work`). The list of what to copy is made at the start; anything saved into
  the folder while the copy runs is deleted with it, uncopied. Plausible.

### Low

- **C6 (fixed).** Copies made by the queue lose Windows' "from the internet" mark, the read-only and hidden flags and the
  created date, where Explorer keeps them. A queued job that fails leaves half a copy behind, and nothing warns
  that a copy is still running when the app closes (the file it was busy with is left cut short). Last part
  plausible.
- **C7 (fixed).** Empty Deleted and Delete for good in Notes act on one click, with no question and no Undo. Removing a
  text snippet is the same.
- **C8 (fixed).** The passphrase maker is generous: its default (three words, a number, a symbol) is about 32 bits and is
  called "Fair: fine for most website logins", and 45 bits is "Strong". The password maker beside it calls anything
  under 60 bits "Weak" (`Passphrases.Strength` against `Passwords.Strength`).
- **C9 (fixed).** Bulk rename with numbering treats whatever follows the last full stop as the file's ending, so a folder
  called "2024.03 Shoot" becomes "New 01.03 Shoot" (`BulkRename.Plan`).
- **C10 (fixed).** A name being typed in Files is dropped when the folder changes under it (a download landing), because
  the list is made again (`reloadSoon`, `Lay`). Plausible.
- **C11 (fixed).** An Undo in Files that fails is thrown away, so it can't be tried again (`FilesViewModel.Undo`). A bulk
  rename that fails and can't be rolled back leaves files named "x.ab12cd34.renaming" and still says nothing was
  renamed (`FileOps.RenameMany`). Plausible.
- **C12 (fixed).** Zip leaves out empty folders, and a zip that fails part way stays in the folder, broken
  (`QuickActionRunner.Zip`).
- **C13 (fixed).** The viewer keeps a full copy of every picture it edits in Windows' temporary folder, for Undo, and never
  clears them (`PictureViewModel.EditInPlace`).
- **C14 (fixed).** Closing a recording that hasn't been saved, or starting another, deletes it without asking
  (`RecordingViewModel.Dispose`). The Mark-up page doesn't free its picture when it is let go
  (`MarkupViewModel.Dispose`).
- **C15 (fixed).** Blur, "for passwords and details", is a mosaic of 8 to 28 pixel squares (`Markup.Pixelate`). On a small
  picture the squares are small against the letters, and a mosaic over a password can sometimes be worked back.
  A solid block would be safe. Hardening.
- **C16 (fixed).** Save in the PDF tools sends the old file to the Recycle Bin and then writes the new one. If the write
  fails, the only copy is in the bin, or nowhere on a drive without one (`PdfViewModel.Save`).
- **C17 (fixed).** Words typed onto a PDF are placed as if the page starts at its bottom left corner with nothing cropped,
  so on a PDF with a crop box they land off the spot clicked. They are set in a standard font that has only
  Western European letters (`PdfEdit.Stamp`). Plausible.
- **C18 (fixed).** The global shortcuts are Ctrl+Alt+S, R, N, C, M, T and X by default. Ctrl+Alt is AltGr, so on a keyboard
  set to US-International those keys no longer type ß, ®, ñ, ©, µ and þ in any program while Ignis runs
  (`GlobalShortcuts`, `RegisterHotKey`). Plausible.
  Now: with AltGr held the letter is typed and the shortcut doesn't run (`AltGr`). Not tried on a real keyboard yet.
- **C19 (fixed).** Open in Terminal fails on a drive's own folder (C:\) and on a folder with a semicolon in its name, which
  Windows Terminal reads as the start of another command (`FilesViewModel.OpenTerminal`). Hardening.
- **C20 (fixed).** Folders are listed, and files deleted, on the screen's thread, so a slow network folder or a big delete
  freezes the window until it is done (`FilesViewModel.Load`, `Delete`).
- **C21 (fixed).** Renaming a client's or project's folder from the offer in Ignis leaves its files' tags on the old
  paths; they only come back when that tag's list is opened (`FolderOffers.Move`). Plausible.
- **C22 (fixed).** An error on the recording thread that isn't one of the kinds it expects would close the app, as nothing
  catches it there (`ScreenRecorder.Run`). Plausible.
- **C23 (fixed).** Small things in the picture viewer and Mark-up: the right-click menu shows "D0" and "D1" as the keys
  for Fit and Actual size where the keys are 0 and 1; the More menu repeats Turn left, which is already under Edit;
  and Record the screen's tip says "with your microphone" when that is a setting that may be off
  (`PictureWindow.axaml`, `MarkupView.axaml`).

### Checked and fine

Copy and move never write over a file: a second one gets "(2)". A folder can't be copied or moved into itself. A
stopped move takes its copies away and leaves the originals. Small copies, moves, renames and new folders can be
undone. Files copied in another program win over what was copied in Ignis. Duplicate files never removes every copy
of something, skips links and junctions, and compares the whole file before calling two the same. The compare
works out the shortest set of changes and gives up cleanly on files too different or too big. The picture viewer
asks before deleting and keeps the old file for Undo. Passwords and passphrases come from the secure random
generator, and a copied password is kept out of Windows' clipboard history and cleared after a while. The file
picker asks before saving over a file. A picture edited in place is written to a temporary file first, so a failed
save never leaves half a picture. Folder watchers, searches, size counts, thumbnails and icons are stopped or freed when a tab or the page
closes. The calls into Windows' text reader match its interfaces, by reading; not run here.

## Tools

Read line by line: Site check (domain report, certificate, registration, speed test, the uptime watch and its
alerts), the site crawler and its robots, link and page rules, the HTML reader, DNS records (lookups, "has it
spread", SPF, DKIM and DMARC), Is a domain free, the built-in browser's wrapper, Page to PDF or picture, Browser and
phone preview, Web helpers, QR code, Smaller pictures, Logos and brand sheet, Social images and Colours.

Not read: the page layouts (XAML).

### Medium

- **T1 (fixed). Site check calls every site down when the PC's own internet is off.** A visit that fails for any reason
  counts as the site not answering (`SiteChecker.PingAsync`), and nothing checks that the PC is online first
  (`UptimeWatch.RunAsync`). After two rounds offline, on a train or with the router down, every watched site gets
  an "is down" alert and a flashing taskbar, the misses are counted against each client's "% up" for 30 days
  (`Uptime.Record`), and "back up, it was down for 3 hours" follows for each when the internet returns.
- **T2 (fixed). Crawling with JavaScript runs as whoever is signed in in the Ignis browser.** The crawler's hidden browser
  uses the same profile, cookies and saved logins as the Browser tool (`AppServices.NewPageReader` and `NewBrowser`
  both point at the "browser" folder). Every page is then read as the signed-in person sees it, with admin bars and
  edit links, and links only a signed-in person has (log out, clear cache, and whatever a plugin puts there) are
  opened like any other. The report also describes that view, not what visitors get. Plausible.

### Low

- **T3 (fixed).** The uptime watch asks only for https and calls any answer under 500 "up", so a 404, a "forbidden" or a
  host's parked page all count as up, and a site that only has http is always down (`PingAsync`).
  Now: a missing home page is down, one that turns the check away is up with a note, and http is tried when https
  fails. A host's parked page still counts as up, as nothing tells it apart for sure.
- **T4 (fixed).** When Google can't finish a speed test it can send no score; that is shown as 0, "Slow", and kept in the
  site's history, so the next real test reads "Up from 0" (`SpeedReport.Parse`). Plausible.
- **T5 (fixed).** A registry answer that isn't what the domain check expects leaves it on "Looking it up…", as only
  connection errors are caught (`SiteCheckViewModel.CheckDomain`). A browser error part way through a JavaScript
  crawl ends the whole crawl with a general note and no results (`CrawlerViewModel.Start`). Plausible.
- **T6 (fixed).** The phone QR code turns 082 555 0142 into +27 82 555 0142 for everyone (`QrText.Phone`), against the
  rule not to pin a country.
- **T7 (fixed).** Social images and favicons are written straight into the folder picked: files of the same names from an
  earlier run are replaced without a word (`SocialImages.Save`, `LogoMaker.WriteFavicons`).
- **T8 (fixed).** Clear palette empties the saved palette on one click, with no Undo (`ColoursToolViewModel.ClearPalette`).
- **T9 (fixed).** Smaller CSS and JavaScript, and the JSON tidier, work the whole text out again four or five times for
  every key typed, on the screen's thread, so typing lags after a big paste (`WebHelpersToolViewModel`).
- **T10 (fixed).** Two tips point at the wrong thing: Site check says "The Website images tool under Tools makes them
  smaller", and the tool is called Smaller pictures; the Colours tool says "Ctrl+Alt+C does the same from any
  program", though that shortcut can be changed or turned off in Settings (`SiteCheckView.axaml`,
  `ColourView.axaml`).

### Checked and fine

The crawler keeps to the one site, obeys robots.txt and nofollow, reads at most 3 MB of a page and 2 000 pages,
asks a link properly before calling it broken, and doesn't call a page broken for turning a robot away. Its
spreadsheet guards against cells that would run as formulas. Only http and https addresses are ever opened or
followed. A site is called down only after two misses in a row, and a bad certificate is read and reported, with
nothing private sent over that connection. DNS answers that are cut short or point round in a circle are refused
rather than trusted. The SPF builder counts lookups and warns past ten; the DMARC and DKIM checks read as the
standards say. The built-in browser starts only when a tool that needs it opens and is closed with it, and a page
in it has no way to call into the app. Wi-Fi QR codes escape the characters the format reserves. Colour, contrast
and CMYK sums are right for the cases worked by hand.

## Settings

Read line by line: the Settings page and all its parts (your organisation and members, companies and their billing,
mail checking and spelling, email wording and mail branding, quotes and invoices with VAT, numbers and fields,
shops, diaries and Google, files and file tags, notes, screenshots and shortcuts, reminders and sweeps, features,
look and feel with the dock, colours, Xero, Claude and ChatGPT, account and sync, backups, help), where settings are
kept and which are shared between PCs, the key that locks the data, Windows Credential Manager, making, locking and
restoring a backup, the log, and the rules behind the page (colours, shortcuts, VAT, the Xero switch, the folders
assistants may use, Claude Desktop's settings file, the pictures "Open with" entry, the Windows spell checker).

Not read: the page layout (XAML) beyond the Backups wording and the dock rows. The programs some buttons start are
read with the shell: the sweeps, Friday reconcile and month-end runs behind "Run now", the ChatGPT tunnel, putting
back what an assistant changed, the setup guide and the sync server's side of the account.

### Serious

- **S1 (fixed). A backup leaves out the receipts, card statements and files on tasks, though the page says "everything".**
  The backup file holds the database, its key and a date, and nothing else (`Backups.Seal`). Receipts for expenses
  and supplier bills (`ReceiptFiles`, the "receipts" folder), kept card statements (`CardStatementKeeping`), files
  attached to project tasks (`ProjectService.Attach`) and the month-end packs are ordinary files beside
  the database and are never copied. Settings says "an encrypted copy of everything" and restore says it "replaces
  everything". After a dead disk, a restore brings back every expense with the name of a slip that no longer
  exists. Confirmed by reading what goes into the file; a restore onto an empty PC was not run.

### Medium

- **S2 (fixed). Typing in Settings that isn't saved yet is dropped without a word.** Going to another page and coming
  back, or pressing F5, reads the saved settings into the boxes again (`MainViewModel.OnCurrentChanged` and
  `RefreshPage` call `SettingsViewModel.Refresh`, which runs `LoadShared`). That wipes half-written email wording
  (ten boxes), mail branding and a logo just picked, VAT details, due days, next numbers and the Xero client ID.
  Closing the app does the same, as these boxes are not part of what is saved on the way out.
- **S3 (fixed). A big backup can be made but not restored.** Restore unlocks the whole backup into memory before writing
  anything (`Backups.Stage`, a `MemoryStream`), which stops at about 2 GB and needs free memory of twice the
  backup's size or so on the way there. Mail bodies and chat files live in the database, so it grows for years.
  Making the backup has no such limit, as it is streamed. Running out of memory is also not one of the errors the
  Restore button expects, so it would show a general error. Needs a test with a large database.
- **S4 (fixed). Disconnect Xero on one PC cuts the other PC off too.** The Xero settings are shared between PCs and carry
  the organisation picked. Disconnect clears it (`SettingsViewModel.Disconnect`), the next sync takes that to the
  other PC, and there Ignis stops reaching Xero ("Not connected") although that PC is still signed in
  (`AppServices.XeroApiFor` needs the organisation). It comes right when either PC connects again. The likely
  moment is retiring a laptop: disconnecting it breaks the PC that stays.

### Low

- **S5 (fixed).** A company's own VAT can be switched on with no VAT number and no start date, and the number isn't checked
  (`CompanyBillingEdit`), where the main VAT setting refuses all three. Its invoices then charge VAT with no VAT
  number on them.
- **S6 (fixed).** Removing a file tag takes it off every file that had it at once, with no question and no Undo
  (`SettingsFileTagsViewModel.RemoveFileTag`). Removing a mail sorting group has no Undo either. The price list,
  people, companies, colours and shops beside them all offer Undo.
- **S7 (fixed).** Look and feel, Beside the dock lists the Timer with Left, Right and Off, but Left and Right do nothing:
  the timer is kept off the bar by rule (`DockBar.IsTucked`), so the row jumps back to Off.
- **S8 (fixed).** A change of currency reaches the other PC's settings with the next sync, but amounts there keep showing
  in the old currency until Ignis is restarted (`Money.Currency` is set at start-up and when saved on this PC only).
- **S9 (fixed).** Settings is built once and kept until Ignis closes, and some parts are read only then: the notebooks
  offered for quick notes, the companies under Email wording's branding, the people and companies rows, the senders
  money sorting has learned. Something added elsewhere later shows in Settings only after a restart. It is also
  never read again after a sync, so saving the email wording on one PC writes all five templates as that PC last
  saw them, over wording changed on the other PC meanwhile. Plausible.
- **S10 (fixed).** Changing the backup password leaves the older backups locked with the old one, and nothing says so; the
  note reads as if one password opens them all. "Back up now" also counts towards the 14 kept, so backing up by
  hand many times in a day pushes the older days out (`BackupRules.ToRemove`).
- **S11 (fixed).** Each backup first makes a full copy of the database in Windows' temp folder (`Backups.Snapshot`), so it
  needs that much free space on the system drive every day, and a copy is left behind if Ignis is closed or
  crashes part way. The records in it stay locked.
  Now: a copy left behind is cleared within a day, and a full drive is said in plain words. The copy itself is still
  needed, so a backup still wants that much free space.
- **S12 (fixed).** "Send test" under mail branding saves the branding first, for both PCs, without saying
  (`SendBrandTest` calls `SaveBrand`). A terms link that isn't a web address (a mailto, say) passes the check in
  Settings and is then left out of the mails.
- **S13 (fixed).** Google: clicking Connect a second time while the first sign-in is waiting fails on the callback address
  being in use, which isn't one of the errors caught there, and it frees the button while the first is still
  waiting (`SettingsGoogleViewModel.Connect`). Plausible.
- **S14 (fixed).** Claude and ChatGPT shows the last 40 changes, grouped into runs. A run cut off at 40 offers "Put back
  all" for only the part shown (`SettingsAssistantChangesViewModel.LoadAssistantChanges`). Plausible.
- **S15 (fixed).** Your organisation shows every member other than you under your partner's name, so a third person would
  appear as the partner a second time (`ShowMembers`). Plausible: whether a workspace can hold more than two is
  checked with the sync server.
- **S16 (fixed).** The recording shortcut can't be turned off. The screenshot, colour picker, snippets, screen text,
  ruler and quick note shortcuts each have Turn off; the recording row has none, and no key clears it
  (`SettingsView.axaml`, `SettingsView.ShortcutKeys`). The Shortcuts section says the ones that work from any
  program "can be changed or turned off".
- **S17 (fixed).** British words in what should be South African: the banking details hint asks for a "sort code" (branch
  code here), the receipt matching tips say "to the penny", and Shops gives Pret A Manger in London and pret.co.uk
  as its examples. The mail sorting groups still list Family, and the colours page a "family diary", though the
  family tools went to Clerkwell.
  Now: South African words and shops, and no family diary on the colours page. The Family sorting group stays for
  who has the personal assistant tools on, as mail is already sorted into it.

### Checked and fine

Every record in the database is locked with a key that Windows keeps for this user only, and tied to its own id, so
one record can't be swapped for another. If the key is missing while data exists, Ignis stops and says so and
doesn't make a new key over it. A backup is locked from the password with slow key stretching, in pieces that each
prove their place and which is the last, so a cut or altered file is refused; the unlocked copy never touches the
disk; a restore proves the key opens the data before anything is replaced, keeps the current data aside, and is
only swapped in at the next start; half a backup is never left behind. The backup password, the Google secret and
the ChatGPT key are in Windows Credential Manager, not in settings. The sync server's address must be https. The
Xero and Google sign-ins use a one-time code check and ignore a callback that isn't theirs. Assistants can't be
given a whole drive, the whole user folder or Ignis's own data folder, and programs and scripts are refused by
kind. Claude Desktop's settings file is copied before it is changed and left alone if it can't be read. A global
shortcut needs Ctrl, Alt or Win unless it is a function key or Print Screen, and two tools can't have the same one.
Switching Xero off asks first and says how many documents it takes over. The main VAT setting checks the date, the
rate and the SARS number. Personal assistant tools stay per PC and features are shared, as designed.

### To carry into the shell section

- Restoring an older backup while signed in to sync: whether the next sync brings the newer records straight back,
  and whether things deleted since the backup come back on the other PC.
- "Run now" for the month-end in Settings: whether it can mail the accountant without a question.
- A number-pad digit pressed in a shortcut box is saved as the top-row digit: whether the shortcut then fires.
- Both PCs taking over the same Xero documents when Xero is switched off on one of them.

## The shell and what runs across pages

Read line by line: start-up and the one-copy rule, crash and error handling, the background jobs, the app's
services, the main window (pages, tabs, split view, pop-out windows, menus, dock, ribbon, reminders, notifications,
closing), global shortcuts and the windows they open (screenshot, recording, colour picker, ruler, text from
screen, quick note, snippets), updates, the sweep, the morning sweep, the Friday reconcile and the month-end, inbox
sorting, finding and keeping receipts, waiting for a reply, keep in touch, reminders and statements for invoices,
the background mail check, the queue for work done without signal, Google diaries, the ChatGPT tunnel, Windows
notifications and the taskbar pin; sync on the PC (what goes, how records are merged, files, chat, the phone's
copies), the account client and its keys, and the whole sync server; what Claude and ChatGPT can do through the
connector for mail, attachments, folders, rules, quotes and invoices, clients, contacts, notes, the calendar, time,
renewals, projects, tasks and to-dos, the day, triage and proposal tools, and how their changes are put back;
the wording of every connector tool; Overview, its approvals, figures, cards, diary, briefs and Needs you list,
quick search and its ranking, the chat window, its service, rules and stickers; the areas' tile pages; the demo
data and the walkthrough; the code for looks, motion and palettes; the shared menus; the rest of the phone app; on the phone, signing in from a PC, the mailbox QR code, its services, the
background mail check and the mail viewer.

On the phone the screens were read too: the shell and its lock, the mail list, the reader, writing and sending,
settings, signing in by QR code, adding a mailbox, and the calendar, My day, client, task and billing screens, with
the Android wrapper's key, secret store, background worker, viewer and links.

The page layouts (XAML): every layout in the desktop app (139 files) and the phone app (26) was checked by rule:
every palette has the same colour names, every style, colour and icon name a layout or the code asks for exists,
every part a layout shows has a layout of its own mapped to it, no button is without something behind it, no em
dashes, no typed money or date formats. Read by eye: the main window, Overview, the chat window, the dock, the
top bar, the menu overlay, the tasks drawer, the areas' tile pages, the walkthrough overlay, notifications,
what's new, the shortcut list, approvals and the small windows in full; and on every page of Settings, Mail,
Business, Planner, Computer, Tools and the phone, every label, button, menu item, tip, hint and what each is tied
to. The style sheets were read in full: the controls, flyout, motion, table, tab, side menu, dock pop-up and
colour button sheets, Airy's eight sheets, the calendar chips, the text sizes, all ten palettes and the phone's
palette and style sheet. Every palette's pairs of writing and background were measured for how well they read.
What was not read line by line: the spacing and sizing lines inside the page layouts, and the icon drawings
themselves (174 of them, checked only for being whole and not repeated by mistake).

### Medium

- **X1 (fixed). When the data can't be unlocked, Ignis says to restore a backup and then closes, and restore is only
  inside Ignis.** A missing or unreadable key stops start-up with a message box and the app ends
  (`LocalStore.OpenDefault` from `App.OnFrameworkInitializationCompleted`, `Program.ReportCrash`). The message says
  "Restore your latest backup", but Restore a backup is in Settings, which can't be reached. The way out, moving
  the data folder aside by hand so Ignis starts empty, is not said anywhere. A key Windows can no longer open
  (after a reset Windows password, or data copied from another PC) shows Windows' own wording instead.
- **X2 (fixed). Restart to update, and Windows shutting down or restarting, skip the saving a normal close does.** The
  update button hands straight over to the updater, which ends the app (`UpdateViewModel.Restart`); only the
  ChatGPT tunnel and the connector are stopped first. A Windows shutdown, restart or sign-out is let through at
  once (`MainWindow.OnClosing` saves open work only for a normal close). In both cases a quote, client or note
  being edited loses what wasn't saved yet, and a mail still in its Undo wait or on its way is dropped. Windows
  Update restarting the PC overnight with Ignis open is the likely case. The mail part is plausible.
- **X3 (fixed). Some open work is not saved or asked about when Ignis closes, even normally.** Closing saves Money,
  quotes and invoices, notes, projects, My pages, Overview, the calendar, contacts and clients
  (`MainViewModel.KeepOpenWork`). It does not look at PDF tools with unsaved changes, a marked-up screenshot, a
  recurring invoice or renewal being typed, or Settings (S2), and a copy or move still running in Files is cut off
  part way (the open point in C6). A new screenshot also replaces the one open in Mark-up, marks, numbered notes
  and all, without a question (`MarkupViewModel.Show`).
- **X4 (fixed). Moving a Google meeting from Ignis mails every guest, and nothing says so.** Fix on the morning card, and
  saying yes to a meeting move Claude or ChatGPT proposed, change the meeting in Google with "tell all guests"
  switched on (`GoogleCalendarSession.PatchEventAsync`, `sendUpdates=all`). The button's tip only says where the
  meeting goes. Undo moves it back and mails them a second time.

- **X14 (fixed). Two PCs changing the same client, contact, spend, bill, recurring invoice or draft quote: the later save
  replaces the earlier one whole.** Project work is merged field by field, but these are taken as "the newer copy
  wins" (`SyncService.TakeInShared`, `SharedMerge`); on a quote or invoice only payments, credit notes, the sent
  and chased marks and attachments are kept from both. They also travel only with the full sync every 15 minutes
  (`SyncTiming.FullEvery`): the "send within seconds" is wired to project changes alone (`AppServices.SendSoon`).
  So one person adding a phone number to a client while the other fixes the address in the same quarter hour
  loses one of the two, and nothing says so. A PC whose clock runs ahead always wins.
- **X15 (fixed). A reply from the sync server that gets lost signs the PC or phone out.** Every 15 minutes each device
  swaps its kept sign-in for a new one. The server treats an old one coming back as stolen and ends the session
  (`AccountService.Refresh`, `ServerStore.RotateSession`), and the app then forgets its sign-in and the workspace
  key (`AccountClient.EnsureAccess`). If the server makes the swap but its answer never arrives (the connection
  drops, the PC sleeps, a time-out), the next try is exactly that case. Sync stops until someone signs in again
  with the password. Plausible; there is no allowance for a repeat of the last swap.
- **X16 (fixed). Nothing stops a third person joining, and the app only knows two.** The server lets the owner invite
  again and again (`ServerStore.AddAccount` has no limit), while the PCs share one record of "owner and member"
  (`TeamRecord`, `SyncService.TakeOnTeam`). A third person would take on the same identity as the second: their
  tasks, comments, chat and status would be one person's. It also explains S15. Plausible.
- **X17 (fixed). Claude or ChatGPT can change where a client's invoices go, without the yes that client details need.**
  A client's own details only wait as suggestions (`AssistantBusiness.UpdateClient`), and a prepared invoice keeps
  the address saved on the client. But `update_contact` changes a person's email at once, and when that person is
  the one the client's invoices go to, the client's mail follows (`AssistantBusiness.UpdateContact`). It is noted
  on the client and listed under what the assistant changed, with no Put back. "We have a new accounts address"
  in a mail is the classic invoice fraud, and this is the one place an assistant could act on it.

- **X31 (fixed). Three assistant tools read mailboxes that are not shared with assistants.** `search_mail` and `read_mail`
  keep to the mailboxes ticked "assistants may read" (`AssistantMail.Visible`). But `triage` lists the sender,
  subject and date of unanswered mail from the inbox of every mailbox (`AssistantPa.Inbox` goes through all of
  them), `morning_sweep` hands over who and what the sent mail gone quiet was about from every mailbox, and
  `draft_reply` takes any mailbox's id and answers with that mail's sender and subject. The words of the mails stay
  out of reach, but the headings of a private mailbox do not. These tools are offered whether or not the personal
  assistant tools are on. Confirmed by reading.
- **X34 (fixed). Quick search (Ctrl+K) finds nothing while any recent mail has a preview cut through an emoji.** A mail's
  preview is cut at 140 characters (`MailText.Preview`), which can leave half an emoji at the end. Search folds
  every candidate's text as a whole (`QuickSearch.Fold`), and that fails on half an emoji, for the whole search,
  not just that mail. Once the newest 1 500 mails are read in, every key typed fails the same way and the list
  stays empty (`QuickSearchViewModel.Refresh` has no guard). The failure is confirmed with a scratch test: one mail
  whose preview ends in half an emoji makes `QuickSearch.Find` throw. The empty list on screen is by reading. It
  is the same family as C2.
- **X28 (fixed). On the phone, a mail being sent exists only in memory until it has gone.** Send closes the screen, waits
  five seconds for Undo and then sends, all inside the open app (`PhoneShell.SendAfterUndo`,
  `ComposeViewModel.TrySend`). Nothing is put in Drafts first and no background job carries it. Swiping Ignis
  away, or Android closing it, in those seconds or while a slow send with attachments is under way loses the
  mail with no draft and no notice, after "Sending…" was shown. Plausible; needs a test on a phone.

### Low

- **X5 (fixed).** Reminders are worked out from a list read every five minutes, or when a project task changes. Nothing
  tells it that a to-do or a diary entry changed (`MainViewModel.RemindersChanged` is never called), so a to-do
  ticked off, or a meeting deleted or moved, in the last five minutes can still remind, and one just added can be
  up to five minutes late.
- **X6 (fixed).** Putting a new receipt on a spend that already has one deletes the old file (`ReceiptFiles.Keep`). Undo
  then points the spend back at a file that is gone (`ReceiptKeeping.Keep`).
- **X7 (fixed).** A backup that has never once worked is not flagged outside Settings: Overview only says "overdue"
  counting from the last good one (`BackupRules.Overdue`). A database error while copying, such as a full disk, is
  also not kept as "the last backup failed" (`AppServices.TryBackUpAsync`), so it shows two days later as overdue.
- **X8 (fixed).** PDFs opened from mail or from a quote are written to Windows' temp folder and never taken away
  (`Navigator.Pdf`): plain copies of client documents outside the locked database.
- **X9 (fixed).** A global shortcut set with a number-pad digit is saved as the top-row digit, so pressing the same keys
  again does nothing (`SettingsView.Pressed`, `GlobalHotkey.VirtualKey`).
- **X10 (fixed).** Ticking a project task off from the Today list or from a reminder card offers Undo twice: once from
  the change itself and once from the list (`TodayList.Clear`, `MainViewModel.TickOff`). Plausible.
- **X11 (fixed).** A mail Claude or ChatGPT proposed "to" a name goes to the first contact whose name starts with it
  (`AssistantProposals.OpenAsync`), as in P27. It opens as a draft, so it can be caught.
- **X12 (fixed).** The once-a-minute round runs its jobs one after another on the screen's thread, and only the sweeps
  are guarded: an error from one of the others (reading the Xero sign-in, the Google diaries) skips the rest of
  that minute's round, the hourly backup look included (`BackgroundJobs.Tick`). The sweep's look every five
  minutes also reads every document and task there (`SweepWatch.Run`), which can stutter with a lot of data.
  Plausible.
- **X13 (fixed).** Settings, Claude and ChatGPT doesn't show a change an assistant makes while that page is open: the
  page counts as holding work, so the refresh skips it until you go away and come back
  (`MainViewModel.ShowAssistantChanges`).

- **X18 (fixed).** `update_event` from an assistant changes a Google meeting on this PC only; the next read from Google
  puts it back and the guests never hear (`AssistantBusiness.UpdateEvent`). The app itself refuses the same move.
  Plausible.
- **X19 (fixed).** An assistant asking for a task to go to "no one" changes nothing and gets no error
  (`AssistantPlanner.UpdateTask`).
- **X20 (fixed).** A to-do's notes replaced by an assistant are kept in the log but can't be put back or even seen: the
  entry has no Put back and the list shows only "Changed the notes on..." (`AssistantTasks.Update`).
- **X21 (by design).** An assistant can make a mail rule that moves a sender's mail out of the inbox and marks it read, and
  can change or remove rules the person made, without a yes first; each is listed with Put back
  (`AssistantTools.CreateRule`, `UpdateRule`). It can also tick a project as shared, which sends it to the other PC
  (`AssistantPlanner.UpdateProject`). By design, noted for the risk.
  Now: Assistants still can, as the person asked for it: the rule is listed in Mail, Rules and in what assistants changed, with
  Put back.
- **X22 (fixed).** What the connector tells an assistant names Eddie and Webignite for whoever uses it, so on the
  partner's PC "me" is said to be Eddie (`Instructions.Text`, and "eddie" in `AssistantPlanner.Assignee`). The
  same goes for the description of nearly every tool ("for Eddie to check and send", "Eddie's price list"), and
  the example mailbox given to the assistant is eddie@webignite.co.za (`MailTools`, `DocumentTools`, `TaskTools`,
  `PlannerTools`, `PaTools`, `BusinessTools`).
- **X23 (fixed).** The list of what assistants changed, and a few settings (mail rules), are read and written back whole
  by two programs, Ignis and the connector. A change by each at the same moment loses one, such as a Put back
  mark (`AssistantLog.Add`, `MarkPutBack`). Plausible.
- **X24 (fixed).** A file the partner sends in chat opens with one click whatever it is, programs and scripts included,
  and its id is used as a folder name without being checked (`ChatViewModel.Open`, `LocalCopy`).
- **X25 (partly fixed).** The QR code that puts a mailbox on a phone holds the mailbox password, locked only by the 8-letter code
  shown beside it. Its ten minutes are checked by the app alone, so a photo or screenshot of that screen opens
  the password for good (`MailboxTransfer`, `QrLock`). On the phone, "pictures blocked" rests on the mail cleaner
  alone: the viewer itself is not told to keep off the network (`AndroidMailViewer`).
  Now: Pictures from outside no longer load by themselves on the phone. The code stays as it is: the QR code is shown for
  a short while on the person's own screen, and the 8-letter code is given apart from it.
- **X26 (fixed).** Once a phone is paired, the person's own to-dos and the tasks of projects they haven't shared go to
  the sync server under the shared key (`SyncService.OutgoingMyWork`). The other PC doesn't show them but could
  read them. The calendar and mailboxes are locked a second time; the tasks are not.
- **X27 (fixed).** When the workspace's 500 MB on the server is full, every push is refused, so all sync stops for both
  PCs, not only files (`Server SyncService.Push`). Search describes Renewals as "MOT, insurance, passports,
  licences", which is British wording (`QuickSearchViewModel.Places`). Overview reads thousands of mail lines on
  the screen's thread each time it refreshes, to work out who to keep in touch with (`KeepInTouch.Find`).

- **X29 (fixed).** On the phone, tapping the place of a calendar entry does nothing: it makes a map link
  (`EventViewModel.OpenMap`), and the phone's link opener lets only web, mail and phone links through
  (`AndroidPhone.OpenLink`).
- **X30 (fixed).** On the phone the background look for mail can run with its own copy of the services while the app
  opens with another. Each has its own secret store over the same file, read and written back whole, so two
  saves at once can lose one, a renewed sign-in included, which then ends as X15 (`MailCheckWorker.LookAsync`,
  `AndroidSecretStore`). Plausible.

- **X32 (fixed).** Chat goes by both PCs' clocks. Reading or sending marks everything "read up to" the newest message's
  time, so on a PC whose clock runs a few minutes ahead, the partner's replies stamped inside that gap never count
  as unread and are never announced (`ChatService.MarkRead`, `NewlyArrived`). Plausible.
- **X33 (fixed).** Dismissing "Nothing in from a client for 9 days" on Overview hides every later line of that kind for
  the same client for over a year: lines that aren't problems stay dismissed, and this one is keyed by the client
  alone (`SummaryLine.Key`, `MorningSummary.IsDismissed`).

- **X35 (by design).** While you are at the PC, chat syncs every five seconds all day (`ChatTiming.Lively`,
  `BackgroundJobs.ChatTick`): about 11 000 calls to the server per PC in a working day, each sending your status.
  Fine on fibre; worth knowing on a phone hotspot.
  Now: Five seconds is what makes the chat feel live, and only while someone is at the PC; each look is one small request.

- **X36 (fixed).** On Overview, the Quotes waiting figure's "Open the page" opens Invoices, not Quotes
  (`OverviewViewModel.OpenFigurePage` sends both the owed and the quotes figure to `Page.Invoices`).
- **X37 (fixed).** The walkthrough is a second, full copy of Ignis beside the one running. It asks Windows for the same
  global shortcuts, which the real copy already holds, so a note saying "Another program already uses ..." can come
  up for each one over the walkthrough (`MainWindow.WireShortcuts`, `GlobalHotkey.Set`). It also looks for an
  update at start, and its Restart to update would stop the real copy's assistant connector and ChatGPT tunnel
  (`MainViewModel` sets `Updates.BeforeRestart` with no check for the walkthrough). The notes are by reading; the
  update part is plausible.
- **X38 (fixed).** The walkthrough's web studio demo keeps a leftover from the older demo: a Find a time offer for a
  "Sales playbook call" with Megan Doyle at Harbour Lane Coffee, who is not in the studio's data (`DemoLoader.Load`
  sets `FindTimeOffers`; `LoadStudio` clears the other leftovers but not this one). The demo's receipt and bill
  files also say GBP.

- **X39 (fixed).** The demo banner's "Back to my own data" leads nowhere. Only the walkthrough runs on demo data now, and
  the link asks Settings for a "demo" section that was taken out, so Settings opens on its first section
  (`MainViewModel.OpenDemoSettings`, `SettingsViewModel.Open`).
- **X40 (fixed).** Overview's MONEY OWED card shows only what is past its due date. With R 50 000 owed and nothing late it
  reads R 0.00, "Nothing past its due date." (`BusinessCards.MoneyOwed`). The figure is right for "overdue"; the
  heading says something else.
- **X41 (fixed).** Chat shows the newest 500 messages and has no way to go further back; older ones stay in the data but
  can't be reached (`LocalStore.ListChatMessages`, `ChatService.Messages`).
- **X42 (fixed).** The line under the version always says "Data stays on this PC", also when the PC is signed in to sync
  and sends its shared records, locked, to the server, or a phone holds a copy (`MainWindow.axaml`,
  `MenuBarView.axaml`).
- **X43 (fixed).** Six texts are sized by a typed number, so the Airy style does not size them up with the rest: "Ignis"
  and the Planner back title in the side menu (`MainWindow.axaml`), the address boxes and the speed score on Site
  check and Site crawler, and the sum on Web helpers. And the Quick note window's hint says "to-do" where its
  button says "Task".

- **X44 (fixed).** In the side menu, the "Update to ...: restart" button can't be read in five colour sets: Graphite,
  Midnight, Warm and Dusk (dark) and Asana (light). The button is given the menu's "selected" colour as its
  background but keeps a primary button's ink, so it is dark on dark, or white on light grey: 1.2 to 1.4 to 1,
  where 4.5 to 1 is the usual floor (`MainWindow.axaml`, `Button.primary` in `Styles/Controls.axaml`). It reads
  only while the pointer is on it. Measured from the palette values; the other menus' update button is fine.
- **X45 (fixed).** Other pairs that read poorly, measured the same way. Asana dark: the accent as words, 3.1 to 1.
  Webignite soft: problem words 3.8, and the accent as an outline or mark 2.1 (focus rings, the picked day, where
  a drag will land, the Files accent, the document icon). Webignite dark: the same outlines, 2.7. Webignite light:
  the Important flag on white, 2.3. On the phone in the light look: links 3.6 to 3.9, and "Archive" on its swipe
  colour 3.9.
- **X46 (fixed).** Small things in the style sheets. Motion (the ease and lift) reaches only the main window and pages
  popped out of it: the chat, mail-writing, tool and picture windows never get it, and a popped-out page keeps the
  setting it opened with (`MainWindow.axaml.cs`, `MainWindow.PopOut.cs`). The Ctrl+K box's drop-in is tied to the
  box being made, not shown, so it likely never plays (`Styles/Motion.axaml`). Airy sets every label to 13, which
  likely also overrides the small-capitals labels meant to be 11.5 (`Looks/Airy/Controls.axaml`). Webignite soft's
  glass tint for flyouts is still Webignite dark's value. The `tag` style is used nowhere.

### Checked and fine

One copy runs per Windows user, and a second start hands over to it. An error on the screen's thread is logged and
shown and the app carries on; a dropped task's failure is logged, and shown when the person started it. Pages are
let go after ten minutes unused unless they hold work; tabs, split view and pop-out windows never close a page
with work in it. A normal close waits for open work to be saved and for a mail to go, and says so once if it can't.
The frozen screen pictures behind the screenshot, colour picker, ruler and text tools are freed. The month-end and
the Friday reconcile only make drafts and files, never send, and both stay off unless the personal assistant tools
are on; the morning sweep is a general feature and its automatic steps (sorting, receipts) each have an Undo. A
quote or invoice that waited for signal is never mailed twice if its mail may have gone. Reading Google follows
every page of results. The ChatGPT tunnel download is checked against its published checksum, its key is kept in
Credential Manager, and its output is kept with the key taken out.

Sync is locked end to end: every record is sealed on the PC with the workspace key and tied to its kind and id, the
server only stores and numbers them, and the key itself reaches the server only wrapped by a key made from the
password, the recovery key or an invite's secret half. Passwords are stretched 600 000 times before anything
leaves the PC, an unknown email gets a made-up salt so the server doesn't show who has an account, wrong tries
lock for a quarter of an hour, a two-factor code can't be used twice, and an invite needs both its halves. A
record deleted on one PC stays deleted on the other. A phone is signed in with a one-time token that lasts ten
minutes, never the password, and only pulls. File names arriving in sync, mail and chat are cleaned before they
become paths.

Assistants reach only the mailboxes ticked for them, save drafts and never send, can't move mail to Trash or
Junk, can't delete a folder with mail in it, can't read site logins, can't save or attach programs, scripts or
macro files, can't follow a link out of an allowed folder, can't reach Ignis's own data or a backup, can't change
a quote or invoice once it is final, and can't point a prepared invoice at another address than the one saved on
the client. Text they replace is kept for Put back (except to-do notes, X20). On the phone the mail viewer has
scripts and file access off, and a tapped link opens only if it is a web, mail or phone link.

## Second pass

The same sections read again from the top, after the first list was fixed. This pass looks at the fixes themselves, at
steps that cross several files (quote, invoice, payment, void), and at what was added since. Numbers carry on from the
first list. "Shown" means a small test showed it happening; the rest were found by reading. Nothing here is fixed yet
unless it says so.

### Business, second pass

Read: everything the first pass read, line by line, plus Studio's and the chart's drawing code, the Business fixes from
the first pass, and the settings for VAT and companies. "With companies" means it only matters once more than one
company, or one company besides the settings, is set up.

#### Medium

- **B36 (fixed). A long description is cut off on the PDF.** A line is drawn in one piece and only moved to a new page, never
  split (`DocumentPdfMaker.Lines`). One taller than a page runs over the footer and off the paper, and page one is left
  empty. Shown with 80 short lines: 58 to 80 were missing. A long web address with no spaces prints over the quantity and price.
- **B37 (fixed). Deleting a quote after billing a deposit makes the final invoice ask for the full price.** The deposits are
  found through the quote (`WithDeposits`), and nothing warns when it goes. Shown: R 500 deposit, R 1 000 still asked.
- **B38 (fixed). Every reminder for an invoice made in Ignis says "is now [Days Overdue] overdue".** `Chasing.DraftOwnAsync` never
  fills in the days; the route through Xero does. The mail warns above it, but it has to be typed each time. Shown.
- **B39 (fixed). An invoice that waited for signal goes out with "[Online Invoice Link]" in the text** when no PayFast merchant ID
  is set. It is sent by itself, so nobody sees the warning the mail window would give (`SignalQueue.Send`). Shown for the text.
- **B40 (fixed). A draft from a spreadsheet can't be finished.** The editor drops its currency and totals and doesn't work them out
  again, as the document counts as imported (`DocumentEditorViewModel.Build`, `DocumentDefaults.Complete`). It shows
  R 0.00 with two problems nobody can fix, and typing anything saves it that way. The assistants' change does the same. Shown.
- **B41 (fixed). Editing a draft throws its terms away.** `Build` doesn't carry `Terms`, which is printed on the PDF and sent to Xero.
  Happens on a copy of, or a draft from Xero or an assistant, that has terms. Shown.
- **B42 (fixed). Searching an invoice by the digits of its number finds nothing.** "0042" and "INV 0042" are read as an amount
  (`DocumentFilter.AsAmount`); only "INV-0042" works. Shown.
- **B43 (fixed). The Time page forgets the project whenever it refreshes.** The client stays, the project goes back to "No project"
  (`TimeViewModel.OnClientChoiceChanged`), so the next time added goes on no project, at the client's rate rather than
  the project's. Shown.
- **B44 (fixed). Pointing at the right edge of the Expected chart gives an error.** At exactly the last pixel it asks for a month
  past the end (`IncomeChart.OnPointerMoved`). The sum is wrong at every width tried.
- **B45 (fixed). With companies: drafts Ignis makes by itself belong to no company.** Retainers, renewals and logged time
  (`RetainerSchedule`, `RenewalRules`, `TimeInvoice`) miss the company's VAT, currency and numbers, and vanish from the
  list when that company is picked. It happens even with only one company set up. Shown for retainers.
- **B46 (fixed). With companies: quotes and invoices brought in from Xero never get a company**, so they vanish when one is picked.
  Typed money does the same with "All companies" showing: `AddReceived`, `AddExpense` and `KeepOwnBill` don't fall back to the
  only company as the bank import does.
- **B47 (fixed). With companies: money with no company is counted in every company's books** (`BookExport.For`). Monthly expenses have
  no company at all, so all of them are in each one. Shown.
- **B48 (fixed). With companies: an assistant's copy keeps the old VAT.** A copy of an invoice from before VAT registration has none
  (`DocumentCopies.Copy` isn't given the company). In the editor it is put right.

#### Low

- **B49 (fixed). The daily catch-up is ticked off before it runs.** If one step fails, the rest (renewals, lapsed discounts, taking
  over from Xero) waits until tomorrow or a restart (`AppServices.CatchUpNow`).
- **B50 (fixed). If Ignis closes between numbering a waiting invoice and mailing it**, the invoice is final, was never mailed, and
  nothing says so (`SignalQueue.TryOne`).
- **B51 (fixed). Your VAT number isn't printed when no company is set up**, only when VAT registered: the number in Settings is never
  passed on. The client's VAT number is never printed, though the settings say it is (`DocumentSheets.Addressed`).
- **B52 (fixed). Prices with four decimals.** Leaving the price box rounds to cents, which can move the total of an invoice from
  logged time by a few cents (`LineRowViewModel.Settle`). The PDF shows such a price to cents and the quantity to two
  decimals, and doesn't show an amount taken off a line, so a row may not add up to the eye.
- **B53 (fixed). A final invoice's editor works its totals out again with today's VAT settings.** Only what is shown; the PDF is right.
- **B54 (fixed). Wrong currency in places.** A dollar invoice shows as Rand in some messages, the lines' amounts, the headline
  figures, the client page, Overview, reminders and the assistants' replies, and is added to Rand totals as if it were Rand,
  also in the books and expected income. Bank matching ignores the currency too.
- **B55 (fixed). "Not sent yet" on the quotes page counts drafts in Xero**, but clicking it leaves them out.
- **B56 (fixed). "Accepted in this month" goes by the day it was invoiced**, as invoicing replaces the accepted date.
- **B57 (fixed). An invoice wholly covered by deposits has no PAID stamp.**
- **B58 (fixed). Voiding or deleting the final invoice leaves its quote as Invoiced**, so no deposit can be billed on it again.
- **B59 (fixed). Statements with companies.** A statement covers one company but marks the client as sent for all of them, and
  whether one is due counts all of them.
- **B60 (fixed). Switching Xero off while a draft was half written to Xero** leaves the draft in that state with Xero's buttons hidden,
  so it can't be changed or deleted (`XeroSwitch.CanTakeOver`, `Approvals.CanDeleteHere`).
- **B61 (fixed). Quotes Xero refuses to give are skipped without a word**, also when the reason is a lost sign-in or too many
  requests (`XeroStandings.QuotesAsync`).
- **B62 (fixed). Connecting Xero again always takes the first organisation shared**, even if another was in use (`SettingsViewModel`).
- **B63 (fixed). Undo on a dismissed reminder** in Needs you doesn't bring its to-do back.
- **B64 (fixed). The Money page puts its two date boxes back to today each time it refreshes**, so after a date is picked the entry can
  land on the wrong day. Shown. Its Cards tab isn't refreshed with the rest.
- **B65 (fixed). Starting a new supplier bill keeps what was in the boxes from the last one**, and with companies the list of accounts
  stays the first company's.
- **B66 (fixed). Reports and Money count credit held for a client as income**, and credit paid back as an expense. The form says it
  isn't counted, and the books leave it out.
- **B67 (fixed). Undo saves an older copy back** on the Cards page (moving a spend, removing a card), shops, paying or removing a bill,
  and renewals; pausing a retainer and Renewed do it too. Anything changed in between is lost.
- **B68 (fixed). Replacing a receipt deletes the old file before the new one is written** (`ReceiptFiles`), so a full disk loses both.
- **B69 (fixed). Bringing in a card statement has no Undo.**
- **B70 (fixed). Bank matching.** Two equal lines can both be matched to one invoice or bill, and only the first pays it. An invoice in Xero is
  said to be paid though Xero isn't told. A plain number like 214 matches any "214" in the bank's text, and is ticked as sure.
- **B71 (fixed). Expected income counts a partly credited invoice in full**, and part payments don't count as come in.
- **B72 (fixed). The bill reader takes "Invoice notes" as bill number "tes"** (`BillReader.NumberPattern`).
- **B73 (fixed). Credit on the client page is for all companies together**, and a refund from there goes on no company.
- **B74 (fixed). A retainer that has ended can't be started again.** The end date, set from Xero, isn't shown or cleared.
- **B75 (fixed). After renaming a client, their old quotes and invoices leave their page** and what they owe, and Clients offers the old
  name as a new client. B5 fixed retainers, renewals and credit only.
- **B76 (fixed). Assistants and renewals.** They can't change a contract or warranty that doesn't renew, a new one is always given 12
  months, and days to remind is ignored for household kinds without saying so.
- **B77 (fixed). A phone number starting with + comes back from Ignis's own contacts CSV with an apostrophe in front.** Shown. The import
  also takes the Company column and ignores Client.
- **B78 (fixed). A half-filled renewal in the Planner can be lost** when the page is let go: it doesn't say it holds work.
- **B79 (fixed). A quote dated ahead reads "sent -3 days ago"** on Overview and My pages.
- **B80 (fixed). Removing logged time that is already on an invoice** gives no warning.
- **B81 (fixed). Studio.** Work for a client left off the map, or known by an older name, isn't shown. A draft quote in Xero says it is waiting
  for an answer. While it is open it only updates when a project changes, not when a site goes down.
- **B82 (fixed). The personal spending sheet** breaks onto a new row when a note has a line break. Accents can show wrong in Excel, there
  and in the books' files, as Excel isn't told they are UTF-8.
- **B83 (fixed). Keyboard and wording.** Enter doesn't add a monthly expense or a supplier bill, a month in Reports opens only with the
  mouse, and some headings are in capitals while the ones beside them aren't.
- **B84 (fixed). Spotting money mail checks every invoice number one by one for each mail**, which gets slow with thousands of invoices.
- **B85 (fixed). A void merged with an older copy from the other PC brings its lapsed discount back** (`SharedRecords.Own`), so the books show it as
  owed on a void invoice until the next day's check puts it right.

#### Checked and fine

The fixes from the first pass hold: payments taken off and put back, deleted numbers, changing the customer, reversed payments,
renewal dates, refunds on cards, the opening bank balance, and Xero drafts that change only their own part. Also voiding an
invoice whose discount had lapsed (on one PC), number clashes across companies, Xero's approve, void, payment and credit note
steps, retainer and renewal due dates, who gets which mail, site logins, company and VAT settings, and the editor's guard
against saving over an invoice made final elsewhere.

### Mail, second pass

Read: everything the first pass read, line by line, plus the writing editor, picking and copying text, the drawing of mails
from #518, contacts, meeting briefs, approvals, the mail tools Claude and ChatGPT use, and the Mail fixes from the first pass.

#### Medium

- **M28 (fixed). One click on a mail set for later takes it off the schedule**, when Claude or ChatGPT drafted it. Clicking it in
  Drafts, or Ignis picking it after a delete, opens the editor, which cancels the time. Opened from the assistants' list
  (`MailAssistantsPart.Open`) it does the opposite: the time stays, and the old text goes out while it is being changed.
- **M29 (fixed). Words typed while a draft is saving can be lost.** The editor stays open for typing, but what is there when the
  save ends counts as saved (`ComposeViewModel.SaveDraft`), so closing drops the last words without asking.
- **M30 (fixed). "Send without" sends straight away on a mail set for later.** Pick a time on a mail that mentions an attachment
  and has none, and the question's button runs the normal send (`SendAnyway`).
- **M31 (fixed). Opening an old invite offers to move the meeting back.** Nothing compares which invite is newer, so the first
  one says the meeting changed to the old day, with a button to move it there. Shown.
- **M32 (fixed). Contacts from Outlook and Google come in wrong.** Outlook's "E-mail Display Name" column is taken for a second
  address, which isn't valid, so the person is skipped while the note counts them as added. Google's present file loses
  the company, role and groups, and the word "Mobile" becomes a phone number (`ContactFiles.FromCsv`). Reading shown for both.
- **M33 (fixed). Pictures inside a mail can be the wrong one.** With pictures named image1 and image10, the second shows as the
  first or broken, and names with an encoded @ don't show at all (`MailReader.InlineImages`). Shown.
- **M34 (fixed). A folder of your own called Archive, Sent, Trash, Bin, Drafts or Spam is taken for the mailbox's own**, also inside
  a client's folder, when the server doesn't say which is which (`MailFolders.Guess`). It can't be renamed or removed, and mail may be
  filed there. Ignis lets you make one. Shown for the guess.
- **M35 (fixed). Typing á with AltGr wipes the mail.** On a keyboard set to US International, Windows reports AltGr as Ctrl and Alt
  together, and the editor looks only at Ctrl. AltGr+A picks everything and the á replaces it; AltGr+Z undoes, AltGr+I and U
  turn italic and underline on. Undo brings it back. Notes and task descriptions use the same editor. Shown.
- **M36 (fixed). A numbered list starts at 1 again after an indented point** in the mail as sent. The editor shows 1, 2, 3; the client
  gets 1, 1, 2 (`RichHtml`, `RichText.ToText`). Shown.

#### Low

- **M37 (fixed). Send later and "Nudge me if no reply" together: the nudge is never set.**
- **M38 (fixed). A rule that couldn't move a mail as it arrived isn't tried again.** The mail counts as done before the move
  (`MailCheck.RunRulesOnArrival`).
- **M39 (fixed). Told it worked when it didn't.** "Save as a file" says saved when the mail couldn't be fetched, "Sort into groups" and "Run
  the rules now" count mail the server refused, and Save all says it saved the files over the message about one that failed.
- **M40 (fixed). One mail at a time (Focus).** Archive and Snooze count a mail as done when the server refused, and so does Reply while
  another mail is being written, with no reply opened. It doesn't show that a mail has attachments, or why one didn't open.
- **M41 (fixed). Mail found on the server comes back** in the list after being archived or deleted, or loses its mark, at the next
  refresh while that search is showing.
- **M42 (fixed). Moving mail from Important, a category or a search takes it off that list**, though it still belongs there.
- **M43 (fixed). A new mail from All inboxes goes from the first mailbox added**, not the everyday one, so it can go from accounts@.
- **M44 (fixed). Backspace on the last letter in To turns the person before it back into text.** Shown.
- **M45 (fixed). A meeting's new end time or place isn't offered**, only a new day or start. Changes to a repeating one aren't offered at all.
- **M46 (fixed). Show pictures empties what was typed in the meeting bar.**
- **M47 (fixed). Snoozing a mail that is already in the Snoozed folder leaves it there for good**, as that is where it goes back to. Assistants and
  rules can also move mail into Snoozed, where nothing brings it back.
- **M48 (fixed). Removing a mailbox leaves its watch running until the next mail check**, and its rules, mails set for later and snoozes stay
  in the settings.
- **M49 (fixed). A half-typed first mailbox is emptied** when you go to another page and back.
- **M50 (fixed). A mailbox added while mail is being checked stays empty until the next check**, and it says "Up to date".
- **M51 (fixed). A wrong password is tried again at every check, without end.** Some hosts block the PC for that.
- **M52 (fixed). When a mail couldn't be sent and its mailbox was then removed, the mail is dropped without a word** (`MailsOnTheirWay`).
- **M53 (fixed). An assistant renaming or moving a folder only takes the rules along.** Snoozed mail and the money folders lose their way back;
  Ignis's own rename does all three. Put back of a removed top folder makes it inside the inbox.
- **M54 (fixed). Removing a category leaves the rules that give it.**
- **M55 (fixed). "Add as a client" from a mail doesn't look for a client with that name.**
- **M56 (fixed). Saving an attachment to a folder Windows doesn't allow** gives a general error, not the reason. The signature picture does the same.
- **M57 (fixed). An assistant can save a draft with 25 MB of files, but Ignis sends 18 MB at most.** Pictures put in the text have no limit of
  their own. The lists of risky file types for assistants and for the preview also differ.
- **M58 (fixed). An email address clicked in a mail opens Windows' mail program**, not a new mail in Ignis.
- **M59 (fixed). A mail with its text inside a form shows blank** (`MailHtml.Sanitise`).
- **M60 (fixed). The editor.** A picture, table or line put in over picked words doesn't replace them. Double spaces are lost when a mail is sent
  or a draft opened again. Pictures and lists inside a table are lost when it is read back. Cutting a picture by itself may leave nothing to paste
  (not tested on Windows).
- **M61 (fixed). Waiting for a reply.** A mail of your own with a word like "newsletter" in it is never counted. A question quoted under
  your reply counts as yours when the mail came from a program that doesn't mark quotes with ">". The filter reads the mails while
  the screen waits.
- **M62 (fixed). Sorting groups with an accent in the name** give the server a keyword it may refuse (`Triage.OwnKeyword`). The keyword is
  shown; no server was asked.
- **M63 (fixed). Mark all read only marks mail kept on this PC**, so the count comes back. Marks changed elsewhere are picked up only for the newest 500 of
  a folder.
- **M64 (fixed). A dot in a folder's name is taken as a folder inside a folder** on servers that use a slash, such as a Gmail label "webignite.co.za".
- **M65 (fixed). Moving mail from several folders at once**: when the second fails, the first has moved but isn't told, and has no Undo.
- **M66 (fixed). Folders are not checked for having been renumbered** by the server before marking, moving or deleting. Rare, but it would hit another mail.
- **M67 (fixed). Contacts files leave out birthdays, preferences and the assistant's details.** Notes starting with a dash come back with an apostrophe, like
  the phone numbers in B77.
- **M68 (fixed). A project's mail opened from the project page jumps to All inboxes** at the next refresh, when that project isn't on Mail's list.
- **M69 (fixed). An answer to an invite can put the meeting in twice** when Google took it but Ignis couldn't keep it (`GoogleDiaries.PutInviteAsync`).
- **M70 (fixed). Mailbox settings suggested for Gmail and Outlook addresses are made up** (mail.gmail.com and the like) and don't exist.
- **M71 (fixed). The morning sweep run by hand forgets the first run's Undo** (only with the personal assistant tools on).
- **M72 (fixed). Small ones.** The rules form can't tell two folders with one name apart. "Thanks" on the first line ends a conversation's summary there. The mail's
  subject has a typed font size. Enter in the search box saves an open folder or category form (not tested).

#### Checked and fine

The first pass's Mail fixes hold: encryption, conversations, deleting in Trash, snooze and send later wording, the Undo wait and closing the
app, reply quotes, unreadable mail, Undo on contacts, mailbox changes, rules on mail moved back, server search and nudges. Also sending
and what happens when a send is cut off, replacing drafts, address suggestions, spelling, saved replies and templates, picking and copying
text in a mail, what assistants may and may not do with mail and files, mailbox passwords and putting a mailbox on the phone.

### Planner, second pass

Read: everything the first pass read, line by line, with every layout, plus the diaries, Google Calendar, Find a time, sync, the project
tools Claude and ChatGPT use, and the Planner fixes from the first pass.

#### Medium

- **P36 (fixed). Clicking about in the month can move a meeting.** A click on a meeting is remembered as the start of a drag and never let go
  (`CalendarView.ChipPressed`). Click another day next, and one pixel of movement picks the old meeting up and drops it there. Shown up to the drag starting.
- **P37 (fixed). Some buttons on a project are never seen.** They are drawn only while the mouse is over a board column, but are used elsewhere too:
  the month arrows on Calendar, the + for people, links, notes and fields, the X on a person or link, and "Stop waiting on it". They work if you
  click where they should be (`Button.coltool` in `ProjectsView.axaml`). Shown in the pictures.
- **P38 (fixed). Two PCs adding to the same task lose one of the two.** Files, tags, links, updates and fields each travel as a whole list, so when both
  add one between syncs, only the later list stays (`RecordMerge`). Shown for tags.
- **P39 (fixed). Invites lose their length.** One over several days goes in as its first day only, one past midnight loses its end, and so does one that
  gives a length and no end time (`MeetingInvites.FromCalendar`). Shown.
- **P40 (fixed). Outlook's repeating meetings go in once.** Its "day 4 of every month", "first Friday" and yearly meetings aren't understood, so only the
  first date is added. Google isn't given the rule either, though it would know it (`InviteRepeats.Days`). Shown for the reading.
- **P41 (fixed). Find a time offers times it never looked at, and books over others.** Google is read four weeks ahead, but the search can go
  further, and everything beyond shows as free. "Book this" doesn't look whether the time was taken after it was offered.
- **P42 (fixed). A reply can pick the wrong time.** "3 pm on Tuesday" picks option 3, "2 December is good" picks option 2, and "Thursday doesn't
  work for me" picks Thursday (`FindTime.Picked`). Shown.
- **P43 (fixed). A half-typed task or comment is thrown away.** The new task box on the list or board empties when a sync, an assistant or a tick
  elsewhere redraws the page. A comment or subtask goes when another task is opened, the pane is closed or the app closes.
- **P44 (fixed). Words typed in one project are still there in the next.** A half-written message, update, link, milestone, heading or person stays
  in the box when another project is opened, and is posted there.
- **P45 (fixed). A repeating task that needs two ticks is checked only the first time.** The check stays on when it comes back, so from the second round
  one tick finishes it. The same goes for one unticked and ticked again (`BackToday`, `Checked`).
- **P46 (fixed). An appointment added on Overview in a Google diary stays on this PC.** It isn't put in Google, nobody is invited, and nothing says so
  (`DiaryEditor.Save`).
- **P47 (fixed). Moving a Google meeting puts its old title, place and notes back** if they were changed in Google since the last read, as the whole meeting
  is sent. Undo does the same (`GoogleDiaries.WriteAsync`).

#### Low

- **P48 (fixed). A to-do's time isn't shown** on Calendar, the diary or the two weeks, and dropping one on an hour ignores the hour (`Agenda.Build`).
- **P49 (fixed). Old meetings stay when a diary is unlinked from its Google calendar** or linked to another one, and are never read again.
- **P50 (fixed). Google meetings more than four weeks ahead aren't on Calendar**, and nothing says so. Later dates of a repeating invite stay as first
  added until then, also when moved or cancelled in Google.
- **P51 (fixed). Delete in the task pane does nothing** when the task isn't in the list on screen: under a folded heading, filtered out, behind
  Show more, or waiting for a second tick (`TaskDetail.Delete`).
- **P52 (fixed). Moving a project's task to My tasks drops** its priority, tags, start date, fields, what it waits on and the formatting of its notes,
  without a word (`NewTasks.CannotMoveToMyTasks`).
- **P53 (fixed). The Time page.** The project picked goes back to "No project" whenever the page refreshes, so the next time is saved without it or its rate.
  A note changed while the timer runs is ignored and emptied at Stop.
- **P54 (fixed). Quick typing of tasks.** "4 Dec 2027" is due in 2026 and leaves "2027" in the title. "Meet Sam at 14 Main Road" is due at 14:00 today as "Meet Sam Main Road".
  "Prepare agenda for Friday" leaves "Prepare agenda for". "Thurs" isn't known. Due times don't take 14h00, which Calendar does. Shown.
- **P55 (fixed). When Google is slow to answer**, reading, moving and adding give no reason, and dates already added have no Undo.
- **P56 (fixed). Meetings marked Free in Google** still count as a clash, as nobody invited, and as busy hours.
- **P57 (fixed). A snoozed meeting reminder comes back** even when the meeting was removed or moved.
- **P58 (fixed). Undo missing or wrong.** After dragging a task to another heading it goes back in another place. Nothing to undo for your own to-dos on My day or
  Calendar's "No day yet" (other pages aren't told either), a file taken off a task, a link taken off a project, or a tick in a My pages widget. Send back shows two
  notes. Undo of a removed widget loses its last words and puts the whole page back. Undo of the morning sorting says done when a mailbox couldn't be reached.
- **P59 (fixed). More typing that can be lost.** A reply on Messages when someone likes one, a project's description in the moment before a tick, a field in a
  project's table when you click away, a task being typed in the drawer when a reminder's Open is clicked, and a task's name in a My pages widget at any change.
- **P60 (fixed). The My tasks widget on My pages leaves out your own to-dos**, which the My tasks page shows.
- **P61 (fixed). Tasks and assistants.** "My day", "waiting on" and the two weeks as Claude and ChatGPT read them take in everybody's tasks and finished projects, and leave out
  your own to-dos. A task they make for nobody reminds nobody. They are offered the assistant templates while those tools are off.
- **P62 (fixed). A template drops** the formatting of descriptions, the minutes planned, and the dates and notes of subtasks.
- **P63 (fixed). A task moved from a shared project to one that used to be shared stays on the other PC** (`SyncService.TakenBack`).
- **P64 (fixed). Something synced from a newer Ignis that this one can't read is skipped for good**, also after this PC updates, until it changes again.
- **P65 (fixed). With two Calendars or My days open side by side**, dragging from one to the other moves the item last clicked, not the one dragged.
- **P66 (fixed). All projects stays empty** when it was filtered on a client whose last project is finished: it says "Any client".
- **P67 (fixed). Notes.** Renaming a folder to a name that exists does nothing and says nothing. A deleted note can be read but its words can't be picked or copied. The
  message at the bottom never goes away.
- **P68 (fixed). Small ones.** "Not reaching" on My tasks reads "until  is shared". Clearing a due date from a mail leaves its time. Moving a meeting out of a clash can
  end past midnight, and so can one added at 23:00 on Overview. "Running…" stays in Settings after an error. Alerts on Overview aren't redrawn when they change but
  their number doesn't. Google meetings with guests are saved again at every read. A picture still on its way logs an error at each redraw. Emptying a typed date and Enter does nothing.

#### Checked and fine

The first pass's Planner fixes hold, except the parts named above. Also typing a due time, repeating dates and coming back, the order of tasks and headings, dependencies,
custom fields and their undo, mentions, the inbox, message threads, attachments and syncing them, the timeline, laying a template, Plan my day,
person lists, work and calendar copies for the phone, chase to-dos, public holidays, time zones, free time, reminder times, invite answers, meeting briefs, notes saving and
restoring, time totals and invoices from time, Google sign-in, the Friday, month-end and morning cards, the matrix, sync order and trouble notes, and the quick note box.

### Computer, second pass

Read: everything the first pass read, line by line, with every layout, the calls into Windows and PDFium, the Mac code, and the Computer fixes from the
first pass. What only runs on Windows or a Mac was read, not run.

#### Medium

- **C24 (fixed). A filled-in PDF form looks empty.** What was typed into a form's own boxes isn't drawn in the mail preview, Files or the PDF tools
  (`Pdfium.Draw`). "Make smaller" and "Save as pictures" then leave it out of the copy for good. Shown.
- **C25 (fixed). Words on a PDF page can be lost.** Until Done is clicked, words and a signature put on a page don't count as unsaved, so closing Ignis, or leaving the page
  long enough, drops them without a word (`PdfViewModel.HoldsWork`). Shown.
- **C26 (fixed). Save after Save as writes over the original PDF.** Save the signed copy under a new name, change one more thing, press Save, and it goes into the
  first file, not the copy. Shown.
- **C27 (fixed). Bulk rename mixes up tags.** Renaming "scan 1, 2, 3" to "scan 2, 3, 4" leaves the tag from scan 1 on scan 4, as tags follow one file at a time
  (`ApplyBulkRename`). Undo does the same. Shown.
- **C28 (fixed). Dragging a file a little moves it.** In search results, a tag's list or Recent files, a row dropped back on the list is moved out of its own folder
  into the folder that was open before (`FilesView.DropPlan`). The move was shown, the drag by reading.
- **C29 (fixed). The Save box can save in a folder you can't see.** With Recent files, a tag or search results showing, Save and "Use this folder" take the folder that was open
  before, without saying which. Shown.
- **C30 (fixed). Enter with several files picked in the Open box** opens each in its own program instead of picking them. So does Open on the right-click menu
  (`FilesViewModel.OpenPicked`). Shown.
- **C31 (fixed). Renaming or moving a client's folder in Files breaks its link.** The client still points at the old name, and so do Favourites; project links work the same way. Only the offer
  to rename the folder after a client changes name keeps them right (`FinishRename`, `Bring`). Shown for the client and Favourites.
- **C32 (fixed). A move of several files that fails half way** has no Undo for those that did move, and their tags stay behind. Copies are the same (`FilesViewModel.Bring`). Shown.
- **C33 (fixed). A big move with one file open in another program** copies everything, then stops at that file: the rest of the originals stay too, the tags don't follow,
  and the message doesn't say that both are there now (`CopyJob`, `FileMoves.RemoveFile`).
- **C34 (fixed). A name being typed in Files is still dropped** when folder sizes come in, or a tag changes, meanwhile. C10 only covered files arriving. Shown for sizes.
- **C35 (fixed). Duplicate files can remove the last copy.** It counts on the unticked copy still being there. If that one went since the search, the ticked
  one goes too, though the page says one always stays. It goes to the Recycle Bin where there is one. Shown.
- **C36 (fixed). A recording error with the microphone on can close Ignis.** C22 covered the picture's thread. The sound has its own, where nothing catches
  an error, such as a full disk (`Microphone.Start`).
- **C37 (fixed). Phone photos lie on their side** everywhere but the picture viewer and the shrinking: Mark-up, the mail and Files previews, chat and project pictures, and reading
  the text in a picture. The turn the phone writes in the file is left out. Shown for the calls they use.
- **C38 (fixed). Mark-up takes keys from a mail beside it.** With the two side by side, Ctrl+Z in the mail's text takes a mark off the picture, and Ctrl+V pastes
  into Mark-up instead of the mail (`MarkupView.Keys`). Shown.
- **C39 (fixed). Words typed on a picture are lost** when you click another spot on it before pressing Enter (`MarkupView.AskForText`). Shown.

#### Low

- **C40 (fixed). Search results in Files go stale.** A deleted file stays in the list and a renamed one drops out of it. Shown.
- **C41 (fixed). Network folders.** Show in folder and Up no longer pick the file (shown). F5, renaming, deleting, tagging and Undo still read the folder on the screen's thread, so C20 is
  half done, and a mapped drive that is off can hold Files up as it opens.
- **C42 (fixed). On a drive's own top folder**, cutting and pasting in the same place, or a small drag, renames the file to "(2)".
- **C43 (fixed). Folder sizes are counted once.** F5 or a changed folder doesn't count again. Shown.
- **C44 (fixed). The side list in Files** loses its mark for where you are, and Windows' own icons, when a tag or favourite changes (the mark was shown). Clients kept in the folder for direct
  clients aren't listed, and Mark-up doesn't save in their folder either.
- **C45 (fixed). The pane beside the files.** A right-click picks a row, but the details, status and buttons stay on the old one. A tag just put on doesn't show there.
- **C46 (fixed). The list jumps back to the picked file** each time the folder changes, for instance during a download.
- **C47 (fixed). Two panes.** Dragging between them copies where the same drag in one pane moves. Dropped on the same folder, it makes "- Copy".
- **C48 (fixed). Cut in Ignis and paste in Explorer**, or the other way round, copies instead of moving.
- **C49 (fixed). Files as text.** A CSV or text file in the Windows code page shows é as a broken letter, and an .rtf shows its codes.
- **C50 (fixed). The picture viewer.** It offers turn, crop and resize on a .bmp, which can never be saved (shown). A turn or flip that fails says nothing.
  Ctrl+R and Ctrl+F turn and flip the picture and save it. Dragging a scrollbar moves the picture too.
- **C51 (fixed). Turning or shrinking several pictures** stops at the first that fails, and the ones done have no Undo.
- **C52 (fixed). PDF tools.** One broken PDF among several hides the buttons and leaves pages without numbers (shown). Words taken off again after a save can't be saved (shown).
  Save drops the form's workings and the bookmarks without saying so (shown). Take out with many pages makes a name too long for Windows (shown).
  Changes made while it saves count as saved.
- **C53 (fixed). Mark-up.** After Save, taking a mark off or changing a note still counts as saved, so "Make a task" points at the older picture. Save as doesn't count as saved.
- **C54 (fixed). A recording trimmed again after saving** is mailed at the old length, while the mail gives the new one. Closing it then drops the original without asking (`RecordingViewModel.Email`). Shown up to the mail.
- **C55 (fixed). Recording.** If it can't start, Ignis stays minimised. It comes back smaller if it was maximised. One that stops by itself says nothing until you press Stop. A folder that
  isn't there gives an error with no way on. Closing the little bar leaves it recording.
- **C56 (fixed). Settings takes Ctrl+C or Ctrl+V as a shortcut from any program**, which stops copying or pasting everywhere on the PC. Shown for the check.
- **C57 (fixed). Two frozen screens on top of each other.** The screenshot shortcut works while the ruler, the colour picker or "Text from the screen" is still open.
- **C58 (fixed). Duplicate files and Compare.** Past 500 sets, or 200 000 files, the rest are left out without a word (the sets were shown). An error stays red after the next one works. A file that can't be
  read counts as different. Files kept only in OneDrive are all downloaded. Comparing again from Files while one runs mixes the two up.
- **C59 (fixed). A minimised window stays minimised** when it is asked for again: a tool, the picture viewer, or Ignis itself from "Show in Files".
- **C60 (fixed). A copied password stays on the clipboard** if Ignis closes in the 30 seconds before it is cleared.
- **C61 (fixed). Snippets.** The shortcut closes a snippet still being typed, and so does Undo of a removed one.
- **C62 (fixed). Small ones.** The queue shows Pause on jobs that are waiting or over. A new folder doesn't show while the list is filtered. The number beside a tag counts files since
  deleted. Going back to a removed tag does nothing. A zip of the folder "2024.03 Shoot" is called "2024". "Moved 0 items here". A moving GIF shrinks to a still picture. On a Mac, a big move to
  another disk holds the window up.
- **C63 (fixed). Blur in Mark-up covers the wrong thing.** On a picture saved at another resolution than 96 dots an inch, as many scans and photos are, the blurred spot shows
  another part of the picture, or black. Shown.

#### Checked and fine

The first pass's Computer fixes hold, except the parts named above. Also colours of iPhone photos after turning, a photo as a PDF page, camera details kept, blurring, the ruler and its lines, the
colour picker, the calculator, passwords and passphrases, snippets and their fill-ins, trimming and reading a video, the screenshot picker, pasting into another program, AltGr with the
global shortcuts, receipts, clearing old files and temporary files, file tags in Settings, the shortcut list, and the Mac's Keychain, spelling, notifications, Bin and shortcuts.

### Tools, second pass

Read: everything the first pass read, line by line, with every layout, the browser wrappers for Windows and the Mac, the colour picker and the shared colour list, and the Tools
fixes from the first pass. The browser itself only runs on Windows or a Mac, so its part was read, not run.

#### Medium

- **T11 (fixed). "Add to the palette" can wipe the saved palette.** Open Colours, pick a colour and add it before opening the Palette part, and only that one colour is saved. The rest go,
  with no Undo (`ColoursToolViewModel.AddToPalette` works from rows that aren't loaded yet). Shown.
- **T12 (fixed). One link can lose a whole crawl.** A link that sends visitors on to an app (WhatsApp, an app store) stops the crawl with an error and no results, after every page was read
  (`SiteCrawler.CheckAsync`). Shown.
- **T13 (fixed). Working sites are called broken or down.** A site that only lives on www is "down" in the watch and "doesn't point anywhere" in Site check, as only the bare name is asked
  (`Domains.Of`). A site only on the newer kind of address (IPv6) doesn't point anywhere either, and one whose https hangs isn't tried on http.
- **T14 (fixed). A lookup that fails reads as a missing record.** When the name server answers with an error, Site check says in red that the domain doesn't point anywhere and mail bounces
  (`DomainReport.DnsAnswers`). A record sent without quote marks is read as empty, so SPF and DMARC show as "Missing". Shown for both answers.
- **T15 (fixed). Esc in the Browser's address box closes the Browser** with all its tabs (`ToolWindow.OnKeyDown`). Shown.
- **T16 (fixed). The second logo keeps the first one's name.** Open another client's logo in the same window and its files are named after the first client (`LogosToolViewModel.OpenLogoAsync`). Shown.
- **T17 (fixed). Pictures made much smaller come out rough.** Fine lines turn jagged when a big photo is made small, or a big logo becomes a favicon, as most of the picture is skipped
  over (`ImageShrinker`, `LogoMaker`). Shown with stripes.
- **T18 (fixed). iPhone photos lose colour** in Smaller pictures and Social images. The photo's own colour range is dropped rather than converted, so reds and greens come out duller. Shown.

#### Low

- **T19 (fixed). The crawler's own pages.** One that turns robots away (401, 403 or 429) is "broken", and counts as a broken link on each page that links to it, while the same answer from another
  site is fine. A robots.txt that redirects, as from the bare name to www, is not kept to. Both shown.
- **T20 (fixed). The end of a big crawl freezes the window.** With 2 000 pages the sums at the end took over 20 seconds here, on the screen's thread (`SiteCrawler.CrawlAsync`). Shown.
- **T21 (fixed). More on the crawler.** A link whose server drops the first, short question is called broken without being asked properly. A page that stops half way is waited for with no
  limit. The page's own note of its letters is ignored, so an older page's é can go wrong. The results go when the page is let go. The
  spreadsheet is named after what is in the box now. With JavaScript on, the page after a slow one can be skipped (plausible).
- **T22 (fixed). A stray "<" in a page's words** hides the next link or tag from the crawler (`HtmlFacts.Read`). Shown.
- **T23 (fixed). Site check buttons.** Type another address while one check runs and the other button stays grey after it ends, until you type again. Shown.
- **T24 (fixed). Site check on a subdomain** asks the registry for the subdomain, doesn't look at the main domain's DMARC, and shows no mail server as a problem. A .com nobody has registered reads
  "this registry doesn't publish expiry dates". A domain that says it takes no mail shows "Goes to" and nothing (shown).
- **T25 (fixed). The mail record checks.** A 1024-bit DKIM key "looks right" and the newer short kind (Ed25519) is called a weak one (shown). SPF lookups inside an include aren't counted, so a record over ten
  passes. DMARC reports to an address on another domain need a record there too, and nothing says so.
- **T26 (fixed). The site watch.** A site shows "down for 3 days" when the PC was off for most of it. "All up" shows when the PC is offline, and "Checked every 15 minutes" when the watch is off. An expired
  certificate "runs out soon". Stop watching drops the 30 days with no Undo. The speed history mixes different pages of one site.
- **T27 (fixed). Is a domain free, offline,** says "None of these is free" above rows that say "Not sure". Shown.
- **T28 (fixed). DNS records.** After a new name fails, or the DKIM selector changes, the old rows and the old verdict stay. On a network that answers DNS itself, "has it spread" can take an old answer for the
  true one (plausible).
- **T29 (fixed). What the Browser takes for an address.** localhost, with or without http, and names with accents such as münchen.de go to a Google search, while node.js and R3.50 are opened as sites. Shown.
- **T30 (fixed). The Browser's address box** doesn't follow a site that changes page without loading, so the star, Site check and Open in my browser use the old page. Reload does nothing after a page that failed. A
  download shows as "The site couldn't be reached" (plausible).
- **T31 (fixed). The Browser's tabs.** A link meant for a new tab opens over the page you are on, and sign-in pop-ups can lose their way back. AltGr with W, T, D or L in a page closes or opens a tab.
  If Windows' browser part crashes, nothing says so. On a Mac there are no page messages, file choosing or downloads.
- **T32 (fixed). Bookmarks.** The 201st isn't kept and nothing says so (shown). Undo puts a removed one at the end. The star keeps what is typed in the box, not the page on screen.
- **T33 (fixed). Nothing clears the Browser's cookies and sign-ins,** and pictures sent to Mark-up stay in the temp folder for good (`TemporaryFiles` doesn't know that folder).
- **T34 (fixed). From the Browser, Mark-up and Site check open behind it,** as the main window isn't brought forward.
- **T35 (fixed). JSON tidier.** Half an emoji code (\ud83d by itself) raises an error (shown). JSON nested more than 64 deep is called not valid (shown).
- **T36 (fixed). Sentence case** puts a capital after every dot: "R3.50 Per cup", "karoocoffee.Co.Za". Slugs drop letters: København gives "k-benhavn" and Straße "stra-e". Shown.
- **T37 (fixed). Links with another address inside them** (site.co.za/go?to=https://...) are refused by the campaign link maker, and a QR code made from one is plain text, not a link. A mailto link in a QR code
  gets https:// put in front. A phone QR with no digits is still made, with nothing in it. Shown.
- **T38 (fixed). Smaller CSS** changes spaces inside some quoted url("...") pictures, which can break them. Shown.
- **T39 (fixed). The brand sheet.** "Prepared by" can't be left empty, as it fills again each time the window comes forward. A missing logo ruins the sheet already saved there and gets the
  wrong message (shown). A long name runs off the page.
- **T40 (fixed). Logos and colours.** A small logo is enlarged into favicons without a word. A logo with rounded corners counts as see-through (shown). From an SVG, links such as url(#abc) are read as colours
  (shown), while named colours and ones with see-through are missed.
- **T41 (fixed). Closing Smaller pictures** doesn't stop the batch it is busy with.

#### Checked and fine

The first pass's Tools fixes hold, except the parts named above. Also typing a colour and clicking away, picking a colour off several screens, the shared colour list and its Undo, writing on colours, the
contrast sums, shades and palettes for the web, Wi-Fi and mail QR codes, long QR text, social sizes and cropping, file names that are taken, page to PDF, phone preview sizes, the
crawler's spreadsheet, robots rules, watching and stopping a site, bookmarks between windows, and closing the browser with its window.

### Settings, second pass

Read: everything the first pass read, line by line, with every layout, what is shared between PCs and how it syncs, the account on this PC, the sync server's own code and
how it is set up on the NAS and on a hosted server, spelling on Windows and the Mac, shortcuts from any program, the What's new notes, and the Settings fixes from the
first pass.

#### Medium

- **S18 (fixed). The sync server put back from its nightly backup leaves the PCs out of step.** New changes get numbers the other PC has already passed, so it never takes them
  in, and what was sent after the backup was made is never sent again (`ServerStore.PutRecords`, `SyncService.Run`). Both PCs say "Synced". Shown.
- **S19 (fixed). Shared settings travel whole.** If one of you changes the invoice due days and the other the quote days before a sync, one of the two is lost without a word
  (`SharedSettings.TakeArriving`). The same goes for company details, learned senders and colours. Quotes and clients are merged field by field; settings aren't. Shown.
- **S20 (fixed). Something a newer Ignis sends is lost to a PC that updates later.** A kind of record or setting this version doesn't know is skipped and never asked for again,
  so after the update it stays missing until it is next changed (`SyncService.TakeIn`, `TakeInSetting`).
- **S21 (fixed). Connecting Xero again can switch organisation.** It takes the first organisation Xero lists, not the one in use, so with two shared, quotes and invoices go to
  the other one on both PCs, with the old one's account codes (`SettingsViewModel`, `tenants[0]`).
- **S22 (fixed). Settings may not open at all because of Claude Desktop's settings file.** One in an odd shape, or held shut by another program, raises an error nobody catches
  while the page is being made (`ClaudeDesktopConfig.HasConnector`, `AssistantSetup.ClaudeConnected`). Shown for the odd shape.
- **S23 (fixed). A file on a shared task can go missing on the other PC.** If a part of it can't be written there (a full disk, or a virus scanner holding it), it still counts as
  received and never comes again (`SyncService.TakeInAttachmentPart`).
- **S24 (fixed). Email wording and branding: picking another company in the list drops what you typed for the first one,** with no question
  (`SettingsMailBrandViewModel.OnBrandForChanged`). Once a company has branding of its own there is also no way back to the shared one. Shown.

#### Low

- **S25 (fixed). Typing still dropped when you come back to Settings or press F5:** the ChatGPT tunnel id and key, the sync server's address and, while signed in, your name and
  your partner's name and email. S2's fix missed these, and closing doesn't warn about them. Shown for the first two.
- **S26 (fixed). Old names and colours come back.** A company's colour changed under Colours goes back when it is renamed under Companies (shown); a person's too. Your name
  changed under Your organisation goes back when you save Diaries (shown).
- **S27 (fixed). Undo of a removed company or person** puts it at the end of the list. If one with the same name was added meanwhile, there are two with the same id, and a change
  to one changes both. Shown.
- **S28 (fixed). A company's Billing panel closes** and a half-typed VAT number is lost when a setting arrives from the other PC.
- **S29 (fixed). Company folder and mailbox are shared, but only mean something on one PC.** On the other, the folder path may not exist and the mailbox isn't found, so invoices
  go from the usual one with nothing said (`Company.Folder`, `Company.MailboxId`).
- **S30 (fixed). Picking an account for bills or payments saves all the Xero settings,** so it can undo the sales account or theme picked on the other PC and not synced yet.
- **S31 (fixed). The program behind the ChatGPT tunnel is never updated.** Ignis downloads it once and keeps that copy for good, also when OpenAI puts out a fix
  (`ChatGptTunnelRunner.ConnectAsync`).
- **S32 (fixed). Backup trouble that isn't.** If an old backup can't be deleted (OneDrive holding it), the new one, which worked, is reported as failed. "Backed up." never shows
  after a password was saved in the same visit.
- **S33 (fixed). A PC clock that was once wrong by a year stops backups** until that date comes, and Settings says all is well (`BackupRules.IsDue`). Shown.
- **S34 (fixed). Two PCs backing up to the same OneDrive folder** count as one, so each keeps about half its older backups, and the file name doesn't say which PC it is from.
- **S35 (fixed). Each restore leaves a full copy of the old data** (before-restore) that nothing ever clears or mentions again.
- **S36 (fixed). Messages in the wrong place.** "Client folders are in..." and the one for the screenshots folder show on the Backups card, which may not be on screen.
- **S37 (fixed). Shortcuts.** One that Windows refuses, as another program has it, is still saved in place of the one that worked. Pressing a shortcut already in use, to set it,
  also runs it.
- **S38 (fixed). Money sort's folder is saved letter by letter,** so a bill that arrives while you type makes a folder such as "Bi".
- **S39 (fixed). Lists read once.** File tags added in Files (shown) and a spelling language added in Windows don't show in Settings until a restart. Google calendars show as
  codes until "List calendars again". Unticking the last spelling language leaves nothing ticked while the usual three are still checked.
- **S40 (fixed). Run now that fails** (morning sweep, Friday reconcile, month-end) stays on "Running...".
- **S41 (fixed). ChatGPT.** Stop while it is checking ends on "The tunnel stopped" in red. Each visit to the page starts another 20-second check.
- **S42 (fixed). New recovery key and two-factor codes.** Closing Ignis while they are on screen gives no warning. The codes have no Copy or Done and stay there until you sign
  out.
- **S43 (fixed). Guessing two-factor codes.** The lock after ten wrong tries isn't looked at when a password is reset with the recovery key, or when two-factor is switched off
  (`AccountService.Reset`, `StopTwoFactor`). Someone would need the recovery key or a signed-in PC first.
- **S44 (fixed). A full sync server** still stops everything if one of the changes waiting is large, such as a project with very long notes (`SyncService.Push` judges the lot by
  its largest).
- **S45 (fixed). Changing your password** says "Sign in first." when Ignis started without internet. A sign-in that can't open the workspace key leaves a device signed in on the
  server.
- **S46 (fixed). The setup guide** jumps a step or two when Use Xero is switched on or off part way. An invite always mentions Xero and ChatGPT, also with Xero off, and only
  links to the Windows installer.
- **S47 (fixed). Words that are out of date.** Account and sync says only shared projects sync, every 15 minutes, though quotes, invoices, clients and the books go too, within
  seconds. The VAT card says "under People" for what is now Companies. Reset wording says "Xero's standard wording" with Xero off. Ctrl+B isn't in the F1 list.
- **S48 (fixed). Smaller things.** Removing a quote field has no Undo. Emptying the box for days in the morning sweep isn't handled (plausible).

#### Checked and fine

The first pass's Settings fixes hold, except the parts named above. Also locking, opening and restoring a backup of any size, a restore while Claude Desktop holds the
data, the key file and what happens when it is missing, passwords in Credential Manager and the Mac's locked file, sign-in, invites, recovery and signing a phone in, a
renewed sign-in whose answer got lost, who may see and clear what on the server, number lists handed out to two PCs at once, the nightly server backup, merging of
clients, quotes and tasks, VAT rates and dates, amounts typed in any style, words left alone by the spell checker, and the restart that is called off when closing is
stopped.

### The shell, second pass

Read: everything the first pass read, line by line, with every layout, plus the shared services, the connector and all its tools, the database, the whole phone app and
its Android part, the walkthrough, the styles, and the first pass's fixes for the shell. The demo data, icons and What's new notes were only skimmed. What only runs on
Windows, a Mac or a phone was read, not run.

#### Medium

- **X47 (fixed). The warning about unsaved work comes only once.** After one "Not closed yet", closing Ignis later that session goes straight through, hours later and with other
  work open: a PDF, Mark-up, a recording, something typed in Settings (`MainWindow.warned` is never put back).
- **X48 (fixed). An open recurring invoice isn't saved when something else needs fixing first.** If a contact or client can't be saved on closing, Ignis stops there and never
  gets to the recurring invoice (`MainViewModel.KeepOpenWork`, `??=`). It isn't mentioned either, so closing again loses it.
- **X49 (fixed). A damaged data file shuts Ignis with an error,** with no way to start empty and restore a backup. X1 made that way out for data that can't be unlocked, not for a
  file that is broken (`App.OpenData`). Shown for the error.
- **X50 (fixed). Switching Xero off can count a payment twice.** If both PCs take over a part-paid invoice before they have synced, what was paid in Xero is recorded on each and
  both are kept (`XeroSwitch.TakeOver`, `SharedMerge.Own`). Shown: R 600 still owed became R 200.
- **X51 (fixed). Restoring a backup doesn't undo a mistake while you are signed in to sync.** The next sync brings the mistake straight back, and deletes again what was deleted
  since. Nothing in Settings says so. Shown with a client's notes and a deleted client.
- **X52 (fixed). The month-end pack can send the accountant receipts that no longer belong.** Run it again and receipts of spends since moved to another company or taken off are
  still in the folder and go in the zip. A replaced receipt with the same name keeps the old copy (`MonthEnd.PlanCopies`, `Zip`). Personal assistant tools only.
- **X53 (fixed). The weekly agenda leaves out the end of the week.** Meetings are read up to eight days from today, but the agenda covers seven days from next Monday. Made on a
  Wednesday, it has nothing after Thursday (`BriefDrafts.Facts`, `AssistantPa.Facts`).
- **X54 (fixed). Unsent chat is lost.** Closing the chat window, or switching it off and on, drops what was typed and the files attached, with no question. The same at closing
  Ignis.
- **X55 (fixed). A half-typed appointment on Overview is lost** when the page is let go or Ignis closes: only the widgets are counted as work in progress there
  (`OverviewViewModel.HoldsWork`).
- **X56 (fixed). Boxes don't go red in the Airy style.** A colour that can't be read in Web helpers shows no red edge there. The time box on My pages never does, in either style.
  Shown.
- **X57 (fixed). Phone: a mailbox taken off comes back,** and a signature changed on the phone is overwritten, at the next sync with the PC (`MyMailboxes.Plan`). Shown.
- **X58 (fixed). Phone: an open mail may show over the lock screen.** The mail is drawn by Android's own viewer, which sits on top of Ignis's screens, and it isn't taken away
  when Ignis locks (`ShellView`, `AndroidMailViewer`). The mail is taken out of sight with the rest now; still to be looked at on a phone.
- **X59 (fixed). Phone: two things close the app.** Tapping a phone number, address or mail link when no app can open it, and attaching a file that can't be read, such as one in
  Drive with no signal (`AndroidPhone.OpenLink`, `ComposeViewModel.Attach`). Nothing catches either.
- **X60 (fixed). Phone: a slow Archive, Delete, Move or Keep draft closes the wrong screen.** When it finishes it goes one screen back, whatever is open by then, such as another
  mail or one being written (`ReaderViewModel.Move`, `DeleteForGood`, `MarkUnread`).

#### Low

- **X61 (fixed). Closing that is stopped** has already closed the chat, tool windows, picture viewer and quick note. A picture Ignis was started with opens again. The tasks
  drawer, the New task box and the quick note's day aren't asked about.
- **X62 (fixed). Closing while recording** finishes the recording into the temporary folder and never offers it.
- **X63 (fixed). Page beside another.** Esc, the mouse's back button, Ctrl+N and F5 always act on the main side, also when you are typing in the page beside it. Put back as a
  tab, it can be let go within a minute.
- **X64 (fixed). Pages in windows of their own** have no Back arrow, and Esc, Ctrl+N, F5, Ctrl+Z and Ctrl+K do nothing there. They, and a page beside, aren't refreshed when Xero
  or a feature is switched. Reading mail in one still makes Ignis flash and notify, as only the main window counts as in front.
- **X65 (fixed). Window place.** Closed maximised on the second screen, it opens on the first. One wider than a smaller screen isn't made to fit.
- **X66 (fixed). Starting Ignis while the last one is still closing** waits 20 seconds and then gives up without a word (`SingleCopy.Claim`).
- **X67 (fixed). Windows notifications stop** for the rest of the session once Windows Explorer has restarted (`WindowsNotifier.Show`).
- **X68 (fixed). Updates.** Once one is ready Ignis stops looking, so a PC left on for days installs an old one and then another. Some errors leave "Checking..." standing.
- **X69 (fixed). Side menu.** "Open in new tab (Ctrl+click)": Ctrl+click and middle click do nothing there. Move up or down past an entry you took off the menu seems to do
  nothing (shown). The Planner's tip has old names. With the assistant tools switched off, an open Lists page stays.
- **X70 (fixed). Search.** "Nothing found." shows while mail and files are still being read. Tab into the results, then Esc, goes back on the page underneath and leaves Search
  open.
- **X71 (fixed). Put the panes back** does nothing you can see after only dragging widths, until the page is opened again. Dragging one in a narrow window saves the squeezed
  widths of all of them (`PanelGrid.Rebuild`, `ReportWidths`).
- **X72 (fixed). Date box.** Type a date and press Esc: it is taken, not dropped. In the small calendar on a task, type a date and then click a day: the typed one is used
  (`DateBox.TakeTyped`). Both shown.
- **X73 (fixed). The tabs across the top of an area** (and Billing's) can't be reached with the keyboard or read by a screen reader, as they are drawn (`AreaBar`).
- **X74 (fixed). Typing on a PDF page in the Airy style** gives a box 38 high with a grey fill, so the words don't sit where they will print. Shown for the box.
- **X75 (fixed). Tasks drawer.** A reminder's Open throws away a task half typed in it, and Esc in the New task panel drops the words without asking. Left open overnight, it
  still says Today over yesterday's list. A reminder card stays after its task is done elsewhere.
- **X76 (fixed). Overview's Tasks figure** counts everyone's late tasks, but the click opens only yours.
- **X77 (fixed). Chat.** A new message scrolls to the end while you are reading older ones. Attaching reads the whole file with the screen frozen. Ticks and Online go by both
  PCs' clocks, so one more than 3 minutes out shows wrong.
- **X78 (fixed). The sweep tells the same thing again.** Finish one of several late tasks, invoices or receipts and the rest are announced as new (`Sweeps.Check`).
- **X79 (fixed). What Claude and ChatGPT changed.** To-dos added, changed or ticked and a prepared import aren't in the list, though the app says everything is. Some lines show
  an id in place of a name, such as "Changed the task 0193...".
- **X80 (fixed). Two things from an assistant at the same moment** can lose one of two suggestions, as the whole list is read and written back (`AssistantProposals`,
  `AssistantPa`). Plausible.
- **X81 (fixed). An assistant moving a late appointment past midnight** is told the end comes before the start, instead of the length being kept
  (`AssistantBusiness.UpdateEvent`).
- **X82 (fixed). Receipts.** One mailbox that can't be reached stops the search in all the others (`ReceiptFinding.FetchAsync`). A replaced receipt's old file is deleted before
  the new one is written, so a full disk loses both (`ReceiptFiles.Keep`).
- **X83 (fixed). Assistant tools.** The Friday reconcile, morning sweep and month-end are marked done before they run, so one that fails isn't tried again until next time.
  Overdue amounts in different currencies are added together (`FridayLines.MoneyIn`).
- **X84 (fixed). Phone: new mail.** If the mail server renumbers a folder, new mail there may never be announced again (`PhoneNewMail.Told`). A second notification replaces the
  first. Coming back to Ignis doesn't fetch mail.
- **X85 (fixed). Phone: writing.** The To box suggests only people from mail on the phone, though Contacts and clients are there too. A mail link in a mail opens another mail
  app.
- **X86 (fixed). Phone: updates.** It looks at the newest 30 releases only, so 30 for the PC in a row would hide the phone's (15 has happened). One it found isn't offered again
  for 12 hours after a restart.
- **X87 (fixed). Phone: smaller things.** The recent apps picture shows mail while Ignis is locked. Take off a mailbox in Settings and Back still leads to its empty list, with
  Write from it.

#### Checked and fine

The first pass's fixes for the shell hold, except the parts named above. From the list carried over: "Run now" for the month-end only opens a draft, and number pad digits
work in shortcuts. Also one copy of Ignis per person, switching colours and styles, tabs and splitting, the dock and top tabs, the setup guide, the tour, picking and
copying text, dragging to reorder, tables, widgets, the database and its locks, what assistants may do with quotes, clients, notes, the diary, projects and mail (nothing
is sent or deleted), tools of a switched-off feature refusing, chat files and stickers, numbers from the sync server, clearing old files, website watching, the Xero
watches, the phone's QR codes, passwords and locks, signing a phone in and out, sending with Undo, swipes in the mail list and the calendar, and the phone's business
pages.

## Third pass

All the sections once more, after the second list was fixed: first the code that changed since that read, then each section again. Numbers carry on.
"Shown" means a small test showed it happening; the rest were found by reading. Nothing here is fixed yet unless it says so.

### Business, third pass

Read: the invoice designer and "Use my design for Xero too" (new since the last read), the changes to Recurring, and the rest of Business again: quotes and invoices, clients,
contacts, time, renewals, Money and its imports, the books, reports, Studio's rules, the Xero code and what Claude and ChatGPT may do there. Screen layouts were read only
where a find pointed to one.

#### Medium

- **B86 (fixed). Clicking the logo in the designer shrinks it.** In all five designs, for quotes and invoices, picking the logo sets it to 16 points high: the slider's limits change
  before its value does, so it corrects the old value and writes that onto the block just picked (`DesignToolViewModel.HeightLeast`, `HeightMost`, `BlockHeight`). Going from a
  tall logo to a Space makes the space 120. Shown.
- **B87 (fixed). "Use my design for Xero too" can mail a PDF that differs from Xero.** The PDF is drawn from Ignis's own copy. An invoice made here and then changed in Xero is never
  refreshed here (`XeroDocuments.Plan`), and one that differs may still be mailed (`XeroSending.CannotSend`), so the PDF can show other lines and amounts than the mail's words
  and the online invoice (`AppServices.PdfForXero`).
- **B88 (fixed). A final invoice fully covered by deposits can't be put right.** It counts as paid at once, so it can't be voided or credited, while the deposit says to void or credit
  that invoice first (`OwnInvoicing.CanVoid`, `CanCredit`, `Deposits.Locked`). Deleting is all that is left. Shown.
- **B89 (fixed). A spreadsheet's credit notes and bills come in as invoices.** A Type that isn't known, such as Xero's "Sales credit note", falls back to the Invoice number heading, so a
  credit note counts as money owed (`DocumentImport.Plan`, `KindOf`). Shown.
- **B90 (fixed). A spreadsheet's Currency column is ignored.** A US dollar invoice comes in as the same number of Rand (`DocumentImport.Headings`). Shown.
- **B91 (fixed). The client or project picked while the timer runs isn't kept.** Start the timer, pick the client, press Stop: the hour is kept for no client, so it is never billed. Only
  the note is passed on, though the code says all three are (`TimeViewModel.Stop`, `TimerClock.StopAndKeep`). Shown.
- **B92 (fixed). Adding a person to a client throws away half-typed details.** With the client's form open, adding someone from Contacts, or taking someone off, puts the stored
  details back over what was typed. Other buttons on that card save first (`ClientDetailViewModel.LinkPerson`, `Unlink`). Shown for adding.
- **B93 (fixed). A login being typed is lost** when you go back, open another client or press Change on another login: nothing asks and nothing is kept
  (`ClientDetailViewModel.Leave`, `StartLogin`). Shown for leaving.
- **B94 (fixed). Claude or ChatGPT can change a client's phone number without asking.** On the client it waits as a suggestion, but changed on the contact person it goes straight onto the
  client (`AssistantBusiness.UpdateContact`, `ContactRules.Mirror`). That is the number the person is told to phone before trusting a new email address.

#### Low

- **B95 (fixed). A bank or card CSV with semicolons can't be read**, though Excel saves them so on a South African PC. It says there are no Date and Amount columns
  (`BankStatements.ReadCsv`). Cells in quotes that run over several lines aren't read either. Shown for semicolons.
- **B96 (fixed). The bill reader.** "5 Marlboro 2063" in an address is read as 5 March 2063, and "00 Mayfair 2092" stops it with an error (`BillReader.FirstDate`, `WordDate`). "Total VAT
  included 150.00" under the total is taken as the total. "Tax Invoice: 1123" isn't seen as the number. Shown.
- **B97 (fixed). A passport or contract gets a to-do 30 days ahead** whatever reminder days were picked: with 7 days set, the to-do is there at 25. The rule for website renewals runs
  over all of them (`LocalStore.RaiseRenewals`, `RenewalRules.Reminders`). Shown.
- **B98 (fixed). Changing a domain that renews every 3, 6 or 36 months makes it every year** when it is saved, as the list only has monthly, yearly and two years (`DomainsViewModel.Edit`).
  Such periods come from Claude or ChatGPT. The Planner's Renewals does the same for periods not in its list. Shown for domains.
- **B99 (fixed). Expected income for one company leaves out its retainers and renewals**, "as they belong to no company", but since B45 their company is known
  (`MoneyViewModel.UpdateIncome`).
- **B100 (fixed). A currency Ignis doesn't know is shown as Rand.** An invoice from Xero in Australian dollars reads "R 1 200.00", and a sum can read "R 5 000.00 + R 200.00"
  (`Currencies.Of`). Shown for the amount.
- **B101 (fixed). Amounts in the wrong currency.** The clients list's overdue tip adds different currencies together (`ClientRow.OverdueTip`), "Xero says only R ... is still owed" uses the
  app's currency (`XeroCorrections.RecordPaymentAsync`), and Cards shows everything in the app's currency though the card's company may use another (`CardsViewModel`).
- **B102 (fixed). "Make it like my invoice" leaves "TAX INVOICE" on the quote** when the title's words were typed (`DesignEditing.TurnedInto`). Shown.
- **B103 (fixed). In a row of four columns, a block alone in its column can't be moved to another place in that row** (`DesignEditing.Move`). Shown.
- **B104 (fixed). "Less 10%" on a line shows nowhere** when the Description and Discount columns are both off, so the row doesn't add up (`DocumentPdfMaker.Lines`). Shown.
- **B105 (fixed). Bold lines on the PDF** are wrapped by the width of the plain letters, so long ones come out smaller than the rest (`DocumentPdfMaker.Lines`).
- **B106 (fixed). Undoing and Esc in the designer.** Undo everything and it still says there are changes and keeps the draft (`DesignToolViewModel.Become`, shown). Esc while dragging a
  column's edge doesn't put the width back (`DesignCanvas.OnKeyDown`).
- **B107 (fixed). A company with its own design can't go back to the shared one** (`DocumentDesigns`).
- **B108 (fixed). The Time page and the invoice made from it can differ by a cent or two**: three entries of 10 minutes at R 650 show R 324.99 and bill R 325.00 (`TimeRules.Worth`,
  `TimeInvoice.Draft`). Shown.
- **B109 (fixed). People stay tied to a deleted client.** They still carry it, so they aren't offered to another client (`ClientService.Delete`). Shown.
- **B110 (fixed). Clearing the new client checklist, or removing an item, has no Undo**, unlike notes, files and logins (`ClientDetailViewModel.ClearOnboarding`). Undoing the delete of a
  client brings back the copy shown when the page opened, not what was stored (`ClientDetailViewModel.Delete`).
- **B111 (fixed). A reply from "Xero" that isn't Xero's**, such as a hotel Wi-Fi sign-in page, comes up as an unexpected error instead of "couldn't reach Xero", for everything that only
  reads (`XeroApi.GetAsync`, `XeroSession.ExchangeAsync`).
- **B112 (fixed). With Xero switched off, "Record a payment" is still on the right-click menu** of an open invoice from Xero, and only opens it (`DocumentRow.CanRecordPayment`).
- **B113 (fixed). Reminder days can't be cleared on a Planner renewal**: an empty box brings the usual days back (`RenewalsViewModel.Save`).
- **B114 (fixed). Wording.** Approving, and Settings, still say "with Xero's PDF attached" when your own design is used. "Corporation tax owed" in the books is British; here it is income tax
  (`Accounts`).

#### Checked and fine

Moving and sending a recurring invoice early, its diary and its undo; deposits deleted and put back; bank matching and its undo; the catch-up steps each on their own; mail that waits
for signal; statements per company; payments, credit notes and voids checked against the invoice as stored now; the editor's guard when an invoice went to Xero or was made final
elsewhere; numbers from the sync server; every step of writing to Xero (saved first, sent once, read back and compared); taking over open invoices when Xero is switched off; quotes and
invoices deleted here staying gone; Xero's repeating invoices as retainers; the books balancing; who gets which mail; and Studio.

### Mail, third pass

Read: Microsoft's sign-in for Outlook and Microsoft 365 mailboxes (new since the last read) and how its token is kept, and the rest of Mail again: checking and watching for mail,
sending, drafts, send later, snooze, rules, sorting into groups and money folders, conversations and their summaries, the reader with its meeting bar and attachments, the folder
list, writing a mail and the editor, how a mail is laid out for the viewer, mail asked of the servers for clients and contacts, and everything Claude and ChatGPT may do with mail.
The code behind the Mail screens and the writing window was read too.

#### Medium

- **M73 (fixed). Cancel doesn't stop a mailbox that is being checked, and can cost another mailbox its password.** Click Save on a mailbox, then Cancel while it says "Checking with the mail
  server…" (or while Microsoft's window is open): the mailbox is saved all the same once the server answers. Open another mailbox's settings in that time and its password is
  deleted, and the folders kept for the one being saved are emptied, as the save goes by whichever mailbox the form holds when the answer comes (`MailSetupViewModel.SaveAsync`,
  the field `editing`). Shown.
- **M74 (fixed). "Couldn't check" stays on the page after mail was checked again and all was fine.** A check that failed puts a red line above the list. The next good check only clears a
  line that isn't a problem, so the red one stays until something else is said there, and it reads as if mail still isn't coming in (`MailViewModel.UpToDate`, `SyncAll`).

- **M89 (fixed). "Save as…" on an attachment names the file wrong.** It uses the box made for saving a whole mail, titled "Save the mail", which adds .eml to any other name: invoice.pdf
  is saved as invoice.pdf.eml, and then opens as a broken mail instead of the PDF. Save to Downloads is fine (`MailView.OnDataContextChanged`, `AskSavePath`,
  `FilePicking.SaveName`). Found by reading.

#### Low

- **M75 (fixed). A mail sent later isn't treated like one sent now.** The people it went to aren't remembered for suggestions, and the mail it answers isn't marked answered, so it can
  still show as waiting for your reply (`MailCheck.SendScheduled`).
- **M76 (fixed). "Set to send to nobody"** is what it says when only Cc or Bcc is filled in. Send now names everyone; Send later goes by To alone (`ComposeViewModel.Later`).
- **M77 (fixed). Swapping an attachment for another file with the same name isn't seen as a change**, so closing the mail drops the new one without asking (`ComposeViewModel.State` goes by
  the names).
- **M78 (fixed). A folder can't be renamed in its capitals only**: "clients" to "Clients" says there is a folder with that name already, which is the folder itself. The same for Claude and
  ChatGPT (`FolderNames.Check`).
- **M79 (fixed). Renaming the folder that is open throws the page to All inboxes**, as the list is read again by the old name (`MailEditorsPart.SaveFolder`, `Reload`).
- **M80 (fixed). A rule for "Mail from the domain" takes a whole address and then never fires.** "info@fnb.co.za" is accepted and shown as "Mail from info@fnb.co.za", but only what comes
  after the @ of a sender is compared with it (`MailRules.Check`, `Matches`).
- **M81 (fixed). The Rules page offers the folders as they were when it was first opened.** A folder made since isn't in the list, and one renamed or removed still is, until another
  mailbox is picked and picked back (`MailRulesViewModel.Load`: the same choice set again changes nothing).
- **M82 (fixed). A follow-up to someone written "Mokoena, Thandi" starts "Hi Mokoena,,"** (`Unanswered.Chase` takes the first word as it stands; saved replies trim it).
- **M83 (fixed). An unsubscribe link with a comma in it is cut at the comma** (`MailReader.Unsubscribe` splits the header at every comma, also inside the pointed brackets).
- **M84 (fixed). Undo after moving mail into or out of a money folder puts the mail back but keeps what was learned from the move**, so the next mail like it is sorted by a lesson you
  took back (`MailViewModel.Actions`, `LearnMoney`, `PutBack`).
- **M85 (fixed). Signing in on Microsoft's page with another account than the address typed** ends in "IMAP is switched off" advice, not that it was the wrong account (`MicrosoftSaid`).
- **M86 (fixed). A Microsoft sign-in too long for Windows to keep isn't caught.** Credential Manager takes 2 560 bytes for one entry and the token is written as it comes
  (`WindowsSecretStore.Write`); most are shorter, but a longer one would end the save with an error nobody explains. Not tried: it needs Windows.
- **M87 (fixed). Forgetting one mailbox's sign-in waits for whatever another mailbox is asking Microsoft**, on the thread that asked, for up to half a minute (`MailTokens.Forget` and the one
  gate all mailboxes share).
- **M88 (fixed). Small ones.** An Archive or To Delete folder that Claude or ChatGPT made on the way to moving mail isn't in the list of what they changed (`AssistantTools.TargetAsync`).
  A meeting invite's calendar part is read whatever its size (`MailReader.Calendar`). One note says "Manage mailboxes" where the others say the mailbox's settings in Mail. A
  folder of your own at the top whose name starts with "Inbox" is drawn a step too far left (`FolderNodeViewModel.Depth`). Marks for the rules are written back whole after
  waiting on the server (`RunRulesOnArrival`).

#### Settled

Snooze now offers Undo, like Archive and Move. To bring a snoozed mail back early later on, move it out of Snoozed.

#### Checked and fine

Send is off while a draft is saving; a table grows by a row or column in step; folders inside folders on servers that use a slash; assistants never reaching Trash, Junk, Ignis's
own folder, a link out of an allowed folder, a draft invoice or a program; a second assistant draft of one mail replacing the first but never one you edited or have open; moves
by assistants checked on the server and written down with Put back; lessons for money mail and groups kept per kind of mail; conversations joined by their headers; the meeting
bar keeping what was typed; copying out of a mail; and paste, undo and spelling in the editor.

### Planner, third pass

Read: Google's diaries and meetings from invites kept there, repeating invites and entries over several days, Find a time, reminders, the Calendar with its week, two weeks and
diary, notes, meeting briefs, Plan my day, the add boxes, My day and My tasks, both-tick to-dos, the tasks drawer, the whole Projects page with its tabs and panels, templates, people
on projects, All projects, the service behind it all, and what Claude and ChatGPT may do there. Screen layouts were read only where a find pointed to one; the diaries' settings
come with Settings.

#### Medium

- **P79 (fixed). Typing a time on an open task goes wrong after the first digit.** The box saves at every key. Type "1" on the way to 14:30 and the task is due at 01:00, the box is
  rewritten to "01:00" under the cursor, and the next digit lands in the middle ("041:00"), which is then refused. Only a whole hour typed as one digit, or a pasted time,
  goes in cleanly, and a reminder could fire for the half-typed time. The boxes beside it are saved when they are left (`TaskDetail.OnDueTimeTextChanged`, `Reload`; the
  time box in `ProjectsView.axaml`). Shown in the page's code, not on screen.

- **P81 (fixed). Ticking a repeating task outside its project gives no word and no Undo.** In the tasks drawer it is simply gone: nothing says it was done for this week, when it comes back,
  or how to take it back, where any other task says "Ticked off" with Undo. The diary and the reminder card tick it the same way (`TasksDrawerPart.Tick`, `DiaryPageViewModel.Tick`,
  `MainViewModel.TickOff`; `ProjectService.TickedOffForNow` leaves the telling to the page). Shown for the drawer.
- **P82 (fixed). The Matrix tab of a project jumps back to the list by itself**, each time anything changes elsewhere: a sync, Claude or ChatGPT, an Undo, or a task made to wait on another.
  Which tab was open is kept without the matrix in it, so a project left on its board also opens as a list after a look at the matrix (`ProjectLayout`, `TabOf`). Shown.

#### Low

- **P69 (fixed). Adding a repeating invite that began long ago puts every past date in the calendar too.** A weekly meeting running since 2024, sent on again today, comes in with well
  over a hundred entries behind today, and the bar counts them in "All N dates, up to 6 months ahead". Changing its dates later already leaves the past alone
  (`InviteRepeats.Days` starts at the first date; `MailReaderViewModel.MeetingTyped` takes them all, `ChangeDates` only from today).
- **P70 (fixed). A time typed with no day is put today even when it has passed.** "Call Thandi at 9am" typed at three in the afternoon is due today at 09:00, so it is late the moment
  it is added and its reminder never comes (`TaskTyping.Read`).
- **P71 (fixed). A meeting booked while Google is signed out never reaches Google.** Book this in Find a time keeps it on this PC and says no invitation went out "as this diary
  isn't in Google Calendar", which isn't the reason. Once Google is signed in again it still isn't sent, so it stays out of the diary everyone else sees
  (`GoogleDiaries.AddAsync` only writes while signed in; `FindTimeViewModel`).
- **P72 (fixed). Add to calendar from a mail has no Undo for a single meeting kept on this PC.** A repeating one has it, and so has one put in Google (`GoogleDiaries.PutInviteAsync`
  offers it only for more than one date).
- **P73 (fixed). Small ones.** Undo of entries just added stops at the first one Google no longer has, and leaves the rest in (`RemoveAsync`). A meeting whose own name has "Move " in it
  reads "Moved Moved house" in the Undo line (`MakeAsync` changes every "Move "). A yearly meeting in Google is kept here six months ahead, not the two years a yearly one
  on this PC gets (`KeepAsync`).
- **P74 (fixed). Claude and ChatGPT can't add a to-do with the same words as an open one**, also when it is for another client or another day: "Send the invoice" for a second client
  comes back as already on the list, and nothing is added or changed (`AssistantTasks.Add` goes by the title alone).
- **P75 (fixed). Small ones.** A reminder's card for a meeting that was deleted since stays until it is put away; one for a task that was ticked or deleted goes by itself
  (`MainViewModel.Remind`). "Replaced the description" is written in the list of what Claude and ChatGPT changed before the change is made, so it is there also when the change
  was turned down (`AssistantPlanner.UpdateProject`, `UpdateTask`).
- **P76 (fixed). Two meetings at one time are only called a clash when both are in the same diary.** One typed on the Calendar page is in nobody's diary, so it never clashes with a
  meeting read from Google in the diary checks, though Find a time counts it as taking everyone's time and the week draws the two side by side (`Diaries.Check` groups by
  day and diary).
- **P77 (fixed). Time set aside by Plan my day is counted as a meeting** in the two weeks ahead: "3 meetings, 2.5 h" with two of them your own task blocks, and a day can read Busy
  from them (`Fortnight.Build` can't tell a block from a meeting).
- **P78 (fixed). Removing a notebook takes the notes in its Deleted for good, without a word and without Undo.** Deleted notes are kept 30 days, and Empty Deleted and Delete for good
  both offer Undo, but an "empty" notebook that still has notes in Deleted loses them the moment it is removed (`NoteService.RemoveNotebook`, `NotesViewModel.RemovePlace`).
- **P80 (fixed). The add box on My day says nothing when it can't add.** Type only "tomorrow at 3pm" and press Enter: nothing is added, the words stay in the box and no reason
  shows. The reason ("Say what the task is, as well as when.") is set and then wiped by the list being drawn again, and the same goes for any other reason the add box gives
  (`ProjectMyTodosPart.AddTodo`, `ProjectsViewModel.ShowMyTasks`). Shown.
- **P83 (fixed). A task half typed on a day of a project's Calendar tab is lost** when the tasks are listed again, by a tick or a sync. The other add boxes keep theirs. It also takes words as they
  are: "Call Sam at 3pm" gets no time there, as it does in every other add box (`CalendarCellRow`, `ProjectTimelinePart.AddOnDay`). Shown.
- **P84 (fixed). Editing a comment throws away the one being written.** Click Edit on an earlier comment with an answer half typed and the box is filled with the old comment; Cancel then empties it
  (`TaskDetail.EditComment`). Shown.
- **P85 (fixed). Adding someone who is already on a project makes a second contact.** Their name isn't offered, as they are on it, so typing it counts as someone new: Contacts gets another
  person of that name, and the project has both (`ProjectPeoplePart.IsNewContact`). Shown.
- **P86 (fixed). My day's Matrix leaves out your own to-dos** without saying so; only tasks in projects are in the boxes, while the list beside it has both (`ProjectsViewModel.ShowMyTasks`). Shown.
- **P87 (fixed). Small ones.** A template's preview shows no tasks that are under no heading, and shows tasks twice when two headings share a name (`ProjectGalleryPart.Preview`). The note on a
  sorted list says "until Group is Headings", while the menu calls it Sections (`OrderNote`). "Copied" for a sender's address shows in red when a problem was showing before it
  (`MailView.CopySenderAddress`).

#### Checked and fine

Repeating dates and coming back, headings and tasks dragged into order, what waits on what, templates with their subtasks and dates, moving tasks between projects and to My tasks with
Undo, giving a to-do to your partner, both-tick from both sides, comments, likes and the Inbox, the timeline, custom fields in either number style, sort and group, files on tasks,
reminders with snooze, half-typed words kept for each project, briefs, time zones on meetings, and the morning and Friday cards.

### Computer, third pass

Read: Files with its tabs, two panes, search, tags, power tools, copy queue and undo, the Open and Save box, reading files as text, the PDF page and filling in, the picture viewer
and its edits, Mark-up, screenshots, recording, the ruler, the colour picker, text from the screen, quick notes, the shortcuts from any program, and the calculator, passwords,
snippets, compare and duplicate files tools, with what each asks of Windows or a Mac.

#### Medium

- **C64 (fixed). A see-through picture put in a PDF comes out black.** A logo saved as a PNG with no background becomes a black block, as the picture is turned into a JPEG with nothing
  behind it (`PdfMaker.PictureAsPdf`). Making pictures smaller for the web fills white first; this doesn't. The same happens to a big see-through WebP that Claude or ChatGPT
  looks at (`PictureTools.FitForReading`). Shown for both.
- **C65 (fixed). A photo made into a PDF is a page 1.4 metres wide, and Make smaller hardly helps.** The page is one point for every pixel, so a 4032 by 3024 photo is 142 cm by 107 cm on
  paper. Next to A4 pages in one PDF it is enormous, and Make smaller at 110 dots an inch would draw it bigger than it was: a PDF of 2.6 MB came out at 2.1 MB, or "already about
  as small as it gets" (`PdfMaker.PictureAsPdf`, `PdfEdit.Smaller`). Pages as pictures makes one of 8400 by 6300. Shown.
- **C66 (fixed). Renaming or moving a folder breaks the other tabs that are in it.** A second tab (or the other pane) open in that folder, or in one below it, keeps the old address:
  "Couldn't read…" and an empty list, and Back leads to more of the same. Tags, Favourites and clients' folders do follow (`FilesViewModel.Followed`). Recent files forgets a
  file that was renamed, too. Shown for the tab.
- **C67 (fixed). Links to folders are followed as if they were folders of their own.** Some programs and most website projects keep links (junctions) inside a folder. Space used counts
  what they point to again, search finds the same file again and again, and a link that leads back up goes round until the path is too long: a folder with one file of 1 KB
  read as 81 KB with 81 finds, and copying it failed. Duplicate files and Compare already skip links (`FilesViewModel.FolderBytes`, `FileSearcher.Run`, `CopyJob`). Shown.
- **C68 (fixed). Compare says "The two files are the same" when they aren't.** Two files that differ in their line endings or in blank lines at the end read as the same, right after
  comparing their folders called them different. Worse, two CSVs in the Windows code page that differ only in an accented letter (René and Renè) are also "the same", as both
  letters are read as unknown (`FileComparer.Files`, `Text`; `TextCompare.Lines`). Files elsewhere in the app are already read in that code page since C49.
- **C69 (fixed). Dates in an Excel file reach Claude and ChatGPT as numbers.** 31 December 2026 is read out as 46387, so asking for "what's due this month" from a spreadsheet can't be
  answered, or is answered wrongly (`SheetText.Value` leaves out how the cell is shown).
- **C70 (fixed). Mail it in Files loses the files when another mail is being written.** It goes to Mail and shows the mail already open, without the files and without a word. Mark-up and
  recordings say "Another mail is being written" (`FilesViewModel.MailPicked`).

#### Low

- **C71 (fixed). Search in a folder that has gone says "Searching…" for ever** (a USB stick taken out, a folder deleted elsewhere): only a stopped search is caught
  (`FilesViewModel.RunSearch`). Shown.
- **C72 (fixed). Open with several picked** does nothing for folders, opens pictures in another program where one alone opens in Ignis, and adds nothing to Recent files
  (`FilesViewModel.OpenPicked`).
- **C73 (fixed). Screenshots and pictures from an iPhone or a Mac turn dull after a turn, flip, crop or resize**, when they are PNG or WebP: the note in the file that says which colours
  they were saved in is dropped. JPEGs keep it (`PictureTools.SaveInPlace`). Shown.
- **C74 (fixed). Ctrl+V in Files still pastes files copied in Ignis earlier**, after something else was copied since, such as a line of text. If they were cut, they move. Only files copied
  in another program replace them (`FilesView.PasteAsync`).
- **C75 (fixed). The Save box puts the file in the folder on screen, not the one picked.** Click a folder once, press Save, and the file lands beside the folder. In search results and
  Recent files the picked folder is used. An address typed as the name (C:\Quotes\plan.pdf) becomes one long name, "C Quotes plan.pdf" (`FilePickerViewModel.SaveFolder`,
  `FilePicking.SaveName`). The name was shown.
- **C76 (fixed). Rename several.** Taking all of a name out leaves a file called ".jpg" without a warning. A hidden file with the new name isn't seen until Rename fails. With the folder
  gone meanwhile, Rename does nothing (`BulkRename.Plan`, `FilesViewModel.StartBulkRename`).
- **C77 (fixed). Small ones.** A long copy says "About 1 hours left", and "About 60 minutes left" just before (shown). Pages typed as 1–3 with a long dash are refused, and 5-3 answers
  "Pick pages from 1 to 9" (shown). In January, files from last month group under "Older". A picture that can't be saved because it is locked or read-only leaves a second file
  ending in ".saving" beside it (`PictureTools.SaveInPlace`).

#### Checked and fine

The copy queue's order, Pause and tidying up, undo of moves and renames, tags that follow, folders that are slow to read, the details of a JPEG, form filling, Mark-up's saved and
unsaved, trimming a recording and one that ends by itself, one frozen screen at a time, shortcuts given back when Ignis closes, AltGr letters, pasting a snippet where the cursor
was, the calculator, passwords and how they leave the clipboard, and duplicates always keeping one copy.

### Tools, third pass

Read: Site check with its lookups and speed test, the site watch, the site crawler, DNS records, Is a domain free, the Browser and Page to PDF or picture with their Windows and Mac
sides, Domains and hosting, Colours, logos, favicons and the brand sheet, Social images, Smaller pictures, QR codes and Web helpers. Nothing here has changed since the second pass. The
invoice designer was read with Business. The browser itself only runs on Windows or a Mac, so its part was read, not run.

#### Medium

- **T42 (fixed). The speed test hardly says what would help any more.** Google moved most of its advice (big pictures, what holds the page up, caching) to a new shape, and only the old one
  is read (`SpeedReport.Parse` takes "opportunity" alone). In Google's present version only unused or untidied CSS and JavaScript, a slow server and redirects still come through, so a
  slow site with huge pictures can show no advice at all. Checked against that version's code, and shown with an answer of that shape.
- **T43 (fixed). Changing a domain can undo its renewal.** Open one in Domains and hosting, have it marked renewed on the other PC, then save a note: the old date goes back with it, so it is due again
  and can be invoiced again (`DomainsViewModel.SaveForm` writes every box, changed or not). Shown.
- **T44 (fixed). The crawler reports a picture without alt text on every page that has a Facebook pixel.** The pixel sits in a part only browsers without JavaScript see (`<noscript>`), and that is
  read as if it were on the page. The other way round, a picture that loads late (a blank stand-in, the real one in `data-src`) is skipped, so its missing alt text isn't
  reported (`HtmlFacts.Read`). Shown.

#### Low

- **T45 (fixed). Is a domain free checks another name than the one typed.** Letters with accents are dropped: "Môreson Bakkery" checks mresonbakkery, "Café Karoo" checks cafkaroo. A subdomain is
  run together: shop.karoocoffee.co.za checks shopkaroocoffee.co.za (`DomainAvailability.Label`). Shown.
- **T46 (fixed). Domains and hosting boxes.** One that renews every 3 or 5 years, as Claude and ChatGPT can add, turns into every year when anything on it is changed. With the date emptied
  it is saved as renewing today (`DomainsViewModel.Edit`, `SaveForm`). Shown.
- **T47 (fixed). Pages kept out of Google aren't always seen.** The crawler knows "noindex" on the page, not "none", which means the same (shown), nor the same request sent by the server beside
  the page (`X-Robots-Tag`).
- **T48 (fixed). The Browser.** With 12 tabs open, Open in new tab on a bookmark opens it over the page you are on. Words to search for, typed before a new tab's browser is up, are dropped and
  the line below says to type an address (`BrowserToolViewModel.Open`, `PageCaptureToolViewModel.Browse`). Shown.
- **T49 (fixed). DNS records.** Pick another kind, or type another domain or selector, while an answer is on its way, and the answer is shown as being about the new one: "exists, but has no MX
  record" when A was asked (`DnsToolViewModel.ShowDnsAnswer`, `AskMail`).
- **T50 (fixed). Contrast can say "4.5 to 1" and still fail "needs 4.5 to 1".** Grey #777777 on white is 4.48, which is rounded up for show (`ColourPalettes.Ratio`). Shown.
- **T51 (fixed). Smaller JavaScript can change what code does.** Two spaces inside a pattern that follows a bracket, as in `if (x) /a  b/.test(y)`, become one (`Minify.Js`). Shown.
- **T52 (fixed). Small ones.** "1 pages read". A certificate that ran out earlier today reads "0 days left". SPF that ends in "?all" or in nothing, which stops nobody, gets no remark. A page
  without a title takes the name of a drawing on it as its title (shown). A domain with a port (karoo.co.za:8080) is refused in DNS records.

#### Checked and fine

Which DNS service is asked when one fails, IPv6 and www-only sites, a PC that is offline, crawls stopped half way, links that go to apps, robots.txt behind a redirect, the crawler's
spreadsheet, tabs closing and opening again, sign-in windows, downloads, passwords and clearing them, pictures of long pages, favicons and the logo pack, colours read from SVGs, brand sheets
that fail leaving the old one alone, social crops, smaller CSS, the JSON tidier, campaign links and Wi-Fi codes.

### Settings, third pass

Read: every part of the Settings page, account, two-factor and recovery, backups and restoring, sharing settings between the two PCs, sync itself, the space on the server, licences, the
setup guide, connecting Claude and ChatGPT, spelling, shortcuts, and all of the sync server's own code. Apart from sync's records, nothing here has changed since the second pass.

#### Medium

- **S49 (fixed). Renaming a diary throws its set-up away.** The diaries are one box of names, and a changed name counts as a new diary: "Thandi" to "Thandi M" loses its colour, its Google
  calendar and its Family mark. Often it gets another key too, so its entries belong to a diary that no longer exists, and family entries then count as work ones, in the summaries
  as well. Taking a name out does the same, with no question and no Undo (`BusinessDiaries.Read`, `SettingsDiariesViewModel.Save`). Shown.
- **S50 (fixed). On a slow line a PC may never finish syncing.** Each request gets 30 seconds, but one can carry about 5 MB up or 8 MB down, which needs a line of about 1.5 Mbit/s up. Slower
  than that it stops, says the server can't be reached, and the same lot goes again for ever. The phone was given smaller pages and three minutes; the PC wasn't
  (`AccountClient.Wait`, `PullWait`, `SyncService.Batches`). Mostly files on tasks and in chat, and a new PC's first sync.

#### Low

- **S51 (fixed). An unlocked backup can't be called off.** After Unlock backup only Restart and restore is left, no Cancel. Opened again later, Settings doesn't say one is waiting, and the next
  ordinary start puts the old data back. The work done meanwhile is kept, but only in the "before-restore" folder. Picking another file and then Cancel leaves the first one waiting
  too (`SettingsViewModel.Restore`, `CancelRestore`; `Backups.HasPending` is never asked).
- **S52 (fixed). Connecting Xero can't be stopped.** Close the browser instead of signing in and Connect Xero stays grey for five minutes; Google has Stop waiting. A setting that arrives from the
  other PC meanwhile also changes "Finish signing in" to "Not connected" (`SettingsViewModel.LoadShared`, `UpdateXeroStatus`).
- **S53 (fixed). The setup guide.** Its first step says to type the invite code, also for someone who chose to sign in or make a new account. The ChatGPT step says the tunnel is running as soon
  as Connect was clicked, even when it failed (`SetupGuide`, `MainWelcomePart.IsDone`).
- **S54 (fixed). Small ones.** Colours on screen aren't read again when the other PC changes them. The dots beside the people in the workspace stay as they were when the page opened. "One change
  went to your partner" also counts your status and what goes to your own phone. A Xero sign-in that has lapsed only goes to the log when a company's organisations are read
  (`CompanyBillingEdit.ReadOrganisations`).

#### Checked and fine

Signing in, wrong tries and their lock, recovery key and codes, sign-ins renewed by two parts of the app at once, a lost answer from the server, invites, taking someone out, numbers from the
server, a full server, a server put back from its backup, settings changed on both PCs, what a backup holds and which are kept, a restore cut off part way, clearing old files, the
tunnel's download and its check, a company's Billing open while settings change, typed boxes kept, VAT, the price list and own fields.

### The shell, third pass

Read: the window, tabs, pages beside each other and in windows of their own, the menus, looks and colours, Overview, search, chat, reminders and notes, tasks on the calendar, updates,
closing, the screen tools, picking and copying text, the formatted text box, the database and its upgrades, background jobs, the Friday, morning and month-end runs, and everything
Claude and ChatGPT can do, the connector included. Controls not changed since the second pass, and the demo data, weren't read again.

#### Medium

- **X88 (fixed). Some tabs and windows can't be closed.** Settings always says it holds work, so a second Settings tab answers "This tab has work open" for good, its own window comes back as a
  tab when you close it, and Settings beside another page can't be closed. Clients and Projects do the same as soon as one is open, even if you only looked at it: close a client's
  own window and it jumps back into the main one (`SettingsViewModel.HoldsWork`, `ClientsViewModel`, `ProjectsViewModel`; the editors of quotes, invoices and recurring ones look the
  same). Shown.
- **X89 (fixed). Undo of a deleted quote, invoice, client or contact keeps syncing for ever.** The mark that it was deleted isn't taken away when it is put back, so every sync sends either the
  record or its deletion, in turn. A PC or phone that signs in at the wrong moment doesn't get it, and the other PC can lose it until the next sync
  (`LocalStore.Save`, `SaveClient`, `SaveContact`; bills, recurring invoices and money do it right). Shown.
- **X90 (fixed). Claude and ChatGPT can lose a line's discount.** Discount and item code are kept only for a line that stays in the same place, so taking out or adding a line above it drops
  them without a word, and the total goes up (`AssistantDocuments.KeepExtras`). The tool tells them it is kept. Shown.
- **X91 (fixed). Overview: click another appointment, or Add, while one is half typed** and what was typed is gone, with no question (`OverviewDiaryPart.Edit`, `Add`). Shown.
- **X92 (fixed). Search doesn't find projects or their tasks,** only your own to-dos (`QuickSearchViewModel.Show`). Shown.

#### Low

- **X93 (fixed). Claude and ChatGPT get some times two hours early:** when a note was changed, comments, status updates and what waits to be confirmed are given in UTC
  (`AssistantBusiness`, `AssistantPlanner`, `AssistantPa`). Mail times in triage are in the sender's time zone. The note is shown, the rest read.
- **X94 (fixed). "1 quote or invoice is waiting for your approval", once dismissed, stays away for over a year** whatever comes in later (with two waiting it does show), as the line isn't about a particular one. The same goes for
  "more clients are due a statement" (`MorningSummary.IsDismissed`). Shown for approvals.
- **X95 (fixed). The figures on the menu add dollars to rand:** R 1 000 and $500 owed reads "R 1 500 owed", and only dollars reads "R 500 owed" (`MenuFigures.For`). Shown.
- **X96 (fixed). Overview's lists leave out the number of an invoice in Xero** and give only the client's name (`BusinessCards.DocumentTitle`). Shown.
- **X97 (fixed). Colours by kind guess wrong.** "Staff training", "Trainee interview" and "Constraints review" count as Travel, "Butterfly garden quote" too, and "Long term plan" as School
  (`EventKinds.Guess`). Shown.
- **X98 (fixed). A statement leaves out what is owed in Xero when Xero is signed out,** without saying so, if the client also owes on invoices made in Ignis (`Statementing.DraftAsync`).
- **X99 (fixed). A reminder for a meeting stays on screen** after the meeting is moved or taken out, and all reminder cards stay when reminders are switched off (`MainRemindersPart.Remind`).
- **X100 (fixed). Search can jump to another mail.** Of two mails with the same subject, the one you picked changes to the first when more results come in (`QuickSearchViewModel.Refresh`).
- **X101 (fixed). Small ones.** Closing while a recording fails with anything but a file error stops the close, with no clear message (`FinishRecordingBeforeClose`). An assistant that proposes to
  move a late meeting past midnight, without giving an end, is told the end is before the start (`AssistantPa.ProposeMove`; X81 fixed the other way in). An assistant searching mail by
  client doesn't know the client's trading name (`AssistantTools.SearchAsync`). The scheduled mail of a mailbox you took off is said to be "no longer in Drafts" (`MailCheck.SendScheduled`).

#### Checked and fine

Tabs coming back after a restart, dragging the split, the order of the side menu, shortcuts, one copy of Ignis at a time, start-up and crashes, a damaged data file, upgrades of the database,
backups, updates, looks, palettes and movement, picking and copying text, the formatted text box with its undo, paste and spelling, dates, dragging rows, pane and column widths, chat and
stickers, mail kept until it is sent, copied passwords cleared, the timer, invites put in Google and taken out again, attachments and folders assistants may reach, mail rules and folders
made by assistants and putting those back.

### The phone app, third pass

Read: every screen's logic, the mail list, swiping, reading, writing and sending later, snoozing, tasks and the calendar with their changes to the PC, quotes and invoices, the lock,
signing in, notifications, reminders, widgets, sharing to Ignis, and the parts only Android has. Screen layouts were read only where a find pointed to one. The other bug run (pull request
532) had already been over most of it. Nothing was tried on a real phone.

#### Medium

- **X102 (fixed). A half-typed task or appointment is lost.** Press Back, or tap a mail notification or a widget, and it is gone with no question. A quote asks first and a mail goes to Drafts
  (`TaskEditViewModel`, `EntryEditViewModel`: no `TakesBack` or `Closed`). Shown.
- **X103 (fixed). Send later, then Back while it is still saving.** The mail ends up in Drafts twice, one of them set to go, and when it is done it closes the screen you are on by then, whatever
  that is. X60 fixed this for the other buttons (`ComposeViewModel.SendAt`). Shown.
- **X104 (fixed). Someone who works on two PCs, both used once to put Ignis on a phone.** The server keeps one copy of your tasks, calendar and mailboxes, and each PC locks it with its own key,
  so the last one to send wins. The phone misses changes from its own PC, and one that signs in just then says it can't open your tasks, though signing in again won't help
  (`SyncService.OutgoingMyWork`, and the PC's answers to the phone too).

#### Low

- **X105 (fixed). Write in All inboxes sends from the first mailbox,** even when that is the one for invoices. The widget, a shared item and the PC pick the everyday one
  (`MailListViewModel.Write`). Shown.
- **X106 (fixed). Two mails set for later that come due with Ignis open:** only the last note is seen, for a few seconds. One that wasn't sent can go unnoticed, as it isn't kept to say again
  like other mail that didn't go (`PhoneShell.CatchUpAsync`). Shown.
- **X107 (fixed). Changing an appointment on the phone sends all of it to Google,** where the PC sends only what changed. A title or notes changed in Google since the PC last looked are put back
  (`GoogleDiaries.Phone.cs` `ChangeAsync`).
- **X108 (fixed). While Xero can't be reached, everything asked on the phone after it waits too,** ticked tasks and appointments included (`PhoneChangesTaker.ApplyAsync`).
- **X109 (fixed). Small ones.** Done on a reminder while Ignis is open leaves the task on My day until the list is read again (`ReminderDone`). The unread widget counts only the newest 200 mails
  of each inbox (`PhoneWidgets.Mail`).

#### Checked and fine

Opening from a notification, a widget or another app, Back and the tabs, archiving, moving and undoing several mails at once, picking, filters, sorting and search, conversations, mails that
don't go and drafts kept while Ignis is out of sight, snoozing, the lock and the recent apps picture, numbers and PDFs of invoices, invoices through Xero, signing out with work not sent yet,
mailboxes coming from the PC, reminders after a restart or in another time zone, updates, swiping against scrolling, and moving between screens.

### The side menu and the dock

Read: the side menu in its three widths (names, icons, tucked away) and Planner's list in it, the dock, its pop-up lists and what sits beside it, the whole menu behind More, the rules in
Core, and the styles. The side menu was also clicked through in the real window. Both were held against the tabs across the top, to see what those offer that these don't.

#### Medium

- **X110 (fixed). A group on the side menu doesn't fold.** Clicking MAIL, PLANNER or another heading did nothing, though it has an arrow and a hand for a pointer. Only its right-click
  menu folded it. Lost when the side menu came back (`MainWindow.Side.cs`). Shown.
- **X111 (fixed). In a window narrower than 900 the button that folds the side menu, and Ctrl+B, do nothing** on two presses out of three: the icons show because the window is narrow, and the
  press only changed what was saved (`Sidebar.Toggle`). Shown.
- **X112 (fixed). Back from Planner's list, then Planner again: the list doesn't come back,** and until then nothing on the menu is marked as the page you are on. Shown.
- **X113 (fixed). A tool on the side menu (Calculator, say) opens on one click and not on the next.** Shown.
- **X114 (fixed). Changing the dock throws away what isn't showing on it just then:** a page you took off the menu, or one of a feature that is switched off, is gone from the dock for good
  once anything on it is moved, added or taken off (`MainMenuPart.DockNow`).
- **X115 (fixed). A full dock is wider than a small window,** so its ends, Back and More with them, are cut off (`DockView`).
- **X116 (fixed). With the dock alone there is no bell, no Browser, no "Update to ...: restart" and no version or Check for updates,** as all of those sit by the tabs across the top.

#### Low

- **X117 (fixed). What the tabs offer and the side menu doesn't:** the Browser, and every page (Ctrl+M) as something to click. With no tabs, a tool that isn't pinned could only be found with
  search, as the pages with everything in Business, Computer and Tools open from the tabs alone. The dock by itself had the same gap.
- **X118 (fixed). "Update to ...: restart" isn't there while the side menu is folded to icons.**
- **X119 (fixed). Counts go missing.** Unread mail isn't seen once Mail is folded, nor on a group's icon or in its list; what is new in Inbox isn't on Planner; on the dock neither a group nor
  Planner has a count.
- **X120 (fixed). The side menu can't be put in order by dragging,** as the dock and the whole menu can. Lost with X110.
- **X121 (fixed). Move up and Move down that seem to do nothing:** My pages had to pass each of Planner's hidden pages to get above Planner, and in Planner's own list a page could be moved to
  where it still shows in the same place.
- **X122 (fixed). WORK and PLAN in Planner's list look as if they fold, and don't.**
- **X123 (fixed). Inbox is in Planner's list with nobody to share with.** The tabs leave it out until there is.
- **X124 (fixed). A list on the dock can be old:** a project made or renamed while the page stays the same isn't in Planner's list until you go to another page.
- **X125 (fixed). Small ones.** Ctrl+click and middle click do nothing on Planner, nor in a group's list by its icon. The arrow keys open each page, and each tool, they pass. A heading stays
  when nothing under it is on the menu. In a low window Settings is out of sight with nothing to say the list goes on. The whole menu stays open over a page opened with a shortcut. Tips still say "sidebar".
- **X126 (fixed). Words on the side menu that can't be read.** The Planner heading with its arrow, above Planner's list, and the Back arrow among the icons while there is nothing to go back to, are black on the dark menu. So is Back on the dock, when the dock is the only menu.
  `src/Webignite.Desktop/Styles/SideMenu.axaml`, `src/Webignite.Desktop/Views/DockView.axaml`

#### Checked and fine

What is saved of the side menu and the dock and read back, an older PC's menu carried over, Overview first and Settings always there, taking pages off and putting them back, features and the
assistant tools switched on and off, the running timer, chat, sync and search on the side menu, opening beside or in a new window from the dock, the dock floating over the page, and which
things sit beside it.

### Running the tests on a PC Ignis is used on

Found on 2 January 2027, when the tests were run on the laptop for the first time. GitHub's computers have nothing of anybody's on them, so none of it showed there.

- **X127 (fixed). The app's tests use what is really on the PC.** They saved a test password over the real backup password in Credential Manager, put 14 test backups in the real OneDrive folder, left a made-up
  mailbox's password behind and wrote to the real log. Eight failed because they saw the real sign-ins, and one because it searched the real client folders.
  `src/Webignite.Data/OwnPlaces.cs`, `tests/ThrowawayPc.cs`, `tests/Webignite.Desktop.Tests/ThrowawayPcTests.cs`
- **X128 (fixed). Searching stops on a file with one odd character in it.** Looking inside files breaks off with an error when the words found sit next to the character U+FFFE, which .NET won't take accents off.
  `src/Webignite.Core/Writing/PlainText.cs`
- **X129 (fixed). Two tests only pass on some PCs.** One needs the PC to be on UK time, the other needs Windows' permission to make links.
- **X130 (fixed). A line that goes down part way through the sync server's answer** is shown as an unexpected error, not as "Couldn't reach the sync server".
  `src/Webignite.Services/AccountClient.cs`
