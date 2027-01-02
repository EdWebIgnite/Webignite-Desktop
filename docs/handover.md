# Ignis: where we are (handover, 18 Dec 2026)

For the next working session. Read this with `CLAUDE.md` (the house rules), `docs/architecture.md` (the map of the app, kept up to date in every PR), `docs/adding-things.md` (recipes) and `docs/roadmap.md`.

## Who and how we work

- Eddie owns Webignite (Pty) Ltd, a South African web studio. His partner Jaco also uses the app. Eddie's sister is an accountant and does the books.
- The app is called Ignis on screen. Code, data folder, update feed and connector id keep the Webignite name (see `CLAUDE.md`).
- Standing rules from Eddie:
  - One PR per step. Merge it yourself as soon as every check is green ("if everything is green do not wait to ask to merge, proceed with merging"). That is not blanket permission for anything else: ask before bigger decisions, with a recommendation.
  - Ask questions before answering when something is unclear. When guiding a setup (NAS, Windows, phone), go one step at a time and wait for him.
  - Plain South African English, short and to the point, no em dashes, nothing that reads like AI writing. Start an explanation with a short "what it is, how it works".
  - Send before and after screenshots of UI changes when it helps.
  - Work in this session only: no subagents or side sessions.
  - Links and anything important go in the last message of a turn; text between tool calls doesn't reach him.
  - Billing work on the platform leaves Xero alone: "this should not touch xero".
  - Deleting any quote or invoice stays on, with no switch, until Eddie says testing is over; then it is taken out again in its own PR.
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
dotnet run --project tools/PhoneSnapshot -c Release -- speed   # how long the phone's screen is held up by each step
dotnet run --project tools/Showcase -- /tmp/claude-0/showcase     # pictures for the website, made-up sample data; run by hand, not in CI
dotnet run --project tools/Measure -c Release   # as CI runs it; the limits are for Release
```

- Without `DOTNET_ROOT` the test executables fail to start ("app-launch-failed").
- Snapshot (PC, about 20 minutes): grep the log for `^FAIL`, `check(s) failed` and `Unhandled`. Don't rebuild while it runs.
- Measure limits are in `tools/Measure/limits.json`. CI fails on them, so run it before pushing anything that touches styles or animations.
- CI checks on a PR: windows, screens, dates (the tests as if today were each awkward day of the next week), apk (the Android build), trimmed (the phone's tests and screens with unused code left out, as in the APK), starts (the app on an emulated phone) and image (the sync server). Image sometimes fails on Docker Hub's rate limit (429) through no fault of the PR: re-run the failed job (`gh api -X POST repos/EdWebIgnite/Webignite-Desktop/actions/runs/{run_id}/rerun-failed-jobs`).
- Releases are automatic: every merge to main makes a PC release (`v0.2.<run>`, `release.yml`) and a phone release (`phone-<run>`, `android.yml`). So merging is releasing. The phone APK link is `https://github.com/EdWebIgnite/Webignite-Desktop/releases/download/phone-<run>/za.co.webignite.ignis-Signed.apk`; give Eddie the full link, not the release page.

## What Ignis is now

### On the PC (Windows, Avalonia)

- **Mail:** several mailboxes, cards like Thunderbird, sorting groups that learn per sender and kind of mail, money mail sorted to its own folders, rules on arrival, send later, snooze, drafts, attachments, Put back. Folders inside folders are kept and fold away under their own arrow (#474, #477). Sent mail is headed with who it went to (#480). Newsletter colours and buttons draw whole (#484). Certificates whose withdrawal status can't be reached are trusted, as browsers do; a bad one is still refused and the note says why (#485, `MailTls`). Adding a mailbox asks which mail you use and fills in the servers for the services in `MailProviders` (iCloud, Gmail, Yahoo and others, with app passwords); Outlook.com, Hotmail, Live and Microsoft 365 sign in on Microsoft's own page (`MicrosoftMail`, `MailTokens`, `MicrosoftMailSignIn`), under the registration Eddie made with Microsoft on 29 Dec 2026 ("Ignis", all Microsoft account users, public client, `http://localhost`). It was built against made-up servers and has not been tried with a real Microsoft mailbox yet: do that first when one is to hand. Two things on Microsoft's side can still stop a mailbox: a company whose IT must approve an app from an unverified publisher (publisher verification is free, through Microsoft's partner programme, not done), and Microsoft 365 with sending from mail programs (Authenticated SMTP) switched off, which Ignis names when it happens.
- **Business:** clients (the client page is the hub), contacts, quotes, invoices, credit notes, deposits, conditional discounts, client credit, recurring invoices and retainers, domains and hosting renewals, expenses with receipts, supplier bills, bank and card statement import with matching, books (profit and loss, balance sheet, trial balance, export for the accountant), VAT from a registration date. A client's quotes, invoices, statements and project mail can each go to several people: the contact person in To, the rest in Cc (#482, `ClientMailTo`). Any quote or invoice can be deleted in Ignis, ones in Xero too; Xero keeps its copy and Ignis doesn't bring it back (Settings, Xero, Deleted in Ignis only has Bring back; #483).
- **Xero is a switch:** Settings, Xero, Use Xero. Off, Ignis numbers, emails and takes payments on its own and takes over what was open in Xero. Eddie hasn't switched it off yet.
- **Planner:** projects, tasks with due times and reminders, My day, Tasks drawer on the right edge, give a to-do to your partner, both-tick to-dos, templates.
- **Sync between the two PCs:** through Eddie's own sync server on the Synology NAS. Records are locked with the workspace key, so the server can't read them. Quote, invoice and credit note numbers come from the server so the two PCs never clash.
- **Chat** between Eddie and Jaco, with emoji and own stickers.
- **Tools:** website tools (site check and uptime, crawler, DNS records, screen ruler, browser with bookmarks), Files, My pages with widgets.
- **Claude and ChatGPT** reach Ignis through the connector (`Webignite.Connector`, MCP): Claude Desktop starts it on the PC; ChatGPT reaches it through OpenAI's tunnel. They read mail, clients, quotes and invoices, tasks and the calendar, and draft. Since #462 the mail search takes a date range, pages past 50 results, and fetches older mail from the server when the range goes back past the PC's copy.
  - After the mailbox incident of 14 Dec (folders an assistant made inside other folders seemed to vanish with their mail; the cause was Ignis not listing folders inside folders): assistants can move a whole folder (`move_mail_folder`), Ignis checks on the server that every move landed, they never use Trash or Junk, and their changes are grouped into runs with Put back all, folders included (#474 to #478). Settings, Claude and ChatGPT shows the runs.
- **Looks:** side menu, tabs with ribbon, dock, or tabs and dock; colour palettes and styles; Settings is in the ... menu on the top bar (#461).
- **Back arrow** before the tabs (a Back row in the side menu, first item on the dock): goes back place by place through the whole app, as a browser's, since January 2027 (`PlaceTrail`, `IHasSpot`; Eddie asked for it, 2 Jan). Alt+Left, Alt+Right and the mouse's side buttons too. Esc only closes what is open on the page (`IGoesBack`, #479).
- **What's new:** after an update a card shows the newest note once; Settings, Help and what's new keeps it (#481). Every change a person would notice gets a line in `WhatsNew` (Core).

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
6. Since then:
   - Mailboxes come over by themselves once the phone is signed in from the PC, passwords included, locked with the personal key (#471, `MyMailboxes`).
   - The mail certificate fix above (#485): Android often couldn't check whether a certificate was withdrawn and refused the mailbox.
   - Calendar shows a month, a week or a day with its hours, picked at the top; swipe or the arrows go back or on. It goes from a month back to two months ahead (the PC sends that range, so the PC needs the update too). (#486)
   - Updating the phone no longer signs it out. The cause was the app and the background mail check renewing the sync sign-in at the same moment; the server took the second renewal as a stolen token. Renewals now take turns across the app (#486, `AccountClient`).
   - Speed (28 Dec 2026): compiled ahead of time, lists that only build what's in view, tabs kept, and archive, delete and flag shown before the server answers. Eddie asked for the whole app to feel smooth and fast; next is a fresher look with movement (sender circles, cleaner mail rows, lighter bar, rounded sheets), then what the phone can do.
- The phone only reads from the sync server; it sends nothing. No Xero on the phone.
- The newest phone release is phone-112 (17 Dec 2026). Eddie's phone is signed in from his PC.

## Project features (brief of 17 Dec 2026, in progress)

Features that make the Planner fit any business running long client jobs (consultancy, agency, coach). General only: no client's or industry's name anywhere. Internal only: nothing reaches a client except mail, always a draft through `services.Drafts`. Each feature is one PR, with tests, Snapshot pictures, `docs/architecture.md`, a `WhatsNew` line and its own switch in Settings, Features.

- **Step 0, Features switches (done, #488, v0.2.442):** shared setting `features` (`FeatureSettings`, `FeatureCatalogue` in Core/Layout), the same for the whole workspace, on by default. Each new feature adds its own switch in its own PR (a switch for something not built would do nothing). Time is the first switch. The PA tools switch stays per PC (Eddie, 17 Dec); it moved to Settings, Features in the PA clean-up (#497).
- **4, People on a project (done, #489, v0.2.443):** People on a project's Overview (`ProjectPeople`, `ProjectPeoplePart`), stamped per person. Decided: mail falls back to the client's project-mail people while nobody on the project is ticked for updates; a template's roles come back as empty slots to fill.
- **1, All projects at a glance (done, #490, v0.2.444):** the table on Projects while nothing is open (`ProjectGlance`, `ProjectGlancePart`). Decided: it replaces Pick a project, with All projects on the list and Planner's menus; who's on it is the team and the client's people. Sort, filters and grouping are kept per PC. Later features add their own columns (outstanding items, budget used, latest rating) only while their switch is on.
- **7, Needed from the client (done, January 2027):** a Client tab on a project, where the later client features (sessions, forms, feedback) add their own cards. Decided: each thing needed is a task marked `ClientNeed`, not a list of its own, so notes, files, sync, templates and My day's Waiting on others all work already.
- **12, Forms and surveys (done, January 2027):** a card on the Client tab. Decided: a form is a task marked `IsForm` (start = opens, due = closes, done = closed), so closing dates remind like due dates, and its results file is a file on it. Which questions have set answers is worked out from the answers, as the export doesn't say.
- **16, Feedback after a phase or milestone (done, January 2027):** a card on the Client tab and a note when one is finished. Decided: a phase is a heading with two tasks or more, all done; each point is offered once; the rating is typed in, never read from the mail.
- **14, Dependencies across projects (done, January 2027):** Blocked by finds tasks in every running project. Decided: a task in a shared project can't wait on one in a project only on this PC; moving a task keeps its links, except where that would leave such a one; links are kept while the switch is off.
- **6, Phases on the Timeline (done, January 2027):** zoom, folding phases, milestones as diamonds. Decided: folded phases are kept apart from the list's folded headings; the count is over every task under the heading, whatever the filter shows; the built-in Client programme template is general, for any long engagement.
- **8, Sessions and meetings with outcomes (done, January 2027):** called Meetings on screen, a card on the Client tab. Decided: an action is a line of the notes with a tick box, so nothing new to learn in the editor; an action for somebody at the client goes on Needed from the client; adding a meeting writes it in the diary but invites nobody; one in the diary is moved in the diary only.
- **Demo walkthrough (done, #491, v0.2.445, built before the rest of the features at Eddie's ask, 17 Dec):** Settings, Help and what's new, Start the demo walkthrough. Decided: on the made-up South African web studio (`StudioDemo`), waits for Next on each step (Play runs it on), only in Settings (not the ... menu), opens as a copy of its own on a throwaway demo, covers Overview, Mail, Clients, Quotes and invoices, Money, Projects, Planner, Notes and files, Time, Assistants and the phone; no web tools.
- **Order agreed (quick wins first):** 4 People on a project with roles, 1 All projects at a glance, 7 Needed from the client, 12 Forms and surveys, 16 Feedback, 10 Time and money, 6 Timeline phases and zoom, 8 Sessions, 14 Dependencies across projects.
- **Ask before building 10:** time entries don't sync between the PCs today (no sync kind for them), so a project's time card would only show this PC's time. Ask whether time should sync, and whether to fold in the hours log idea below.
- For each feature: say what's there first, ask questions one at a time with a recommendation, then build.
- Branches: Eddie allowed a branch of its own per feature (`claude/<feature>`, 17 Dec), so a PR needn't wait for the one before to merge. One built on another unmerged PR says so, and takes main in once that one merges.

## Eddie's to-do list (things only he can do)

1. ~~Update the sync server on the NAS~~: done 14 Dec 2026. The NAS now updates the server itself: the `system_sync` project has a second container, `system_sync-updater-1` (Watchtower, the `nickfedor/watchtower` fork), which looks at 03:00 every night for a newer `ghcr.io/edwebignite/webignite-server`, restarts the server with it and removes the old copy, watching only `system_sync-server-1` (`deploy/synology/compose.yaml`, `docs/synology-setup.md`). So a server change reaches the NAS by the next morning with nothing for Eddie to do; tell him when one ships. Its Log tab in Container Manager shows each check. The sync address is `https://sync.greatgraphicgroup.synology.me` (`/health` says ok). The NAS is at 192.168.50.42 on the home network; never touch the `docker/system_sync/data` folder.
2. ~~Android signing key~~: done 14 Dec 2026; releases are signed and installed. He can now delete `Documents\ignis-key.txt` on his PC: a text copy of the key made only to paste into GitHub. The key file itself (`ignis-release.keystore`) and its password must stay kept safe; losing them means the phone app can't be updated over the top.
3. **Account safety:** he doesn't remember his passwords. Check the recovery key, and change the password in Settings, Account and sync.
4. ~~Put Ignis on a phone again~~: done 16 Dec 2026, signed in from the PC's QR code.
5. **Update Ignis on both PCs** (the phone's month-back calendar needs the PC from 17 Dec), then refresh the ChatGPT connector (ChatGPT Settings, Apps and Connectors, Webignite, Refresh, new chat) and try the mail date-range search again.
6. When ready, switch Use Xero off.

## Agreed, not started

- **Google sign-in for mail (29 Dec 2026).** Gmail works with an app password, and Eddie chose to leave Google's own sign-in until paying customers ask for it. It needs the restricted scope `https://mail.google.com/`, which Google verifies first (weeks, a privacy policy and a demo video) and caps at 100 people until then. Microsoft's is built (see Mail above); Google's would follow the same shape: `MailAccount.SignInWith`, a refresh token in the password's place, `MailTokens`.

- **Claude on the phone, claude.ai and Claude Duet reaching Ignis.** Duet (Anthropic's proactive agent, out of preview on 10 Dec 2026) uses connectors from the Claude account; custom connectors need a public HTTPS address. Anthropic's own MCP tunnel is Enterprise only. Eddie chose:
  - **Address:** Tailscale Funnel on his PC (free, address like `https://pc-name.something.ts.net`). Works only while the PC is on and Ignis is open.
  - **Read only:** only the look-up tools are offered over this route; nothing that drafts, adds, changes or moves.
  - Plan: the connector gets a web mode (Streamable HTTP) with an OAuth sign-in where the first connect asks for a code shown in Ignis; a Settings section "Claude on the web, phone and Duet" with an on/off switch, the address to paste, the code, what's connected and Sign out; it runs in the background like the ChatGPT tunnel. Not confirmed: whether Duet itself uses a custom connector; it will certainly work in Claude on the phone and claude.ai.
  - Eddie said "we will get to that". Confirm with him before building.

## Clean-up Eddie asked for (13 Dec 2026)

Two passes over the app, each agreed with Eddie before anything is taken out (a list first, with a recommendation per item):

1. **PA leftovers (done, 18 Dec 2026).** Wording and switch: #497. Removals: #498. Eddie agreed every recommendation, with reworded examples general enough for any business, not studio-only. Kept: Draft today's summary and the weekly agenda, the morning sweep, Assistant routines among the templates (behind the switch). Behind the switch, which moved to Settings, Features (this PC only): Lists, the Friday reconcile and the month-end, and the connector's `card_spends`, `friday_reconcile` and `month_end`. Renamed `waiting_for_eddie` to `waiting_to_confirm`. Removed (they live on in Clerkwell): Trips, Family, ClickUp, voice notes into tasks, the welcome card, the assistant's diary set-up, the Demo data section with its demo switch and showcase tour (a PC left on demo data opens on its own data again). The PA demo data (`DemoData`, `DemoLoader`) stays only as a fixture for tests and Snapshot. Settings, People and companies became Companies; its People you work for card shows only with the switch on (#500).
2. **What turned out not to be useful.** Go through the pages, tools and settings and list what the business doesn't use, for Eddie to say keep or remove. Removing means the page, its settings, its tables or stored data (with a plan for data already on the two PCs), its assistant tools, tests and its lines in `docs/architecture.md`.

## Questions waiting for Eddie

- **A Mac version.** He asked how hard it would be. Avalonia runs on a Mac, so most of the app comes along; the Windows-only parts (WebView2 tools, Credential Manager, taskbar, the installer and updater) need Mac versions or have to be left out. Asked, not answered: is there a Mac to test on (Apple Silicon or Intel), is it for the team or for clients, does he have an Apple Developer account (needed to sign it so a Mac opens it without warnings), and the same look as on Windows or the Mac's own menu bar?
- **Hours log for clients and retainers.** Suggested: a kind of work on each time entry, hours covered by a retainer or extra (only extra goes to Invoice this time), an optional allowance of hours per month on a retainer, Log time from a client's page and a mail, and a monthly client report as a PDF in a mail draft. Asked, not answered: hours only or rands too, per calendar month or any range, do retainers come with set hours, is every client's report the same, does anyone else log hours (so it has to sync), and logging from the phone too?
- If a mail still draws cut off after #484, ask for the mail saved as an .eml to see why.
- He pasted `node install.mjs C:\path\to\project` and asked to "have a look at this", without saying what it installs. Ask for the link or the file and read it before he runs anything.
- Ticking tasks off from the phone (the phone would send changes for the first time). Mentioned, not asked for.
- Personal spends on the company card and the card account: both need a "money moved, not spent or earned" kind on the money page (see Bugs left).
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
- Found in the 13 Dec review, not fixed yet (one at a time, no subagents): a part payment recorded twice when a statement line names the invoice; a payment on an invoice already paid booked as income; unit prices with more than 2 decimals cut when tabbing out of the line; client credit refunds and bank lines with no company; month-end renewals drifting (31 Jan, 28 Feb, 28 Mar); draft deposits not taken off the final invoice (maybe intended); Reports' tax year so far counting entries dated later; the Time page and the invoice a cent apart. Mail and the sync server weren't reviewed.
- Books: personal spends on a company card go to Other expenses and the director paying back is Other income; card spends are booked against the bank and the bank's repayment of the card can count twice. Both need Eddie's decision (above).
- Mail: threads are joined by subject across senders; a client whose website is on a social site claims that whole domain's mail.
- Not yet seen working on Windows: the taskbar pin getting the new icon after an update (`TaskbarPin`); Claude and ChatGPT with attachments (a picture to look at, a PDF on a draft); shortcuts renamed Ignis after the first update as Ignis.

## Parked

- Instant push from the sync server.
- Licences and subscriptions (only Eddie and Jaco use the app).
- Clerkwell (`EdWebIgnite/Clerkwell-Desktop`), the PA version: Webignite was rebuilt from it on 1 Dec. One codebase for both apps is the long-term idea.

## PR routine

1. Work on the session branch, merged up to date with `origin/main`. Build, test (all three suites), snapshot (PC or phone, whichever changed), and measure when styles or animations change.
2. Update `docs/architecture.md` (and `CLAUDE.md` when a rule changes) in the same PR, and add a line to `WhatsNew` for anything a person would notice.
3. Push, open the PR, subscribe to its activity, and set a 50-minute safety check-in.
4. When every check is green and the PR is clean: squash-merge with the head sha, unsubscribe, delete the check-in, merge `origin/main` back into the branch and push.
5. Commits end with the Co-Authored-By and Claude-Session lines. PR bodies end with the Claude Code line and the session link. No model names anywhere else.
