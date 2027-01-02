# Ignis on a Mac

The same app, built from the same code, for macOS 14 or newer. There are two builds: one for Intel Macs and one for Macs with an Apple chip (M1 and newer). It has no Apple account behind it, so it is signed "ad hoc" (a free signature that doesn't say who made it) and the Mac asks before it opens it the first time. For our own use, not for giving out widely.

## Putting it on a Mac

1. From the release called "Ignis for the Mac", download `WebigniteDesktop-osx-Portable.zip` for an Intel Mac or `WebigniteDesktop-osx-arm64-Portable.zip` for an Apple chip (the Apple menu, About This Mac, says which) and open it. Safari may have unzipped it already.
2. Drag Ignis into Applications, and open it from there. Updates need it to be in a folder you may change.
3. The Mac says it can't check the app. Click Done, then open System Settings, Privacy & Security, scroll down and click Open Anyway next to Ignis. This is once.
4. Nothing should ask for the keychain. A Mac that had Ignis before January 2027 may ask one last time to use "Webignite Desktop": type the Mac's password and click Always Allow. Without a yes Ignis can't open its data; nothing is lost, start it again and allow it.
5. To have text snippets pasted straight into other programs, switch Ignis on in System Settings, Privacy & Security, Accessibility. Without it a snippet is copied and you press Cmd+V. An update can undo this: take Ignis off that list and add it again.

Bring data over with a backup from the PC (Settings, Backups, Restore a backup), or sign in under Account and sync.

## What is different

| On Windows | On the Mac |
| --- | --- |
| Credential Manager and DPAPI | One key in the Keychain ("Webignite Desktop", "Key 2"), made and read by the Mac's own `security` program so the Mac doesn't ask (see The key in the Keychain). It locks the database key (`vault.key`) and `secrets.bin`, the file with the passwords and sign-ins (`LockedSecretStore`). If that key is gone, Ignis offers to start empty, with the old data put aside, so a backup can be restored. |
| WebView2 in the browser and phone preview | WebKit, the Mac's own (`MacWebCore`, `MacWebEngine`). Pages lay out at the device's width and are told its name; there is no touch, and the screen's real density isn't copied. Pictures and PDFs of a page aren't offered. |
| Recycle Bin, Explorer, notifications, the taskbar | The Bin, Finder, Notification Centre, the Dock (`Files/MacFiles.cs`, `MacNotifier.cs`, `MacDesk.cs`) |
| Windows' spell checker | The Mac's own (`Core/Mac/MacSpelling.cs`). A language it lacks, such as Afrikaans, is added as two files in `~/Library/Spelling`: `af_ZA.aff` and `af_ZA.dic`, as LibreOffice uses. |
| Shortcuts from any program | The quick note (Ctrl+Option+N) and text snippets (Ctrl+Option+T), both picked in Settings, Notes (`Core/Mac/MacHotkey.cs`, `Here.Shortcuts`, pasting in `Files/MacPaste.cs`) |
| Ctrl | Cmd (`Here.MainKey`), except where the Mac has the key itself: Ctrl+Tab, Ctrl+Space, Ctrl+F1 and Ctrl+Shift+1 to 4 stay |
| `C:\Projects` | `~/Projects/Clients`, else `~/Projects` |

Not there: screenshots, screen recording, the ruler, picking a colour or text from the screen, page to PDF or picture, crawling sites that need JavaScript, a file's Properties box, and keeping a file's tags when it is moved outside Ignis.

## The key in the Keychain

The Mac ties an entry in the Keychain to the exact build of the program that made it, unless an Apple account stands behind the program. So an entry Ignis made itself was asked about again after every update, and by the connector. Signing every version with one certificate of our own doesn't help: tried on GitHub's Mac (macOS 26.7, January 2027), the next version was refused just as with the ad hoc signature, also when the entry was open to every program.

So the Mac's own `/usr/bin/security` makes and reads the entry (`KeychainTool`, `MacKey`). It may always read what it made, whichever version of Ignis asks it to. The key goes to it through its input, never on its command line.

What that costs: any program the person runs on that Mac can ask `security` for the key too, without a question. That is the same as on Windows, where DPAPI opens for any program of the signed-in person. Someone with the computer but not the password, or with a copy of the disk, still can't open it.

A key from before ("Key") is read once more, which may be the last question, copied to "Key 2" and left where it was. Where `security` doesn't answer, Ignis goes on with its own entry as before.

## How it is built

- `Here` (Desktop) says which computer the app is on. Hide what a Mac doesn't have with `Here.HasScreenTools` or `Here.IsMac`; calls into the Mac itself go through `ObjC` (Core/Mac) behind `OperatingSystem.IsMacOS()`.
- Write what people see in Windows' words, as always. `tools/MacWords` puts the Mac's words into a copy of the source just before the Mac app is built on GitHub, from the list in `MacWords` (Core/Mac). A new Windows phrase needs a line there.
- See it without a Mac: `dotnet run --project tools/Snapshot -- <folder> mac` (keys and tools as on a Mac; run `tools/MacWords` on a copy first to see the words too).
- `tools/MacCheck` tries what only a real Mac can: the Keychain, the database, the Bin, the PDF library, the browser. Started without `check` it is a small browser to try by hand.
- `.github/workflows/mac.yml` runs on GitHub's Intel and Apple chip Macs once a pull request from a working branch is ready to go in, one job on each: MacCheck, an update from one version to the next, then the real app, started twice on data of its own. What it found is in the notes on the run, and the app is there to download (`ignis-mac-intel`, `ignis-mac-apple-chip`).

## Asking for a Mac

GitHub lends the Macs out from a pool everyone shares and is short of them, Apple chip ones above all: a job that gets none in about 15 minutes is cancelled ("The job was not acquired by Runner"). In December 2026 that was 25 of our 39 Apple chip jobs. So ask late, and once:

1. Open the pull request as a draft. A draft never gets a Mac; the Windows, phone and date checks run as always.
2. Get those green, bring in main if there is a conflict, and finish the work. Only then mark it ready for review, which starts the two Mac jobs.
3. Every push after that asks for two Macs again. With more than a word to change, make it a draft again first.
4. A Mac job that failed is fixed like any other. One that was cancelled because no Mac was free says nothing about the code: run it again once, when the rest of the run is done. If there is still no Mac, ask Eddie whether it goes in without.

A pull request that only touches the phone app, the server, the tests, the documents or What's new gets no Mac jobs, and needs none. To try something on a Mac before the pull request is ready, start the workflow by hand on the branch (Actions, Mac, Run workflow); it puts nothing out unless it runs on main.

## Updates

Ignis updates itself as on Windows (Velopack). Each kind of Mac has its own channel (`osx`, `osx-arm64`), so it only finds its own. A Mac looks at the release tagged `mac`; one with Get new versions first switched on (Settings, Help and what's new) looks at `mac-early`. Tried on GitHub's Macs: a test app went from one version to the next and started again. After it the program's own signature holds, but the Mac's check of the whole app doesn't, as the update package drops the signatures of the .NET files beside it. The updated app still ran. If a Mac ever refuses it, download it again; the data is in another folder and stays.

## Putting out a version

By hand, never at a merge, and in two steps, so a version can be tried before others get it:

1. In GitHub, Actions, Mac, Run workflow, on main. It builds the version, tries it, and puts it on the release tagged `mac-early`. Only Macs with Get new versions first switched on are offered it.
2. When it is good, Actions, Mac, give to everyone, Run workflow. It copies the same files to the release tagged `mac`, where every other Mac looks. Nothing is built again and no Mac is asked for. Versions tried in between are skipped: everyone goes straight to the newest.

An urgent fix goes the same way, just sooner. The download for a new person is on the release tagged `mac`, and needs no GitHub account.

An Apple account would take away step 3 of Putting it on a Mac.
