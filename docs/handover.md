# Ignis: where we are (handover, 13 Dec 2026)

For the next working session. Read this with `CLAUDE.md` (the house rules), `docs/architecture.md` (the map of the app, kept up to date in every PR), `docs/adding-things.md` (recipes) and `docs/roadmap.md`.

## Who and how we work

- Eddie owns Webignite (Pty) Ltd, a South African web studio. His partner Jaco also uses the app. Eddie's sister is an accountant and does the books.
- The app is called Ignis on screen. Code, data folder, update feed and connector id keep the Webignite name (see `CLAUDE.md`).
- Standing rules from Eddie:
  - One PR per step. Merge it yourself as soon as every check is green ("if everything is green do not wait to ask to merge, proceed with merging"). That is not blanket permission for anything else: ask before bigger decisions, with a recommendation.
  - Ask questions before answering when something is unclear. When guiding a setup (NAS, Windows, phone), go one step at a time and wait for him.
  - Plain South African English, short and to the point, no em dashes, nothing that reads like AI writing. Start an explanation with a short "what it is, how it works".
  - Send before and after screenshots of UI changes when it helps.
- Security, not negotiable:
  - Invoice and quote mail goes only from the app's own mailbox, never through Xero's email.
  - No bank details, keys or other secrets in the repo (it is public). The Android signing key is made and held by Eddie; never ask for it or commit it.
  - Claude and ChatGPT only ever draft or suggest. They never approve, send, delete, pay or confirm client changes.
  - Never put Eddie's email or other personal details in requests to outside services.
- Webignite is not VAT registered. SA tax year: 1 March to end of February.

## Commands

```bash
export PATH=$HOME/.dotnet:$PATH DOTNET_ROOT=$HOME/.dotnet
dotnet build Webignite.slnx
dotnet test --solution Webignite.slnx --no-build
tests/Webignite.Tests/bin/Debug/net10.0/Webignite.Tests -class Webignite.Tests.SomeTests   # one class, fast
timeout 1500 dotnet run --project tools/Snapshot --no-build -- /tmp/claude-0/snapN > /tmp/claude-0/snapN.log 2>&1
dotnet run --project tools/PhoneSnapshot -- /tmp/claude-0/phone   # prints "All phone checks passed."
dotnet run --project tools/Measure --no-build
```

- Without `DOTNET_ROOT` the test executables fail to start ("app-launch-failed").
- Snapshot (PC, about 20 minutes): grep the log for `^FAIL`, `check(s) failed` and `Unhandled`. Don't rebuild while it runs.
- Measure limits are in `tools/Measure/limits.json`. CI fails on them, so run it before pushing anything that touches styles or animations.
- CI checks on a PR: windows, screens, dates (the tests as if today were each awkward day of the next week), apk (the Android build) and image (the sync server, only when server files change).

## What Ignis is now

### On the PC (Windows, Avalonia)

- **Mail:** several mailboxes, cards like Thunderbird, sorting groups that learn per sender and kind of mail, money mail sorted to its own folders, rules on arrival, send later, snooze, drafts, attachments, Put back.
- **Business:** clients (the client page is the hub), contacts, quotes, invoices, credit notes, deposits, conditional discounts, client credit, recurring invoices and retainers, domains and hosting renewals, expenses with receipts, supplier bills, bank and card statement import with matching, books (profit and loss, balance sheet, trial balance, export for the accountant), VAT from a registration date.
- **Xero is a switch:** Settings, Xero, Use Xero. Off, Ignis numbers, emails and takes payments on its own and takes over what was open in Xero. Eddie hasn't switched it off yet.
- **Planner:** projects, tasks with due times and reminders, My day, Tasks drawer on the right edge, give a to-do to your partner, both-tick to-dos, templates, ClickUp (PA tools only).
- **Sync between the two PCs:** through Eddie's own sync server on the Synology NAS. Records are locked with the workspace key, so the server can't read them. Quote, invoice and credit note numbers come from the server so the two PCs never clash.
- **Chat** between Eddie and Jaco, with emoji and own stickers.
- **Tools:** website tools (site check and uptime, crawler, DNS records, screen ruler, browser with bookmarks), Files, My pages with widgets.
- **Claude and ChatGPT** reach Ignis through the connector (`Webignite.Connector`, MCP): Claude Desktop starts it on the PC; ChatGPT reaches it through OpenAI's tunnel. They read mail, clients, quotes and invoices, tasks and the calendar, and draft. Since #462 the mail search takes a date range, pages past 50 results, and fetches older mail from the server when the range goes back past the PC's copy.
- **Looks:** side menu, tabs with ribbon, dock, or tabs and dock; colour palettes and styles; Settings is in the ... menu on the top bar (#461).

### On Android (`src/Webignite.Phone`, wrapped by `src/Webignite.Phone.Android`)

Built in parts, all merged (#444 to #460):

1. Mailboxes go from the PC to the phone by QR code and an 8-letter code (Settings on the PC). Lock with fingerprint or screen lock. Read mail.
2. Write, reply, forward, attachments, search, drafts, move and delete.
3. New mail notifications every 15 minutes, update check from GitHub releases, signed releases.
4. Notifications open the mail, pull to refresh, Settings, swipe to archive or bin, All inboxes, dark mode.
5. Signed in to the sync server from the PC's QR code (Settings, Account and sync, Put Ignis on a phone), never with a password:
   - 5a sign-in, 5b clients, contacts, quotes and invoices (read only: call, mail, open),
   - 5c My day: your own open tasks, sent by your PC for your phone only (your partner's PC never shows them),
   - 5d Calendar tab and today's meetings on My day, with Join and map links. The calendar is locked a second time with a personal key that only your PC and your phone hold, carried in the sign-in QR code, so your partner's PC can't read it at all.
- The phone only reads from the sync server; it sends nothing. No Xero on the phone.

## Eddie's to-do list (things only he can do)

1. **Update the sync server on the NAS.** The server has changed since it was last updated (numbers from the server, team activity, server space, phone sign-in), and the phone's parts 5a to 5d need it. Do it in DSM, Container Manager, Image (steps in `docs/synology-setup.md`, "Keeping it up to date"). Never touch the `docker/system_sync/data` folder. Eddie wants to be taken through it one step at a time, possibly from his phone's browser with Desktop site ticked. He was looking for his QuickConnect ID (Synology app settings, account.synology.com, or `find.synology.com` on the home Wi-Fi). The NAS is at 192.168.50.42 on the home network.
2. **Android signing key:** make it and put it in GitHub's secrets (`docs/android-release-key.md`), then install the signed APK from the release.
3. **Account safety:** he doesn't remember his passwords. Check the recovery key, and change the password in Settings, Account and sync.
4. **Put Ignis on a phone again** on the PC once the NAS is updated, and scan the code, so the phone gets the tasks, the calendar and its personal key.
5. **Update Ignis on both PCs**, then refresh the ChatGPT connector (ChatGPT Settings, Apps and Connectors, Webignite, Refresh, new chat) and try the mail date-range search again.
6. When ready, switch Use Xero off.

## Agreed, not started

- **Claude on the phone, claude.ai and Claude Duet reaching Ignis.** Duet (Anthropic's proactive agent, out of preview on 10 Dec 2026) uses connectors from the Claude account; custom connectors need a public HTTPS address. Anthropic's own MCP tunnel is Enterprise only. Eddie chose:
  - **Address:** Tailscale Funnel on his PC (free, address like `https://pc-name.something.ts.net`). Works only while the PC is on and Ignis is open.
  - **Read only:** only the look-up tools are offered over this route; nothing that drafts, adds, changes or moves.
  - Plan: the connector gets a web mode (Streamable HTTP) with an OAuth sign-in where the first connect asks for a code shown in Ignis; a Settings section "Claude on the web, phone and Duet" with an on/off switch, the address to paste, the code, what's connected and Sign out; it runs in the background like the ChatGPT tunnel. Not confirmed: whether Duet itself uses a custom connector; it will certainly work in Claude on the phone and claude.ai.
  - Eddie said "we will get to that". Confirm with him before building.

## Clean-up Eddie asked for (13 Dec 2026, not started)

Two passes over the app, each agreed with Eddie before anything is taken out (a list first, with a recommendation per item):

1. **PA leftovers.** Ignis was rebuilt from Clerkwell, the PA version. Cull what is left that clearly belongs to a personal assistant and not to Webignite as a business. Trips, Family, ClickUp, voice notes, demo data and the first-run card are already behind the PA tools switch (`AppSettings.PaTools`, `Module.ForPa`); look for what still shows with the switch off (Overview's assistant cards, the daily summary and weekly agenda buttons, wording, settings, assistant tools), and decide with Eddie whether the switched-off tools themselves go from this codebase.
2. **What turned out not to be useful.** Go through the pages, tools and settings and list what the business doesn't use, for Eddie to say keep or remove. Removing means the page, its settings, its tables or stored data (with a plan for data already on the two PCs), its assistant tools, tests and its lines in `docs/architecture.md`.

## Questions waiting for Eddie

- He pasted `node install.mjs C:\path\to\project` and asked to "have a look at this", without saying what it installs. Ask for the link or the file and read it before he runs anything.
- Ticking tasks off from the phone (the phone would send changes for the first time). Mentioned, not asked for.
- Personal spends on the company card and the card account: both need a "money moved, not spent or earned" kind on the money page (see Bugs left).
- Overview's assistant cards and the daily summary and weekly agenda buttons show whether or not the PA tools are on: should they follow the switch?
- Merge the two top bars into one row when the dock is in use (asked, never answered).

## The big goal: move off Xero and QuickBooks

Eddie wants Ignis to be the business's own accounting, simple for him and complete enough for his sister. Done: invoicing without Xero, deposits and discounts, expenses, bills, statement import, books and the accountant's export, numbers from the sync server, the Use Xero switch. Still to come:

- Try statement import with a real FNB download (amounts and names can be blanked).
- Reports for the tax year and a provisional tax helper; an accountant's corner for his sister (her own login with an accountant role, journals, closing a period).
- Knowing when a client has seen an invoice or quote ("Viewed"): needs an online copy on the sync server, encrypted with a key after the `#` in the link. Questions for Eddie before starting: PDF attached as well or link only, quotes too, which server, and whether to add an open pixel (unreliable).
- Mail tracking: a "Request a read receipt" tick and delivery reports from the mail server.
- Bring in the Xero and QuickBooks history, remove duplicates, check the totals.

## Bugs left (small, known)

- Billing: a client who paid an invoice in full by the discount deadline and then paid more after it, recorded the later payment first: the earlier one is then split so the invoice still shows the discount as owed, with the rest held as credit. Make a credit note for the discount to close it. (Payments recorded in date order are right.)
- Found in the 13 Dec review, not fixed yet (one at a time, no subagents): a part payment recorded twice when a statement line names the invoice; a payment on an invoice already paid booked as income; unit prices with more than 2 decimals cut when tabbing out of the line; client credit refunds and bank lines with no company; month-end renewals drifting (31 Jan, 28 Feb, 28 Mar); draft deposits not taken off the final invoice (maybe intended); Reports' tax year so far counting entries dated later; a repeating task coming back beats the other PC's tick or delete; Done today and this week reading the wrong key; event reminders on the PC's time, not the diary's zone; a meeting from a mail invite kept in the PC's zone; Outlook's quoted TZID and VALARM fields; the Time page and the invoice a cent apart; a ticked monthly task set to not repeat coming back; alert keys in the PC's culture; default working hours on London (maybe intended). Mail and the sync server weren't reviewed.
- Books: personal spends on a company card go to Other expenses and the director paying back is Other income; card spends are booked against the bank and the bank's repayment of the card can count twice. Both need Eddie's decision (above).
- Mail: threads are joined by subject across senders; a client whose website is on a social site claims that whole domain's mail.
- Not yet seen working on Windows: the taskbar pin getting the new icon after an update (`TaskbarPin`); Claude and ChatGPT with attachments (a picture to look at, a PDF on a draft); shortcuts renamed Ignis after the first update as Ignis.

## Parked

- Instant push from the sync server.
- Licences and subscriptions (only Eddie and Jaco use the app).
- Clerkwell (`EdWebIgnite/Clerkwell-Desktop`), the PA version: Webignite was rebuilt from it on 1 Dec. One codebase for both apps is the long-term idea.

## PR routine

1. Work on the session branch, merged up to date with `origin/main`. Build, test (all three suites), snapshot (PC or phone, whichever changed), and measure when styles or animations change.
2. Update `docs/architecture.md` (and `CLAUDE.md` when a rule changes) in the same PR.
3. Push, open the PR, subscribe to its activity, and set a 50-minute safety check-in.
4. When every check is green and the PR is clean: squash-merge with the head sha, unsubscribe, delete the check-in, merge `origin/main` back into the branch and push.
5. Commits end with the Co-Authored-By and Claude-Session lines. PR bodies end with the Claude Code line and the session link. No model names anywhere else.
