# The sync server

The sync server is the one piece of Ignis that doesn't run on the PC: it holds accounts, workspaces and signed-in
devices, the locked records the PCs and phones sync, the next quote, invoice and credit note numbers, and each
workspace's licence. It is `src/Webignite.Server`, an ASP.NET Core app with its own SQLite database. Ours runs in
Docker on the office Synology NAS at `https://sync.greatgraphicgroup.synology.me`, set up as in
[synology-setup.md](synology-setup.md), and a second container (Watchtower) updates it each night at 03:00.

## How accounts stay safe

- **The password never leaves the PC.** The app stretches it with PBKDF2-SHA256 (600 000 rounds, a random salt
  per account) and splits the result into two keys (`AccountKeys` in Core): a **sign-in key**, sent to the server
  to prove who you are, and an **encryption key**, which never leaves the PC and will lock the workspace key, so
  the server can't read anything synced.
- **The server keeps only hashes.** The sign-in key is hashed again (PBKDF2, its own salt) before it's stored.
  Access and refresh tokens are stored as SHA-256 hashes, never as they are.
- **The workspace key** (`WorkspaceKeys` in Core) is 32 random bytes made on the PC when a workspace is created.
  Everything synced will be locked with it. The server only ever holds it locked (AES-256-GCM): once per person
  with the encryption key from their password, once per person with their recovery key, and once per invite with
  the invite's secret half. Each lock names what it's for, so one can't be passed off as another, and a wrong key
  or a changed lock is noticed. The app keeps the unlocked key in Windows Credential Manager.
- **Recovery key:** 52 letters and digits shown once when the account is made, to write down or print. With it and
  the email, a forgotten password is replaced: the app unlocks the workspace key with it, locks it with the new
  password, and the server signs every other PC out. The server keeps only a hash of a check made from it. With
  two-factor on, a code from the phone (or a recovery code) is needed as well, so the recovery key alone isn't
  enough. Each reset makes a new recovery key, shown once; the old one stops working.
- **Invite codes** have two halves: the server's half (it knows the invite) and a secret half that unlocks the
  workspace key and is never sent to the server. Joining also brings a check made from the secret half, which must
  match the one kept (hashed) with the invite, so the server's half alone doesn't let anyone in. Give the whole
  code to your partner privately.
- **Two-factor** with any authenticator app (RFC 6238 codes, `Totp` in Core). Each code works once. Turning it on
  gives eight one-time recovery codes, stored hashed. The secret is kept sealed with the server's own key.
- **Wrong tries:** ten wrong passwords from one address keep that address out of the account for 15 minutes, so
  someone guessing from elsewhere can't lock the owner out; a hundred from everywhere together lock the whole
  account for 15 minutes. They're counted in the database, so tries sent at once all count, and each address can
  try signing in at most 20 times a minute (`Webignite:SignInPerMinute`). A signed-in address can make 300 requests a minute. Turning two-factor off signs out
  every other device.
- **Devices:** each signed-in PC has a 15-minute access token and a 30-day refresh token. A refresh token works
  once; using any earlier one again, however long ago, signs that PC out, as someone may have copied it. After 90
  days a PC signs in again with the password, however often it refreshed.
- **No giveaways:** asking for the salt of an email with no account gives a made-up one that's the same every
  time, and signing in to one takes as long as a real check. Signing up with an email that's taken does say so.
- **Room:** each request is at most 8 MB, each workspace keeps at most 500 MB and 200 000 records, a pull hands back
  at most 8 MB, and at most 20 new workspaces a day are made (`Webignite:SignUpsPerDay`), so nobody can fill the
  server.
- **HTTPS only:** the app refuses a server address that isn't `https://` (except one on the same PC, for testing).
  On a real server, Caddy in front of it does HTTPS; the sync server only listens on the machine itself.

## How shared projects sync

- **Locked before they leave.** Each record (a project, section, task, comment, activity line, message, or who's who) is
  turned into JSON on the PC and locked with AES-256-GCM, using a key made from the workspace key
  (`RecordLock` in Core). The record's kind and id are bound into the lock, so the server can't swap one record
  for another or change one unnoticed: a record that doesn't open is left out and counted.
- **Kinds.** The server takes any kind of small letters (`SyncLimits.KindIsFine`), as it can't see inside records
  anyway, so a newer app's kinds go through an older server without updating the NAS.
- **What the server sees:** the workspace, each record's kind and id, its size, and the order records arrived in.
  Never names, titles, notes or anything inside.
- **Only shared projects.** Projects ticked Shared, with their sections, tasks, comments, activity and messages. Personal
  projects never leave the PC. Files attached to tasks in shared projects go too, in locked parts, up to 25 MB each (`SyncService.Attachments.cs`).
- **Merging.** When a record comes in that this PC also has, each field keeps whichever change was made later, by
  the stamps every record carries (`RecordMerge`). You and your partner can change different things on the same
  task at the same time and both are kept. A deletion stays deleted unless the other PC changed the record after it.
  Who follows and who liked something are stamped person by person, so you both liking a task at once keeps both.
- **Who's who.** Each PC made its own ids for "me" and "my partner" before anything was shared. The first of the
  owner's PCs to sync sends its ids; every other PC takes them on and changes its own records over, so tasks stay
  given to the right person (`TeamIds`). The partner's PC sends nothing until it has them.
- **Only what changed goes.** The PC keeps a fingerprint of what it last sent per record (table `sync_sent`) and
  sends only records whose fingerprint differs. It pulls everything after its cursor first, then pushes. It runs
  chat and status every minute while signed in (every 5 seconds while the chat is lively), everything else every 15 minutes (`SyncTiming` in Core) and on closing, and all of it from Sync now on the top bar (`SyncService` in Services).
- **Limits:** at most 500 records a push and a pull, ids of up to 64 letters, digits, `-` and `_`, and 512 KB a
  record. A record too big for the server stays on the PC and is counted.

## How quotes, invoices, clients and contacts sync

- **All of them.** The business is run by both of you, so every quote, invoice, client and person in Contacts syncs,
  not only what's ticked. They're locked the same way as projects (`RecordLock`), as `Shared<T>`: the record, when
  it was last changed and, for one deleted, when (`SyncService.Shared.cs`). Mail and site logins stay on each PC.
- **Merging** (`SharedMerge` in Core). The copy changed later wins, with care so nothing that happened is lost: once
  a quote or invoice is approved, emailed, chased, settled or taken off To approve on either PC it stays so; the link
  to Xero keeps whichever copy got further with Xero; credit notes and attachments from both PCs are kept. A deletion
  stands unless the other PC changed the record after it. Deletions are noted (table `sync_gone`) so they reach the
  other PC.
- **What stays on the PC.** A client's folder picked by hand and its linked files are paths on that PC: they never
  leave it, and a client arriving from the other PC keeps this PC's own.
- **Xero.** Each of you connects Xero on your own PC (the same organisation). Clients, quotes and invoices brought in
  from Xero get ids made from Xero's (`xc-…`, `xd-…`), so both PCs bringing in the same one keep it as one; and a PC
  signed in but not synced yet waits before bringing anything in from Xero (`AppServices.WaitsForFirstSync`).

## Settings both PCs share

- **Which.** The business's own setup (`SharedSettings.Names` in Core): how long quotes and invoices run, how they are laid out, the email
  wording, the look of quote and invoice mails (logo, details, banking details), the price list, project templates, the income plan, the Xero app with its sales account and branding
  theme, the companies and their brands, how mail is sorted into groups and what it has learned, money mail sorting,
  cards, shops, the colours offered and what is colour-coded, and when old files are cleared from the server.
  So a partner joining finds them filled in, and only signs in to Xero. Looks, layout, mail, the ChatGPT tunnel
  and each Xero sign-in stay on each PC.
- **Merging.** Each travels whole (kind `setting`, id its name) with when it was last changed on a PC (setting
  `shared-settings-changed`); the later change wins. Settings set before they ever synced carry no time: then the
  workspace owner's copy wins, so a partner gets the owner's setup.

## Money, bills, retainers and the rest

Money entries, suppliers' bills kept here and retainers sync like quotes and invoices (kinds `entry`, `bill`,
`retainer`), as do people (`person`), chat stickers (`sticker`) and who is at their PC (`presence`). The full list of
kinds is `SyncRecords` in Core.

## What goes to the phone

A phone signed in from the PC (`/api/sessions/pair`) reads clients, contacts, quotes and invoices, plus three
kinds the PCs never take in. `mywork` is the person's open tasks as their PC has them, `mycalendar` their calendar and
`mymailboxes` their mailboxes with the passwords; the last two are locked a second time with a personal key only that
PC and its phones hold (`PersonalLock` in Core), so neither the server nor the partner's PC can read them.

The phone sends two kinds back. Quotes and invoices made, changed or deleted on it go as `document` records, as from any
PC. `phonechanges` is what was done on it to the person's tasks and calendar, and what it asks of Xero, locked with the
same personal key, so only the PC it was signed in from can open it. That PC does it and answers with `phoneanswers`.

## How the chat travels

- **Messages** (`ChatMessage` in Core, kind `chat`) are written once and never changed, so they're sent once and kept
  as they come; nothing to merge. Locked with the workspace key like everything else.
- **Files and screenshots** (at most 10 MB each, `ChatRules`) travel in parts of 256 KB (kind `chatpart`), so each
  locked record stays well under the server's limit. A file shows as "On its way…" until all its parts are in.
- **Unread.** Each PC notes when the chat was last read (setting `chat-read`) and which messages it has already
  announced (setting `chat-announced`), so a note pops up once per new message.

## Licences

**Not checked for now** (`LicenceKey.Checked` is `false`, since 25 Nov 2026): Webignite is only used by the two of
us, so the app doesn't ask the server for a licence, Settings says nothing about one, and nothing is locked.
Everything below is kept as it was, on the server and in the app, and applies again when that is switched on.

A workspace's plan is on the server (`trial`, `active` with a paid-until day, or `complimentary`); `set-plan`
changes it. The server signs the licence with ECDSA P-256 (`Licences` in Core); the app checks it with the public
key built in (`LicenceKey.Public`), keeps it in the setting `licence` and fetches it again twice a day while
signed in, and at once from Sync now. Each time it's read, the licence must be for the workspace signed in, and the PC's clock mustn't be
behind the latest time already seen (setting `licence-latest-seen`), so winding the clock back doesn't help. The trial is 30 days; after the licence runs out there are 14 days' grace, then the app locks
(`Licences.Locks`, not switched on until payments are set up).

## Settings

| Environment variable | What it is |
| --- | --- |
| `WEBIGNITE_SERVER_SECRET` | 32 or more random bytes, Base64 (`openssl rand -base64 32`). It seals two-factor secrets and makes the stand-in salts. When it isn't set, the server makes one and keeps it in the data folder (`ServerFiles`), as on the NAS. **Never put it in the repository**; losing it means everyone sets up two-factor again. |
| `WEBIGNITE_SERVER_DATA` | The folder for `webignite-server.db` (default `./data`). Back this folder up. |
| `WEBIGNITE_LICENCE_KEY` | The key licences are signed with (Base64 PKCS#8), from `make-licence-key`. When it isn't set, the server makes one and keeps it in the data folder too. Also `Webignite:LicenceKey` in the settings. |
| `WEBIGNITE_NIGHTLY_BACKUP` | `true` for a copy of the database every night at 02:30 in the data folder's `backups`, kept 30 days. |
| `Webignite:Database` | A setting (not an environment variable) for the database file, in place of the one in the data folder. Used by the tests. |
| `Webignite:SignUpsPerDay`, `Webignite:SignInPerMinute` | New workspaces a day (20) and sign-in tries a minute from one address (20). |

## Trying it on this PC

```
ASPNETCORE_ENVIRONMENT=Development dotnet run --project src/Webignite.Server --urls http://localhost:5080
```

Then in Webignite, Settings, Account and sync, use `http://localhost:5080` as the sync server.

## On a real server

On the Synology NAS at home, all in DSM with no commands: [synology-setup.md](synology-setup.md) (`deploy/synology/compose.yaml`, with the ready-made image `ghcr.io/edwebignite/webignite-server`). There the server keeps its own secret and licence key as files in its data folder (`ServerFiles`, readable by the server alone; settings, when given, win) and copies its database every night at 02:30 into `data/backups`, keeping 30 days (`NightlyBackup`).

Step by step on a hosted server you fully control (xneelo Cloud, not a managed server), with Docker, Caddy for HTTPS, a firewall, nightly backups and updates: [server-setup.md](server-setup.md). The files for it are in `deploy/`.

## Endpoints

| Method and path | What it does |
| --- | --- |
| `POST /api/kdf` | The salt and rounds to stretch an email's password with. |
| `POST /api/accounts` | A new account, with a new workspace or joining one with an invite code. |
| `POST /api/sessions` | Sign in (with a two-factor or recovery code when it's on). |
| `POST /api/sessions/refresh` | New tokens for a signed-in PC. |
| `DELETE /api/sessions/current` | Sign this PC out. |
| `POST /api/sessions/pair` | A signed-in PC signing a phone in: a one-time code, good once for 10 minutes, kept (as a hash) with the workspace key locked with a key only the PC's QR code carries. |
| `POST /api/sessions/pair/redeem` | The phone using that code: a new signed-in device, with the workspace key as the PC locked it. No password and no two-factor code, as the PC got past both. |
| `GET /api/account` | The account, its workspace and the people in it. |
| `POST /api/two-factor`, `/api/two-factor/confirm`, `/api/two-factor/off` | Turn two-factor on (with recovery codes) or off. |
| `POST /api/workspace/invites` | An invite for the workspace (owner only), one use, seven days, carrying the workspace key locked with the invite's secret half. |
| `POST /api/invites/open` | The workspace's name and locked key for an invite's server half, before signing up. |
| `POST /api/recovery/key` | The recovery-locked workspace key, for the right recovery check. |
| `POST /api/recovery/reset` | A new password with the recovery key; every device is signed out. |
| `POST /api/account/password` | A new password while signed in, proved with the current one; every other device is signed out. |
| `POST /api/sessions/others/sign-out` | Signs out every other device of the account. |
| `POST /api/workspace/members/remove` | The owner takes someone out: their account and devices go, and open invites are cancelled. What they synced before stays on their PC; the workspace key isn't changed. |
| `POST /api/sync/push` | Locked records for the caller's workspace (`{records: [{kind, id, payload}]}`); each gets the next number. Returns the last number. |
| `POST /api/sync/pull` | Locked records numbered after `since`, oldest first, up to 500, with the new cursor and whether there are more. |
| `GET /api/licence` | The workspace's licence, signed: a 30-day trial from when it was made, paid until a day, or free. |
| `POST /api/numbers/next` | The next number in one of the workspace's lists (quotes, invoices, credit notes), so every PC counts in one list (`NumberService`). |
| `POST /api/activity` | When this person last used Ignis, sent with each full sync. |
| `GET /api/workspace/activity` | Each person's last use, for the owner only (`ActivityService`). |
| `GET /api/workspace/space` | How much room the workspace takes, by kind (owner only). |
| `POST /api/workspace/clear` | Takes off old chat and task file parts the owner chose (owner only; the server can't read them, so the owner's PC names them). |
| `POST /api/workspace/compact` | Gives the freed room back to the disk after a clear (owner only). |
| `GET /licence-public-key` | The public half of the licence key, to build into the app. |
| `GET /health` | For the server's own monitoring. |
