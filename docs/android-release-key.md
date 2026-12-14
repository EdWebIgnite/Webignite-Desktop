# Ignis for Android: the release key

## What it is

Every Android app is signed with a key. A phone installs an update over Ignis only when the update is signed with
the same key as the Ignis already on it. If the key changes, the old app has to be removed first, which loses its
mailboxes and settings.

GitHub's Android build (`.github/workflows/android.yml`) signs with the release key when it finds it in the
repository's secrets. Without it, as on pull requests, each APK gets a throwaway key: fine for a test, but it never
updates over another. With the key in place, each merge that changes the phone app is published as a pre-release
tagged `phone-<number>`, and Ignis on the phone offers it under Mailboxes with Get it.

The key never goes in the code. It lives in two places only: GitHub's encrypted secrets, and your backup.

## Making it (once)

On your PC, in PowerShell:

1. Install Java's key tool if you don't have it (Microsoft's free build of Java):

   ```
   winget install Microsoft.OpenJDK.21
   ```

   Close and reopen PowerShell afterwards.

2. Make the key. Pick a long password and keep it in your password manager. When it asks for your name and
   organisation, anything sensible will do (Eddie, Webignite, ZA).

   ```
   keytool -genkeypair -keystore ignis-release.keystore -alias ignis -keyalg RSA -keysize 4096 -validity 36500
   ```

   The alias must be `ignis`. The key lasts 100 years: Android never lets an app change its key, so it has to
   outlive the app.

3. Back up `ignis-release.keystore` and its password together (password manager, plus a copy off the PC). If the
   key is lost, every phone has to remove Ignis and add it again; if someone else gets it with the password, they
   could sign an app that updates over Ignis.

## Giving it to GitHub

1. Copy the key as text:

   ```
   [Convert]::ToBase64String([IO.File]::ReadAllBytes("ignis-release.keystore")) | Set-Clipboard
   ```

2. On GitHub: the repository, Settings, Secrets and variables, Actions, New repository secret.
   - Name `ANDROID_KEYSTORE`, value: paste.
   - Name `ANDROID_KEY_PASSWORD`, value: the password.

3. The next merge that changes the phone app is signed and published. To publish one straight away: Actions,
   Android app, Run workflow, on main.

## The first signed install

Phones with a test APK on them (signed with a throwaway key) must remove Ignis once and install the signed one.
Then put each mailbox on it again from the PC (Mail, Manage mailboxes, Put on a phone), and sign it in to
sync again (Settings, Account and sync, Put Ignis on a phone; on the phone, Settings, Sign in from the PC). After
that, updates install over it: a note and a card on Mailboxes offer **Get it**, and Settings on the phone has it too.
