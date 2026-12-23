# Ignis on a Mac

The same app, built from the same code, for the Mac Eddie has: Intel, macOS 14 or newer. It has no Apple account behind it, so it is signed "ad hoc" (a free signature that doesn't say who made it) and the Mac asks before it opens it the first time. For our own use, not for giving out widely.

## Putting it on a Mac

1. Download `WebigniteDesktop-osx-Portable.zip` from the release called "Ignis for the Mac (Intel)" and open it. Safari may have unzipped it already.
2. Drag Ignis into Applications, and open it from there. Updates need it to be in a folder you may change.
3. The Mac says it can't check the app. Click Done, then open System Settings, Privacy & Security, scroll down and click Open Anyway next to Ignis. This is once.
4. If it asks to use "Webignite Desktop" in your keychain, type the Mac's password and click Always Allow. It may ask again after an update, as each build has a new signature. Without a yes Ignis can't open its data; nothing is lost, start it again and allow it.

Bring data over with a backup from the PC (Settings, Backups, Restore a backup), or sign in under Account and sync.

## What is different

| On Windows | On the Mac |
| --- | --- |
| Credential Manager and DPAPI | One key in the Keychain ("Webignite Desktop", "Key"). It locks the database key (`vault.key`) and `secrets.bin`, the file with the passwords and sign-ins (`LockedSecretStore`). One entry, so the Mac asks at most once. |
| WebView2 in the browser and phone preview | WebKit, the Mac's own (`MacWebCore`, `MacWebEngine`). Pages lay out at the device's width and are told its name; there is no touch, and the screen's real density isn't copied. Pictures and PDFs of a page aren't offered. |
| Recycle Bin, Explorer, notifications, the taskbar | The Bin, Finder, Notification Centre, the Dock (`Files/MacFiles.cs`, `MacNotifier.cs`, `MacDesk.cs`) |
| Ctrl | Cmd (`Here.MainKey`), except where the Mac has the key itself: Ctrl+Tab, Ctrl+Space, Ctrl+F1 and Ctrl+Shift+1 to 4 stay |
| `C:\Projects` | `~/Projects/Clients`, else `~/Projects` |

Not there: screenshots, screen recording, the ruler, picking a colour or text from the screen, shortcuts from any program, page to PDF or picture, crawling sites that need JavaScript, spell check, and opening pictures in Ignis from Finder.

## How it is built

- `Here` (Desktop) says which computer the app is on. Hide what a Mac doesn't have with `Here.HasScreenTools` or `Here.IsMac`; calls into the Mac itself go through `ObjC` (Core/Mac) behind `OperatingSystem.IsMacOS()`.
- Write what people see in Windows' words, as always. `tools/MacWords` puts the Mac's words into a copy of the source just before the Mac app is built on GitHub, from the list in `MacWords` (Core/Mac). A new Windows phrase needs a line there.
- See it without a Mac: `dotnet run --project tools/Snapshot -- <folder> mac` (keys and tools as on a Mac; run `tools/MacWords` on a copy first to see the words too).
- `tools/MacCheck` tries what only a real Mac can: the Keychain, the database, the Bin, the PDF library, the browser. Started without `check` it is a small browser to try by hand.
- `.github/workflows/mac.yml` runs on GitHub's Intel Mac at every push to a working branch: MacCheck, an update from one version to the next, then the real app, started twice on data of its own. What it found is in the notes on the run, and the app is there to download (`ignis-mac-intel`).

## Updates

Ignis updates itself as on Windows (Velopack). Tried on GitHub's Mac: a test app went from one version to the next and started again. After it the program's own signature holds, but the Mac's check of the whole app doesn't, as the update package drops the signatures of the .NET files beside it. The updated app still ran. If a Mac ever refuses it, download it again; the data is in another folder and stays.

## Putting out a version

In GitHub, Actions, Mac, Run workflow, on main. It builds the version, tries it, and puts it on the release tagged `mac`, where installed copies look. By hand, not at every merge, as each one may make the Mac ask about the Keychain again.

A Mac with Apple's own chip needs its own build (`osx-arm64`), and an Apple account would take away steps 3 and 4.
