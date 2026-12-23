# Bug review, section by section

A read through the code for bugs, one section of the app at a time. Investigation only: nothing here is fixed yet.
Each finding was found by reading the code and was not reproduced in the running app, unless it says so.
"Plausible" means the code allows it but one link in the chain was not traced.

Sections: Business (done), Mail, Planner, Computer, Tools, Settings, the shell and what runs across pages.

## Business

Read: quote and invoice rules, the document editor, numbering, deposits, payments, emailing, the Xero client and its
drafts, sending, voids, credit notes and payments, the payment, document and client watches, the books and the
Books tab, retainers, renewals, recurring costs, the bank statement import and its matching, the Money page, supplier
bills and the bill PDF reader, receipts, cards and shops, Reports, Expected, Studio, the quotes and invoices list,
the spreadsheet import, statements and reminders, and the whole client page.

### Serious

- **B1. Removing a payment on the Money page leaves the invoice paid.** `MoneyViewModel.cs` `Delete` removes the money
  entry only. There is no way to take a wrong payment off an invoice made in Ignis.
- **B2. Changing the customer on a draft keeps the old customer's email and address.** The editor only swaps the name
  (`DocumentEditorViewModel.Build`). The PDF prints the old address (`DocumentSheets.Addressed`), and the mail's To
  falls back to the old email when the new client has none (`OwnDocumentMail.AddressFor`). Happens on a copy of, or a
  draft from an assistant, Xero or a spreadsheet that carries an address or email.

### Medium

- **B3. A payment reversed in Xero is never noticed.** Settled invoices are not checked again
  (`Receivables.NeedsChecking`). For invoices made in Xero the amounts refresh but it still says Paid
  (`XeroDocumentWatch`, `Settled = fresh.Settled ?? current.Settled`). A quote marked accepted never becomes Invoiced.
- **B4. Deleting the newest invoice frees its number** when not signed in to the sync server
  (`OwnInvoicing.NextNumber` is the highest still in the list plus one). The delete tip says it isn't used again.
- **B5. Renaming a client strands their retainers and credit held.** Both go by name (`Retainer.ClientName`,
  `ClientCredit.Held`); the page only warns about quotes and invoices.
- **B6. A deleted client comes back from Xero** if it was made by hand and linked to a Xero contact later.
  `XeroClientWatch` only skips ids of the form `xc-…`.
- **B7. Removing a paid bill's expense on the Money page leaves the bill paid.** Same cause as B1.
- **B8. A zero-rated client on a VAT registered company gets VAT in Xero.** The tax type sent comes from the company
  alone (`CompanyBilling.XeroTaxType`). Ignis then reports a mismatch. Not Webignite itself.
- **B9. Books count VAT as income for a VAT registered company.** `Postings.Income` posts the invoice total. Not
  Webignite itself.
- **B10. Reports and the income projection ignore the company picked.** The Month tab follows it
  (`ReportsViewModel.Refresh`, `MoneyViewModel.UpdateIncome`). Only with more than one company.

- **B27. Personal spends on a card are booked as business expenses.** A spend marked Personal goes to account 6900
  in the books (`ChartOfAccounts.ForExpenseCategory`) and counts in the Money page's and Reports' expenses, though the
  personal sheet treats it as money to be paid back.

### Low

- **B28.** A bank line is matched to an invoice, and ticked as sure, when the invoice number appears anywhere in its
  words (`BankMatching.Suggest`). With numbers of different lengths, "INV123" in the line also matches INV-12.
  Plausible; padded numbers like INV-0012 are safe.
- **B29.** The books have no opening balances: the bank account in the balance sheet is only the money in and out
  since Ignis was first used.
- **B30.** Refunds on a card statement are left out when it is brought in (`Cards.FromStatement` takes money out
  only), so a card's spending and budgets read too high.
- **B31.** Adding a receipt to an expense saves the copy of the expense the row was showing
  (`MoneyViewModel.AddReceipt`), which undoes a change made to it meanwhile.
- **B32.** Unlinking a person on the client page takes them off as contact person and as who gets invoices, with no
  Undo.
- **B11.** Two companies without number prefixes can issue the same number; the clash warning shows when all
  companies are listed together. Plausible.
- **B12.** Creating a draft in Xero saves the whole record at each step (`XeroDraftsFor` passes `Documents.Put`), so a
  change made in those seconds is lost.
- **B13.** Bank CSV rows that can't be read are skipped silently (`BankStatements.ReadCsv`): amounts in brackets, a
  trailing minus, unlisted date formats.
- **B14.** Unticked "Maybe" bank lines are marked seen and never offered again (`MoneyViewModel.AddBankLines`).
- **B15.** An invoice reopened after sync keeps its old paid date (`OwnInvoicing.Settle`).
- **B16.** Monthly renewals on the 29th to 31st drift to the 28th for good (`RenewalRules.Renewed`).
- **B17.** Correcting a renewal's date after its invoice was drafted makes a second draft (`InvoiceKey` holds the
  date).
- **B18.** Renewed has no Undo: the date moves on and an expense is added.
- **B19.** "Invoiced this year" counts a deposit twice on the client page and in Studio (`ClientMoney`, `StudioMap`).
  Studio also uses a rolling 12 months and includes Xero drafts.
- **B20.** Studio shows "Work under way" for as long as an old quote was never answered, expired or not.
- **B21.** "Tax year so far" on Reports includes entries dated in the future.
- **B22.** A statement can list an invoice twice: one taken over from Xero that Xero still has as approved, with Xero
  switched back on (`Statementing.DraftAsync`). Plausible.
- **B23.** The spreadsheet import keeps a Total that differs from the lines, with no tax or discount to explain it
  (`DocumentImport.Build`).
- **B24.** The retainer editor saves the copy it opened, so a pause made meanwhile is undone.
- **B25.** Renewal expenses and new bank lines carry no company, so they show under every company.

### Needs a test against Xero

- **B26.** A draft Xero turned down is sent again under the same idempotency key (`<id>-document`) with a changed
  body.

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

- **M1. The mailbox password can go out unencrypted.** Connections use `SecureSocketOptions.Auto`
  (`MailService.cs`), which on ports 143 and 587 uses STARTTLS only when the server offers it. A server that doesn't
  offer it, or a network that strips the offer, gets the sign-in in clear text. Nothing insists on encryption.
- **M2. Conversations join on subject alone.** `MailThreads.Group` puts any mail whose subject starts with Re: or
  Fwd: with other mail of the same subject in that mailbox, whoever it is from and however far apart. "Re: Invoice"
  from two clients becomes one conversation. Deleting or archiving the row takes both, and opening it marks every
  unread mail in it as read (`MailViewModel.ShowInThread`).
- **M3. Delete in Trash removes mail for good with no question and no Undo** (`MailService.DeleteAsync`,
  `MailViewModel.DeleteMail`). The Delete and Backspace keys do it straight away.
- **M4. A mail set to send later tells the recipient an assistant drafted it.** The draft is sent as stored
  (`MailCheck.SendScheduled`), and a draft from Claude or ChatGPT saved in the editor carries
  `X-Webignite-Drafted-By` and `X-Webignite-Edited` headers. A mail sent straight away does not carry them.

- **M15. Undo after deleting a contact doesn't put their roles back.** Deleting a person takes them off their client
  as contact person and as who gets quotes, invoices and statements (`ContactService.Forget`). Undo saves the person
  again (`Restore`) but the client no longer points at them, so invoices go to whatever address is left.

- **M18. Attachments sent inline don't show.** The reader lists `message.Attachments` (`MailReader.Attachments`),
  which leaves out parts marked inline. Apple Mail and phones often send PDFs and pictures that way, so a proof of
  payment can arrive with no attachment to open.
- **M19. Money sorting can move a client's mail out of the inbox.** `MoneyMail.Spot` goes by words in the subject
  ("invoice", "statement", "payment received") and does not look at whether the sender is a client. A client's
  "Question about my invoice" with no number of ours in it goes to Supplier invoices, unread.
- **M20. Search only finds mail already on this PC**, and only by subject, people and the first line
  (`LocalStore.SearchMail`). That is the newest 300 of Inbox, Sent and Drafts, plus folders that were opened and
  older mail that was loaded. Nothing is asked of the server. The client page's mail, keep in touch and the nudges
  have the same limit.

### Low

- **M21.** A nudge for "no reply" shows when the reply was deleted (Trash is skipped) or sits in a folder this PC
  hasn't read (`MailWaiting.Find`).
- **M22.** Taking an email address off the person who gets invoices, or changing it, leaves the old address on the
  client (`ContactRules.Mirror`, `WithFirst`), where it is still the fallback for invoices and is still mailed from
  the client page.
- **M23.** Run now on the rules page moves up to 5 000 mails in the open folder with no preview and no Undo
  (`MailRulesPart.RunRulesNow`).
- **M24.** Removing a folder from the page doesn't check for rules that move mail into it (the assistant tool
  does). Renaming one updates this PC's rules, but not the other PC's rules, snoozed mail's way back or the money
  folders' names.
- **M25.** Groups and categories are kept as keywords on the mail server. A server that doesn't keep keywords
  drops them at the next check, and Sort into groups then sorts the same mail again. Plausible.
- **M26.** A brief from a conversation summary is addressed to the first contact whose name starts with the
  person's name (`ThreadSummaryCard.DraftBrief`).
- **M27.** The new-mail watch keeps a mailbox's old server settings until Ignis restarts (`MailWatch.Keep`).
- **M16.** Contact and bank files are read as UTF-8 only, so a CSV saved by Excel or Outlook in the Windows code page
  comes in with accented names garbled (`ContactsViewModel.ImportAsync`, `MoneyViewModel.StartBankAsync`).
- **M17.** Changing a mailbox's address keeps its id, so rules, snoozed mail and cached folders of the old mailbox
  stay attached to the new one until each folder is read again (`MailSetupViewModel.Build`).
- **M5.** Snooze and send later are kept per PC (`mail-snooze`, `mail-send-later` are not shared settings). Mail
  snoozed on one PC stays in the Snoozed folder until that PC is open again, and Ignis hides that folder, so on the
  other PC the mail can't be seen at all. Send later says so; snooze does not.
- **M6.** A snoozed mail whose folder was renamed or removed can never come back: the move fails at every check and
  is only written to the log (`MailCheck.WakeSnoozed`).
- **M7.** A mail moved back into the inbox long after it arrived (more than 500 arrivals ago) has the rules run on
  it again, so it can jump straight back out (`MailRules.Arrived`, `NotRunOn`).
- **M8.** A sender rule matches part of an address: a rule for `ann@x.co.za` also takes `joann@x.co.za`.
- **M9.** "Not sent: the connection dropped while sending, so it may or may not have gone" starts by saying it
  wasn't sent (`ComposeViewModel.Deliver` catches `MailMayHaveGoneException` with the others). A quote or invoice
  mail that did go is then not marked emailed.
- **M10.** A mail waiting out the Undo seconds is held in memory only; a crash in that time loses it.
- **M11.** A reply saved to Drafts and opened again has its quoted mail as plain text, and sending it no longer
  marks the original answered.
- **M12.** Every reply and forward carries an `X-Webignite-Quote` header to the recipient. Harmless, but it is the
  app's own bookkeeping.
- **M13.** Servers that keep sent mail themselves (Outlook.com, Microsoft 365) get a second copy in Sent, as Ignis
  always adds one. Plausible; depends on the provider.
- **M14.** A mail that can't be parsed throws something other than `MailException` in the reader, so it shows as an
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

- **P1. Chase and "finish the draft" to-dos stay open after the work is done.** They are ticked off only when a
  reminder mail goes or Xero says paid (`LocalStore.TickOffChasing` callers). Recording a payment on an invoice made
  in Ignis, the bank import, a void, accepting a quote, or finishing or deleting the draft leaves "Chase overdue
  INV-0012" on the list.
- **P2. Undo of a deleted comment or project message doesn't survive sync.** Deleting sets the deleted mark without
  moving the changed time, and Undo clears the mark with the old changed time (`ProjectService.DeleteComment`,
  `RestoreComment`, `DeleteMessage`, `RestoreMessage`). Once the delete has reached the sync server, the merge
  deletes it again (`RecordMerge.Deleted`). Tasks, headings and projects are put back properly.
- **P3. Google entries that run over several days show on the first day only.** An event has one date
  (`GoogleEvents.Read`). A week of leave shows on day one, Find a time offers the other days as free, and a
  proposal that moves such a meeting sends it back to Google as a one-day entry (`GoogleEvents.Patch`).
- **P4. A forgotten timer keeps up to 16 hours without asking.** Stopping a timer left running overnight or over a
  weekend saves 16 hours on the day it started (`TimeRules.Stop`), ready to be invoiced.
- **P5. Invites in mail are only half handled.** A cancellation is offered as an invite to add, a repeating invite
  adds its first date only, the organiser gets no accept or decline, and the entry is kept in Ignis on this PC only,
  not in Google (`MeetingInvites.FromCalendar`, `MailReaderViewModel.AddMeeting`).

- **P15. Small, Medium and Large on a widget's size menu do nothing.** The menu calls `MyPagesViewModel.ResizeTo`,
  which only acts while a drag is under way (`BeginArranging` sets the page it works from, and the menu never calls
  it). Dragging a corner still sizes a widget. My pages and Overview's widgets both.
- **P17. Notes changed in the Tasks drawer are lost on a task whose description has formatting.** The drawer saves
  the plain notes only (`DrawerTaskEditor.Save`); the task pane shows the formatted copy, which is left as it was
  (`RichNotes.Read` prefers it). The drawer then shows one text and the task another.

### Low

- **P6.** Undo after moving a task to another project brings it back loose at the bottom: its heading, its parent
  task and what it waited on are not put back (`TaskMoving.ToProject`, `ProjectService.MoveTask`).
- **P7.** Find a time skips a whole day for any all-day entry, a birthday or "Renews: domain" included, ignores
  entries added on the Calendar page (they have no diary), and knows no public holidays (`FindTime.Find`).
- **P8.** Find a time lists the times in the mail in the PC's time zone but matches the reply against the diaries'
  zone, so "Thursday at 10" picks nothing, or the wrong one, when the two differ (`FindTime.Picked`).
- **P9.** Book this without Google connected puts the meeting in the diary and says so, but no invitation goes,
  though the mail said one would (`GoogleDiaries.AddAsync`).
- **P10.** The Planner inbox looks back to the day it was first used and keeps 3 000 read marks. Past that, old
  items turn unread again and Mark all read can't clear them (`InboxRules.Keep`, `InboxService.Items`).
- **P11.** Entries added on the Calendar page, to-dos and time stay on the PC they were made on. This is the
  documented design, but nothing on those pages says so.
- **P12.** A meeting at a time the clocks skip (the hour lost when they go forward) throws when shown in the other
  time zone (`Diaries.InMyTime`). Plausible.
- **P13.** Taking back a booking whose Google entry was already deleted there fails and leaves it in Ignis until
  the next read (`GoogleDiaries.RemoveAsync`).
- **P14.** A person who didn't make a shared project and unticks Shared loses it from their own PC at the next
  sync, while its maker keeps it (`SyncService`, "taken back"). Plausible; nothing was traced on what the page says.

- **P16.** Time started from a task goes under the client only. The projects on the Time page are the client's own
  list, with their rates (`TimeRates`), and Planner projects aren't linked to them, so the project is named in the
  timer's note but a per-project rate is never used for it (`ProjectsViewModel.StartTimer`).
- **P18.** A due date changed anywhere but the task pane (the list's Due cell, the timeline, the project's calendar,
  the right-click Due menu, the Tasks drawer, a My tasks widget) leaves a monthly "by weekday" repeat on its old
  weekday, so the label and the next date follow the old pattern (`TaskRow.OnDueChanged`, `ProjectTimeline.Shift`,
  `TaskMenus.Due`). Clearing the date from the list's cell also leaves the task's time on it.
- **P19.** In the task pane, emptying the title while the description is also being edited drops the description
  edit when the pane closes (`TaskDetail.SaveTyped` stops at the empty title).
- **P20.** Editing a comment that can't be saved (too long, or deleted meanwhile on the other PC) clears what was
  typed and says nothing (`TaskDetail.PostComment`).
- **P21.** A comment or project message written by the partner's Claude or ChatGPT counts as mine, so I can edit or
  delete it (`LoadFeed`, `ProjectMessagesPart.ListMessages`: any assistant author).
- **P22.** A task added while the list is filtered by who it's for or by company disappears at once: only the
  priority and tag filters are put on the new task (`AddTask`, `AddOnDay`).
- **P23.** Save as template replaces a template of the same name without asking and with no Undo
  (`ProjectsViewModel.SaveAsTemplate`).
- **P24.** Deleting a task or project leaves its attached files in the data folder for good; nothing clears them
  once Undo has passed.
- **P25.** Quick add drops what a to-do can't hold without saying so. With no project named, "Call Sam at 3pm
  @Jaco !high" becomes my own to-do titled "Call Sam at 15:00": the time is words in the title, not the to-do's
  time, so there is no reminder, and the person and priority are dropped (`TypedTasks.Add`,
  `TaskTyping.TitleWithoutProject`).
- **P26.** Write on a Client or client Mail widget puts a client with two addresses in To as one address, which
  isn't valid. The client page splits them (`ClientBody.Write`, `MailBody.Write` against `Recipients.Parse`).
- **P27.** Monday's agenda draft (Lists) is addressed to the first contact whose name starts with the person's name,
  so "Sam" also matches "Samantha Jones" (`BriefDrafts.Open`). The update to one person matches the name properly.
- **P28.** Half-typed lines are dropped without warning: a line being written in the diary when the page turns, a
  day's add line in the week view when it refreshes, and a new task or an edit in the Tasks drawer when a click
  lands outside it.
- **P29.** Board cards can't be dragged to another column while the List is grouped by due date, assignee or
  priority, though the Board itself is never grouped. A note says dragging is off, but not why it applies there.
- **P30.** Undo of "No date" on a to-do in the Tasks drawer puts the day back but not its time
  (`TasksDrawerPart.SetDue`).
- **P31.** A to-do added or ticked on a diary page doesn't tell My day or the Tasks drawer, and the tick has no
  Undo, unlike everywhere else (`DiaryPageViewModel.AddTodo`, `Tick`). Plausible.
- **P32.** A renewal on a diary page can't be opened: the code to open it is there, but renewals aren't on the list
  of things that open (`AgendaLinks.HasLink`).
- **P33.** An entry added at 23:00 or later on the Calendar page or in the diary ends an hour on, past midnight,
  which is stored as an end before its start (`CalendarViewModel.AddEvent`, `DiaryPageViewModel.AddAt`). Plausible
  effect on Find a time.
- **P34.** A project's links are checked when typed, not when opened: the stored address is handed to Windows as it
  is (`LinkRow.Open`, `AppServices.OpenInBrowser`). It only matters if a bad one arrives by sync from the other
  PC. Hardening.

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
