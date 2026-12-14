# Ignis

Native Windows software for running Webignite (the app is called Ignis): quotes, invoices, clients, mail, projects and the small tools the work needs. It runs on each person's PC and keeps the data there, encrypted. A small sync server, on the office NAS, passes locked records between the PCs and an Android phone and can't read them. No Chromium, no Electron: the only browser engine is WebView2, the copy Windows already has, and only inside the web tools that draw a page.

![New invoice](docs/screenshot-invoice.png)

## What it does

**Billing.** Quotes and invoices with totals that fill in as you type, a price list for one-click lines, copy a document or make an invoice from a quote, search and filters. They can be made in Ignis itself, numbered by the sync server so every PC counts in one list, with Ignis's own PDF, payments recorded here, credits and Void; a quote or invoice made final with no signal goes once the server answers. Or, with Xero switched on, they go to Xero as drafts, you approve them in the app, the invoice is emailed from your own mailbox with Xero's PDF, and payments are read back from Xero. Monthly statements, overdue reminders and quote follow-ups are drafted for you.

**Clients.** One page per client: contact details, notes and linked files, their documents, mail, people, to-dos, projects, time, site logins (encrypted, never shown to assistants) and a new-site checklist. Contacts holds everyone, linked both ways with clients, with vCard and CSV import and export. Retainers draft their invoice on the day. Domains and hosting renewals raise a to-do and, if the client pays, the renewal invoice.

**Money.** Money received and expenses month by month, recurring expenses added on their day, an income projection (expected against came in, 12 months, with a chart) and reports for the tax year (1 March to February).

**Planner.** Projects laid out like Asana: My day, My tasks (project tasks and to-dos together), and each project with Overview, List, Board, Timeline, Calendar and Files tabs; sections, subtasks, assignees, priority, tags, custom fields, dependencies, milestones, comments, attachments, repeating tasks and templates. Also the calendar, a week planner and time tracking (a timer or typed-in hours, for a client, a project or nobody). My pages are pages you build from widgets.

**Computer.** An explorer for the whole PC with tags, search inside files, Quick Look and a copy queue; PDF tools (join, split, reorder, fill in and sign); notebooks with checklists and tables; screenshots and screen recording from any program; a picture viewer with crop, resize and convert; clipboard history and a colour picker.

**Mail.** Every mailbox over IMAP and SMTP (MailKit), read in a native HTML viewer with scripts off and remote images blocked. Write with bold, lists, links, signature pictures and drag-and-drop attachments. Mail is checked in the background and new mail is announced. Address suggestions come from clients and past mail. Organise it with your own categories (coloured dots, kept on the server as IMAP keywords so Thunderbird and phones see them), an Important mark, quick filters, your own folders, Archive, a right-click menu, several messages at once, drag onto a folder, and keys.

**Tools.** Site check (DNS, MX, SPF, DKIM, DMARC, RDAP and a PageSpeed run, with results kept), uptime and certificate watch for client sites, a site crawler, DNS records, a browser with a phone preview, page to PDF, a mark-up tool for screenshots, image resizing and WebP, calculator, password generator, colour picker and QR codes.

**Assistants.** `Webignite.Connector` is an MCP server on the PC. Claude Desktop starts it directly; ChatGPT reaches it through OpenAI's Secure MCP Tunnel, which Settings, Connect ChatGPT sets up and Ignis keeps running. They can work in Planner (projects, tasks, sections, fields, dependencies, comments), keep the to-do list, look after clients and their history, Contacts, notes, the calendar, time and renewals, search and read mail and draft replies, and prepare quotes and invoices. They never delete, send or approve, and never see site logins. The open app shows their changes within a few seconds.

**Working together.** Sign in to the sync server and quotes, invoices, clients, contacts, money, shared projects, chat and the business's settings sync between the PCs, each record locked with a workspace key only the PCs hold.

**Phone.** Ignis on Android (`src/Webignite.Phone`): mail first, with every mailbox put on the phone from the PC by a QR code, never over the internet. Signed in from the PC the same way, it also reads clients, contacts, quotes, invoices, your open tasks and your calendar. It sends nothing to the server and has no Xero.

**Everything else.** Encrypted daily backups, Ctrl+K search across everything, a morning summary, keyboard shortcuts, Undo after removing, light and dark looks with a motion setting, in-app updates from GitHub releases.

## Connecting Xero

1. At [developer.xero.com/app/manage](https://developer.xero.com/app/manage), create a new app of type **Mobile or desktop app (PKCE)**, with redirect URI `http://localhost:47310/callback`.
2. Copy its Client ID into Settings in the app and click Connect Xero.

Sign-in opens in your own browser; the app never sees your Xero password. The refresh token is kept in Windows Credential Manager.

## Building

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). The SDK version is pinned in `global.json`.

```
dotnet build Webignite.slnx                        # build everything, warnings are errors
dotnet test --solution Webignite.slnx             # run the tests
dotnet run --project src/Webignite.Desktop        # open the app
dotnet run --project tools/Snapshot -- shots       # save screenshots of each screen (works on Linux too)
dotnet run --project tools/PhoneSnapshot -- phone-shots   # the same for the phone's screens
dotnet run --project src/Webignite.Server         # the sync server, for trying it out
```

The Android app (`src/Webignite.Phone.Android`) isn't in the solution, as it needs `dotnet workload install android`; GitHub builds the APK. The sync server's setup is in [docs/synology-setup.md](docs/synology-setup.md) and [docs/sync-server.md](docs/sync-server.md).

CI on every pull request builds and tests on Windows, draws every PC and phone screen, measures start-up and memory (`tools/Measure`), runs the tests as if on other days (`tools/Dates`), builds the Android APK, and builds the sync server's Docker image when its files change. Every merge to `main` that passes publishes a release that installed copies pick up on their next start (`.github/workflows/release.yml`).

To add a page, a setting, a table, a background check, an assistant tool or a test, see [docs/adding-things.md](docs/adding-things.md).

## Layout

| Project | What it holds |
|---|---|
| `src/Webignite.Core` | The rules: documents, money, clients, projects and tasks, retainers, renewals, time, mail models and formatting, sync and accounts, the phone's rules, web checks, small tools. No UI, no network, no packages. Everything here has tests. |
| `src/Webignite.Data` | The local SQLite database (`LocalStore`), encryption (`Vault`, key under DPAPI), backups, secrets, the app log, and what assistants are allowed to read and write. |
| `src/Webignite.Xero` | Xero sign-in (PKCE), the accounting API calls, draft creation and the check that Xero saved what was sent. |
| `src/Webignite.Mail` | IMAP and SMTP through MailKit, syncing into the local store, sending, and the assistant mail tools. |
| `src/Webignite.Services` | What pages read and change through (`DocumentService`, `ClientService`, `ProjectService` and the rest), the sync client (`AccountClient`, `SyncService`), and the checks that run on their own: payments read from Xero, client sites visited for uptime, domain and speed checks. No UI; each takes its connections in its constructor so tests can hand it fakes. |
| `src/Webignite.Tools` | The heavy tools (PDF, video, OCR, pictures, WebView2), only loaded when a tool is first used. |
| `src/Webignite.Server` | The sync server (ASP.NET Core and SQLite), run in Docker. |
| `src/Webignite.Desktop` | The Avalonia app. View models under `ViewModels`, views under `Views`, custom controls under `Controls`, colours and styles under `Styles`. Each menu entry is a `Module`. |
| `src/Webignite.Connector` | The MCP server Claude Desktop and ChatGPT start. Talks over stdin and stdout; logs go to stderr. |
| `tests/Webignite.Tests` | xUnit tests for Core, Data, Xero, Mail and Services. Xero and mail are tested against fake HTTP handlers. |
| `src/Webignite.Phone`, `src/Webignite.Phone.Android` | The phone app's screens and logic (plain .NET), and the Android wrapper. |
| `tests/Webignite.Desktop.Tests` | xUnit tests for the app's own view models, with no window shown. |
| `tests/Webignite.Phone.Tests` | Tests for the phone app, against the sync server in memory. |
| `tools/Snapshot`, `tools/PhoneSnapshot` | Render every PC and phone screen to PNG without opening a window, using a throwaway database with sample data. |
| `tools/Measure`, `tools/Dates` | Start-up time and memory against limits; the tests run as if today were another day. |

Colours live in `src/Webignite.Desktop/Styles/Palette.axaml` and the other nine `Palette.*.axaml` files, which all hold the same names (the phone has its own `Styles/Palette.axaml`). The only other colours are inside mail itself: mail is shown on white paper in every look, so its base text colour is written into the mail's own HTML.

## Where things live on the PC

| What | Where |
|---|---|
| Database, vault key, settings | `%LOCALAPPDATA%\Webignite` (`WEBIGNITE_DATA_DIR` overrides it) |
| Log files, kept 14 days | `%LOCALAPPDATA%\Webignite\logs` |
| Backups | The folder chosen in Settings, by default `Webignite backups` in OneDrive or Documents |
| Mailbox passwords, Xero token, backup password, the sync server's sign-in and keys | Windows Credential Manager |
| The installed app | `%LOCALAPPDATA%\WebigniteDesktop` (Velopack) |

## Ground rules

- Drafts only. The app never sends, approves, emails or records payments in Xero without a person clicking.
- Assistants can prepare documents and replies, but only a person can approve them.
- Webignite is not VAT registered. Money is always `decimal`, rounded half away from zero to the cent, shown with `Money.Show` in the currency picked in Settings (Rand by default, `R 1 234.56`).
- Never retry a write to Xero when the outcome is unclear. Check what Xero has first.
- Business rules go in `Webignite.Core` with a test, never in a view model.
- Records are JSON inside encrypted blobs, read with `StoredJson`: a new field needs no migration, and a field this version doesn't know is skipped. Assistant input is read strictly with `DocumentJson`.
- Plain South African English in the UI, no em dashes. Red means a problem and green means done, nothing else.
