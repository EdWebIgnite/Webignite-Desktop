# Webignite Desktop: where we are (handover, 27 Nov 2026, evening)

For the next working session. Read this with `CLAUDE.md` (the house rules), `docs/architecture.md` (the map of the app, kept up to date in every PR) and `docs/adding-things.md` (recipes).

## Who and how we work

- Eddie owns Webignite (Pty) Ltd, a South African web studio. His partner Jaco also uses the app. Eddie's sister is an accountant and does the books.
- Standing rules from Eddie:
  - One PR per step. Merge it as soon as CI is green, then start the next item without asking.
  - Send before and after screenshots of UI changes.
  - Plain South African English, short and to the point, no em dashes, no AI-sounding writing.
  - Ask before answering when something is unclear. When guiding a setup, give exact steps.
- Security, not negotiable:
  - Invoice and quote mail goes only from the app's own mailbox, never through Xero's email.
  - No bank details or other secrets in the repo (it is public).
  - Claude and ChatGPT only ever draft or suggest. They never approve, send, delete, or confirm client changes.
- Webignite is not VAT registered. SA tax year: 1 March to end of February.

## Commands

```bash
export PATH=$HOME/.dotnet:$PATH
dotnet build Webignite.slnx
dotnet test --solution Webignite.slnx --no-build
timeout 1500 dotnet run --project tools/Snapshot --no-build -- /tmp/claude-0/snapN > /tmp/claude-0/snapN.log 2>&1
dotnet run --project tools/Measure --no-build
```

- Snapshot: grep the log for `^FAIL`, `check(s) failed` and `Unhandled`.
- Measure limits are in `tools/Measure/limits.json`. CI fails on them, so run it before pushing anything that touches styles or animations. A style that matches every control once leaked memory (see #353).
- Don't rebuild while a snapshot run is going: it uses the built files.

## The big goal: move off Xero and QuickBooks

Eddie wants the app to be the business's own accounting, simple for him and complete enough for his sister. Xero keeps running alongside until he decides to switch. The guiding rule: do a thing once, in one place, and everything else follows.

The plan:

1. Done: invoicing in Webignite (steps 1 and 2 below).
2. Done: project name and your own fields on quotes and invoices.
3. Done: the client page as the hub.
4. Done: expenses with receipts, supplier bills kept here. Still to come: bills and money entries going between the two PCs.
5. Done (first pass): FNB statement import, matching and learning. Next: try it on a real FNB download, then reports.
6. Reports for us (profit by month and tax year, cash, debtors and creditors, provisional tax helper), and an accountant's corner for the sister: trial balance, journals, closing a period, Excel exports, and her own login with an accountant role.
7. To explore before building: know when a client has seen an invoice or quote, as QuickBooks shows "Viewed". QuickBooks marks it Viewed only when the client clicks the invoice link in the mail, not when the mail or the attached PDF is opened, so it needs an online copy. The idea so far: when the invoicing switch is on, the mail carries a "View invoice online" link to a page on the sync server, with a long random code and the invoice encrypted by a key kept after the `#` in the link (the server never holds a readable copy, it only counts views). The app shows "Viewed" with the time on the invoice, the list, the client's page and the chaser. Questions for Eddie before starting: attach the PDF as well or link only (an attached PDF means fewer clicks, so fewer views seen), quotes too (later an Accept button that only tells Eddie, who still marks it accepted), which server (sync.webignite.co.za or the NAS), and whether to add a mail-open pixel as a rough hint (unreliable: Apple Mail loads every picture, Outlook blocks them, Gmail fetches through its own proxy; mail scanners can also click links, so a view may not be a person). A "Pay now" button (Yoco, PayFast or Ozow) on the same page could come later.
8. Bring in the Xero and QuickBooks history, remove duplicates (both were run at the same time), and check the totals.
9. Switch Xero off: done as a switch, Settings, Xero, Use Xero (see below). Next: numbers given by the sync server, then the phone app.

Answers Eddie gave:
- Fields on quotes and invoices: Project for now, more later.
- His sister will probably work on her own PC, with an accountant role.
- The business is a (Pty) Ltd. The books use share capital, director's loan account and dividends.

## Merged in the session before (PRs #335 to #358)

- **Layout and memory:**
  - #335: five areas as tabs across the top (Mail, Business, Planner, Computer, Tools), a page of tiles for each area, and the sidebar as a pinned shortlist.
  - #336: long lists show the first 12 rows (start-up memory went from 41 MB to 18 MB).
  - #338: the Menu button version of the menu is gone.
  - #339 and #347: Clients and billing are one entry, with tabs for Clients, Quotes, Invoices, Money and Recurring.
- **Sync and chat:**
  - #340: chat listens from the moment the app opens.
  - #341 and #342: the app says when sync has stopped and why.
  - #343: the licence check is off for now.
  - #344: NAS guide (reserve the NAS's address).
- **Assistants:**
  - #345: assistants can change Xero drafts; the change goes to Xero only when Eddie updates it.
  - #348: Claude and ChatGPT only suggest client changes. Old and new show side by side on the client's page, with Accept or No.
- **Books:**
  - #346: double-entry books in Core, with a chart of accounts for a (Pty) Ltd, trial balance, profit and loss, balance sheet and tax years.
- **Clients:**
  - #347: a client's page leads with a read-only summary and an Edit button.
- **Quotes and invoices:**
  - #349: Project field (offers the client's projects) and your own fields in Settings. Printed fields go into Xero's reference.
- **Billing polish:**
  - #350, the editor: customer from your clients, date boxes, saves by itself, tidies typed amounts, no VAT row.
  - #351, the lists: three figures you can click (owed, overdue, paid this month).
  - #352, Money: everyday parts first, plain labels.
- **Movement:**
  - #353: sliding tab highlight, panels ease in, folding rows animate, tiles lift. Follows the Motion setting and Windows' animation setting.
- **Invoicing without Xero,** behind Settings > Quotes and invoices > "Make quotes and invoices in Webignite instead of Xero" (off):
  - #354: issue with numbering that carries on from current numbers, email with our own PDF, lock once issued, record payments.
  - #355: void, credit notes (CN-0001 on), quote accepted or declined, payments shown in Money, books worked out from the invoices (`Books/Postings.cs`).

## Done this session (PRs #359 to #366)

- #359: the client page as the hub: money strip (owes, overdue, paid and invoiced this tax year, usually pays in), quick actions together.
- #360: expenses keep their receipts (`ReceiptFiles`, `Receipts`).
- #361, #362: mail run-through: assistant drafts replace their earlier copy, a mail that comes back unsent never replaces one being written, From changes, stale drafts, the signature logo on assistant drafts, mail pushed during a check, search off the screen thread, waiting for a send before closing, linked pictures in forwards.
- #363: Cc, Bcc and Reply-To as buttons; Avalonia's own warnings and errors go to the log (`AvaloniaLog`).
- #364: one list of projects per client: their Planner projects, with For (an agency's end client) and their own rate; the old list on the client moved across at start-up.
- #365: file mail under a client's project (IMAP keyword, Projects list in Mail's folder list).
- #366: supplier bills kept in Webignite when the invoicing switch is on; Paid adds the expense.
- #367: bank statement import (OFX or CSV, FNB's layout included), matched to invoices, bills and what's already typed in, learning the kind of expense from corrections. Not yet tried with a real FNB file: ask Eddie for one (amounts and names can be blanked) and check the reader.

## The draft window on Windows

A mail in its own window (`ComposeWindow`) didn't lay itself out again when it grew, maximised or dragged. Logs showed no layout or drawing errors; the one difference from a popped-out page (which works) was that the draft window was owned by the main window (`Show(this)`). #369 shows it as a window of its own (`Show()`, own taskbar button, placed near the main window). Eddie: still there on 0.2.334, only with Edit draft, and X never closes it (the Keep this as a draft? bar never shows, so the window stops redrawing altogether). The Chat window is fine. A draft differs from a new mail by its earlier message, which the HTML viewer (`HtmlPanel`) was handed as soon as the draft opened, though folded away; #370 hands it over only on Show the earlier message (`ShownQuoteHtml`). If it still happens, ask Eddie to edit a draft with no earlier message: if that one's fine, the viewer is confirmed; if not, look at what `RichHtml.Read` makes of the draft's HTML.

## Bugs for the next bug run (noted 4 Dec 2026)

- Fixed in #414: `MonthEndPageTests` and `FridayReconcilePageTests` failed on Fridays early in a month (the Friday one on every Friday). The tests assumed where the demo's spends and mail fall, which moves with the day; the app was right.
- Swept: every test run as if it were each of 14 awkward days (month starts and ends, Fridays, 28 Feb and 1 Mar, a leap day, either side of midnight). Nothing else breaks. That check now runs in CI on every PR and every night, a week ahead (`tools/Dates/run-on-dates.sh`, workflow "Tests on other days").
- Bug run, billing and books (review pass 1):
  - Fixed: a card or bank statement no longer loses a second equal spend a few days after the first (one entry typed in by hand now stands for one line only, and a spend just brought in no longer counts as already in); two lines alike on a card export with no balance column (two coffees, same price, same day) are both kept; an invoice with a line below nothing ("Hosting, first year free" at minus its price) now makes a debit in the books instead of being flagged as broken; receipts written "R 1 234.56" are read as 1234.56, not 234.56; a bill with "Invoice Date" and "Due Date" on one line takes the right date for each; "1.250,50" is read as 1250.50; the "by 3 Oct" on the money page follows the PC's region.
  - Needs Eddie's decision, not fixed: (1) personal spends on a company card go to Other expenses, and the director paying them back is booked as Other income, so profit is off by the amount in each tax year until it is repaid; they belong on the director's loan account, which needs a way to mark money in as "paid back by the director". (2) Card spends are booked against the bank, and the bank's repayment of the card is offered as another expense, so card spending counts twice unless that line is left unticked; the card account (2100) is never used. Both need a "money moved, not spent or earned" kind on the money page.
- Bug run, quotes and invoices (review pass 2):
  - Fixed: a deposit invoice credited in full is no longer taken off the final invoice (one part credited comes off for what is left); deposits billed on a quote can't add up to more than the quote, and a final invoice cut below its deposits takes off no more than its total; a final invoice credited for the rest after its deposit settles as paid, as settling it again would, not as credited; an invoice part paid and credited for the rest gets its paid date, so it shows in "Paid in" the month and in days to pay; "Paid in" the month and the money chart count what was paid on invoices made here, not their totals; the deposit percentage is read the same on any PC; imported rows with only an amount come to that amount, and a quantity of "1,000" is a thousand.
  - Left, small: a payment dated by the discount deadline after a late payment already lapsed the discount can be turned away as more than owed (`OwnInvoicing.OwedOn`). It needs a late payment recorded first and an earlier one after; record them in date order meanwhile.
- Bug run, the Xero checks (review pass 3):
  - Fixed: with two Xero companies connected, payments are checked against each invoice's own company (they were all asked of the first), and one company that can't be reached no longer stops the others or marks the check done; a quote Xero can't find is skipped instead of stopping the whole quotes check; quotes past expiry by more than 30 days stop being checked; a refresh from Xero keeps "approved" and "emailed" on a document; a client deleted here is not brought back by the next contacts check; Void in Xero stops if Xero's draft state changed since the person said yes (it would have deleted what they meant to void, or the other way round); a repeating invoice's last month is counted from its end date.
- The taskbar kept the old black-square icon after the Ignis icon changed (the Start menu had the new one): Windows keeps icons by the exe's path, which an update doesn't change, and the installer only renews its own shortcuts. After each update `TaskbarPin` (Velopack's after-update step in `Program.cs`) points Ignis's taskbar pin at the new exe's icon and has Windows drop the icons it kept. Not seen working on Windows yet: check on the first update after it ships. Until then: unpin and pin again from Start, then `ie4uinit.exe -show` or restart Windows Explorer.
- Bug run, mail (review pass 4):
  - Fixed: a sender's name with a comma or quote in it no longer breaks the address; a send that may have gone (the connection dropped after the server took it) is never sent again on its own from Send later, and says so; one that didn't go is tried again at the next check, with one note; marking answered or deleting the draft after a send failing no longer reports the send as failed; mail moved on a server without MOVE or UIDPLUS is no longer expunged with the folder; attachments of two mails with the same file name no longer overwrite each other, and old ones are cleared after 30 days; rules on arrival run once per mail and not again on mail already seen when the server numbers the inbox afresh; an empty inbox keeps its mark; auto-replies and out-of-office mails don't count as answers; snooze and Send later times are in the PC's zone across a clock change; closing waits for every mail still sending, not only the last; the Undo note takes back only the mail it was shown for; a draft saved once more when the old copy can't be removed keeps the new copy, and a draft moved to another mailbox is saved there before it is removed from the first; Send later checks the draft is still the one set (its Message-ID) before sending; names with "&" or "<" go into a template as written.
  - Left: threads are joined by subject across senders, so two "Invoice" mails from different people can share one; a client whose website is on a social site (facebook.com) claims that whole domain's mail.
- Bug run, Planner (review pass 5):
  - Fixed: a task's due time, repeat details, urgent flag, For, company, waiting on, minutes and ClickUp link now go to the partner's copy (only the date and repeat kind went before), and a project's For and rate do too; a repeating task ticked late on its due day comes back on the next one, not today; a task moved to another project takes its comments and history with it, so they show in a shared project; ClickUp keeps a task brought up to date after it was moved here, doesn't bring back one deleted here, finds its project again after a rename, and a start after the due date is pulled back to it; undo after a project was deleted no longer brings back its tasks or headings; tasks in deleted projects no longer show in My tasks and the planner; quick add reads "sun", "sat" and "wed" as days only at the end or after a cue ("due wed", "by sat"), "mar" and "jun" only as months when the whole word fits, and leaves "3rd floor", "2 hours" and "50%" alone; "weekend" alone is no longer a due date; the assistant's task update checks everything before it moves or changes anything; Plan my day, Waiting and the time left today count only my tasks and the PC's own day; the task pane no longer wipes what is being typed when the task is saved elsewhere; undoing a removed template, a moved event or a deleted to-do changes only what was undone.
  - Left: dependencies can loop through undo or a merge from the partner (not seen yet); 29 Feb in DayAndMonth repeats; the timeline's range with only undated tasks; a project made from a template can give two options the same id; thumbnails are freed only when the page closes; tasks brought back by an assistant's read are stamped as its change.
- One switch for Xero: Settings, Xero, Use Xero (`DocumentSettings.UseXero`, shared). Never chosen, it is on where a Xero app was set up and off on a new install, so a new install is a billing app on its own. Off, `AppServices.XeroApiFor` gives nothing (so no job, button or check reaches Xero), quotes and invoices are numbered, emailed and paid in Ignis (`AppServices.OwnBilling`), and Xero's buttons, notes, setup step and Settings parts hide. Eddie chose that Ignis takes over what is still open in Xero: unticking asks first, then each unpaid invoice is made final here with Xero's number and what was paid there as one payment, a sent quote waits for Client accepted or declined here, and a draft in Xero becomes a draft here keeping its number (`XeroSwitch.TakeOver`; its Xero link kept in `StoredDocument.FromXero`, so it isn't brought in twice if Xero is switched on again). Paid, voided and answered ones stay as history. The other PC follows at its next sync.
- Claude and ChatGPT handle attachments: they read them (PDF, Word, Excel and text as text, pictures to look at), save them into a client's folder or an allowed folder, and attach files to their drafts (another mail's, a quote or invoice already sent, a file from an allowed folder or a client's, or one they wrote; 25 MB a mail). Eddie chose: files on the PC only from folders picked in Settings, Claude and ChatGPT (the client folders always count). A draft quote or invoice can't be attached: it goes out from its own email button so Xero is approved and marked sent. Not tried with Claude Desktop or ChatGPT on Windows yet: check a picture comes through to look at, and that a PDF attached to a draft opens.
- After the first update as Ignis, check that the Start menu and desktop shortcuts are renamed Ignis with the new icon (Velopack should move them over when the title changes; if not, they need renaming by hand once).

## Still open

- Clerkwell (`EdWebIgnite/Clerkwell-Desktop`) is a copy of Webignite being built for PA work, with many changes across the app (Planner, mail and more). When it has moved on, Eddie will compare the two, decide which is the bigger build, and port tools across from there. Until then, keep big changes in Webignite to a minimum so the two don't drift further apart than needed.
- Done (Dec 2026): Webignite rebuilt from Clerkwell (`EdWebIgnite/Clerkwell-Desktop`, copied from Webignite at #370), so Webignite has everything Clerkwell added and Clerkwell's look. On top of Clerkwell's code:
  - Webignite's own names, data folder, update feed, pack id, connector name `webignite`, icons and sync server.
  - Put back: Site check and the uptime watch, Site crawler, DNS records, Web helpers, Screen ruler, Studio, and Domains and hosting as a tab on Recurring (`DomainsViewModel`, website renewals only; the Planner's Renewals keeps the household's).
  - The side menu is back as a choice (Settings, Look and feel, Menu: Side menu, Tabs across the top, Dock along the bottom, or Both). A PC that had the sidebar gets the side menu, one that had the dock keeps it.
  - South African again: Rand by default, VAT 15% when a company is registered, Business in place of Accounts, South African examples.
  - The personal assistant tools (Trips, Family, cards, ClickUp, voice notes, demo data, the first-run card) are off unless switched on in Settings, Look and feel.
  - My day replaces Planner Home, as Eddie chose.
  - Still to look at: Overview's assistant cards (diary problems, receipts to get in, needs a decision) and the daily summary and weekly agenda buttons show whether or not the PA tools are on; ask Eddie if they should follow the switch. Xero's VAT tax type for a registered company (`Company.XeroTaxType`) was set up for the UK.
  - Later, so this never has to be done by hand again: one codebase that builds both apps, each turning its own tools on or off.
- Mail tracking, to build in whichever app becomes the base: a "Request a read receipt" tick (on by default for quotes and invoices; the client chooses whether to send it, and Gmail ignores it outside company Workspace accounts), and delivery reports from the mail server (Delivered or Not delivered with the reason, shown on the sent mail and the invoice, a failed one as a note; first check that Eddie's mail server supports them). Receipts and reports that come back are filed away and matched to the sent mail.

- Instant push from the sync server: parked by Eddie.
- Update the sync server for the recent changes: Eddie wants it, not yet. Check what changed since the server last moved, then give exact steps for the NAS.
- Money entries, receipts and supplier bills stay on the PC they were made on; they don't sync yet.
- Task #90, licences and subscriptions: on hold (only Eddie and Jaco use the app).
- Task #102, the NAS sync server guide: mostly done. The NAS is at 192.168.50.42, reserved in the ASUS router, with port 443 forwarded to it.
- Asked but never answered: merge the two top bars into one row when the dock is in use.
- For Eddie to do:
  - Update the app on both PCs.
  - Refresh the ChatGPT connector after updating (ChatGPT Settings > Apps and Connectors > Webignite > Refresh, then start a new chat).
  - Turn on the invoicing switch when he is ready to stop making new invoices in Xero.

## PR routine

1. Branch from `origin/main`, build, test, snapshot (and measure when styles or animations change).
2. Push, open the PR, subscribe to its activity, and set a 50-minute safety check-in.
3. When CI is green: squash-merge with `expectedHeadSha`, unsubscribe, delete the check-in, and reset the session branch to `origin/main`.
4. Commits end with the Co-Authored-By and Claude-Session lines. PR bodies end with the Claude Code line and the session link. No model names anywhere else.
