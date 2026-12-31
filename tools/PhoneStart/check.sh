#!/usr/bin/env bash
# Puts Ignis on an Android emulator and sees that it starts, scrolls and opens mail one after the other without
# falling over: what the drawn screens (tools/PhoneSnapshot) can't show, as the APK is trimmed and compiled ahead.
#   tools/PhoneStart/check.sh <apk built with -p:PhoneChip=android-x64 -p:TryOut=true> <folder for the pictures>
# Needs adb on the path, an emulator that has started, and RUNNER_TEMP for its own files.
set -euo pipefail
apk=$1
pictures=$2
app=za.co.webignite.ignis
mkdir -p "$pictures"

show() { sleep "${2:-1}"; adb exec-out screencap -p > "$pictures/$1.png"; }
# What stood still too long, Ignis or something of Android's own, and what has the screen now.
stuck() {
  adb logcat -d -b all | grep -E "ANR in |am_anr|am_crash" | cut -c1-200 | tail -n 10 || true
  adb shell dumpsys window | grep -E "mCurrentFocus|mFocusedApp" || true
}
# Why Ignis's process went: Android's own reason for it, the crash with where in the code, and what ended it.
why() {
  # Android writes a crash down a moment after the process is gone.
  sleep 5
  echo "--- Android's reason"
  adb shell dumpsys activity exit-info $app | head -n 40 || true
  echo "--- The crash"
  adb logcat -d -b crash | cut -c1-300 | tail -n 150 || true
  echo "--- What ended it"
  adb logcat -d -b all | grep -E "am_proc_died|am_kill|am_crash|lowmemorykiller|lmkd|Zygote *: Process|libc *: Fatal|has died" | cut -c1-300 | tail -n 30 || true
  echo "--- Ignis's last words"
  adb logcat -d -b all | grep -E "^[0-9-]+ [0-9:.]+ +($first) |chromium|WebView|AndroidRuntime|DOTNET|mono" | cut -c1-300 | tail -n 120 || true
  echo "--- Memory"
  adb shell cat /proc/meminfo | head -n 3 || true
}
running() {
  if adb logcat -d -b all | grep -qE "ANR in $app"; then
    echo "FAIL Ignis stood still so long that Android said so: $1"
    adb logcat -d -b all | grep -A 40 "ANR in $app" | cut -c1-200 | head -n 60
    exit 1
  fi
  local now
  now=$(adb shell pidof $app | tr -d '\r' || true)
  if [ "$now" != "$first" ]; then
    echo "FAIL Ignis stopped $1 (it was process $first, now ${now:-none})"
    why
    exit 1
  fi
  echo "OK   $1"
}

# Whether there's writing in the middle of the screen, where an open mail's viewer is, and that it isn't the writing of
# the mails before it: the viewer is Android's own, so nothing else can tell what it shows.
body() {
  adb exec-out screencap > "$RUNNER_TEMP/body-$1.raw"
  python3 - "$1" "$RUNNER_TEMP" <<'PY'
import struct, sys
mail, folder = int(sys.argv[1]), sys.argv[2]
def middle(n):
    dots = open(f"{folder}/body-{n}.raw", "rb").read()
    wide, high = struct.unpack("<II", dots[:8])
    dots = dots[len(dots) - wide * high * 4:]
    # The green of each dot will do: is it dark or not.
    return [g < 128 for g in dots[wide * (high * 35 // 100) * 4 + 1:wide * (high * 80 // 100) * 4:4]]
now = middle(mail)
print(f"Mail {mail}: {sum(now)} of {len(now)} dots are writing")
if not 0.01 < sum(now) / len(now) < 0.5:
    sys.exit(f"FAIL Mail {mail} is blank")
for n in range(1, mail):
    other = sum(a != b for a, b in zip(now, middle(n)))
    print(f"Mail {mail}: {other} dots differ from mail {n}")
    if other < 2000:
        sys.exit(f"FAIL Mail {mail} shows the words of mail {n}")
PY
}

# A mail has its words within ten seconds of being looked at. How long it took is said, so a slow machine and a viewer
# that stays blank are told apart.
shown() {
  local since=$SECONDS
  until body "$1"; do
    if [ $((SECONDS - since)) -ge 10 ]; then return 1; fi
    echo "Not yet, after $((SECONDS - since)) s"
    sleep 1
  done
  echo "Shown within $((SECONDS - since)) s of looking"
}

# The screen the app says it has up: "Mail number 498", or the name of the screen (TryOut.Follow).
shows() { adb logcat -d -s IgnisTryOut:I | tr -d '\r' | grep -oE "Shows .*" | tail -n 1 | cut -c7-; }
until_shows() {
  local since=$SECONDS
  until shows | grep -q "$1"; do
    if [ $((SECONDS - since)) -ge 10 ]; then
      echo "FAIL $2; the app has $(shows) up"
      stuck
      exit 1
    fi
    sleep 0.3
  done
}

opened() {
  local since=$SECONDS
  until shows | grep -q "Mail number"; do
    if [ $((SECONDS - since)) -ge "$1" ]; then return 1; fi
    sleep 0.3
  done
}

# Drags a finger slowly up the screen, as a person reading does, and sees that what is under it moves. A quick flick
# scrolls even when a slow finger can't, so only this tells.
drags() {
  adb exec-out screencap > "$RUNNER_TEMP/before.raw"
  adb shell input swipe $((middle + 40)) $((high * 70 / 100)) $((middle - 20)) $((high * 48 / 100)) 1500
  sleep 1
  adb exec-out screencap > "$RUNNER_TEMP/after.raw"
  python3 - "$1" "$RUNNER_TEMP" <<'PY'
import struct, sys
def middle(name):
    dots = open(f"{sys.argv[2]}/{name}.raw", "rb").read()
    wide, high = struct.unpack("<II", dots[:8])
    dots = dots[len(dots) - wide * high * 4:]
    return [g < 128 for g in dots[wide * (high * 35 // 100) * 4 + 1:wide * (high * 80 // 100) * 4:4]]
moved = sum(a != b for a, b in zip(middle("before"), middle("after")))
if moved < 2000:
    sys.exit(f"FAIL A slow finger doesn't scroll {sys.argv[1]} ({moved} dots changed)")
print(f"OK   A slow finger scrolls {sys.argv[1]} ({moved} dots changed)")
PY
}

# Until the list has stopped moving: a tap on one that still glides stops it, and lands on another mail.
still() {
  local before="" now
  for _ in $(seq 20); do
    now=$(adb exec-out screencap | md5sum)
    if [ "$now" = "$before" ]; then return; fi
    before=$now
    sleep 1
  done
  echo "The screen never stood still"
}

# Android's own programs can stand still on a slow emulator just after it starts, and the note about that would lie over
# Ignis. The notes are left out; whether Ignis ever stood still is read from Android's log (running).
# The link to a phone that has only just started can drop for a moment, and asking for root starts it afresh as well, so
# it is asked again until the phone answers as root.
for _ in $(seq 40); do
  if [ "$(timeout 20 adb shell id -u 2> /dev/null | tr -d '\r' || true)" = 0 ]; then break; fi
  timeout 20 adb root > /dev/null 2>&1 || true
  timeout 20 adb wait-for-device || true
  sleep 1
done
if [ "$(timeout 20 adb shell id -u | tr -d '\r' || true)" != 0 ]; then
  echo "FAIL The emulator never let this in as root"
  adb devices
  exit 1
fi
adb shell settings put global hide_error_dialogs 1
sleep 10
for _ in $(seq 10); do
  sleep 5
  still=$(adb shell dumpsys window | grep mCurrentFocus | grep -oE "Not Responding: [a-z.A-Z0-9]+" | cut -d' ' -f3 || true)
  [ -n "$still" ] || break
  # One that was up already goes with the program it is about, which Android starts again.
  echo "Android's own $still stood still; starting it again"
  adb shell pkill -f "$still" || true
done

adb install -r "$apk" > /dev/null
adb shell pm grant $app android.permission.POST_NOTIFICATIONS || true
screen=$(adb shell cmd package resolve-activity --brief $app | tail -n 1 | tr -d '\r')
# The first start after an install also unpacks and fills the made-up mail, so the second one is timed.
adb shell am start -W -n "$screen" > /dev/null
sleep 8
adb shell am force-stop $app
sleep 2
adb logcat -b all -c
adb shell am start -W -n "$screen" | grep -E "Status|TotalTime"
first=$(adb shell pidof $app | tr -d '\r')
show 1-inbox 5
running "It starts on the inbox"

read -r wide high < <(adb shell wm size | tail -n 1 | grep -oE "[0-9]+x[0-9]+" | tr x ' ')
middle=$((wide / 2))
adb shell dumpsys gfxinfo $app reset > /dev/null
for _ in 1 2 3 4 5 6; do adb shell input swipe $middle $((high * 3 / 4)) $middle $((high / 4)) 120; done
show 2-scrolled
running "The list scrolls"
still
drags "the list"
for _ in 1 2 3 4 5 6 7 8; do adb shell input swipe $middle $((high / 3)) $middle $((high * 3 / 4)) 120; done
sleep 2

# Four times over the same three mails, as what goes wrong now and then wouldn't show in one. The app says which mail is
# open; the pictures show that its words are on the screen, and not those of the one before.
still
declare -A mails
for round in 1 2 3 4; do
  for n in 1 2 3; do
    adb shell input tap $middle $((high * (20 + n * 12) / 100))
    # A tap right after a scroll can be taken as stopping the scroll, which nobody would see on the screen. Then a
    # person taps again, and so does this, once.
    if ! opened 5; then
      echo "The first tap on mail $n opened nothing; tapping again"
      show "tap-lost-$round-$n" 0
      adb shell input tap $middle $((high * (20 + n * 12) / 100))
    fi
    until_shows "Mail number" "The tap on mail $n opened nothing"
    if [ "$round" = 1 ]; then
      show "3-mail-$n" 3
      mails[$n]=$(shows)
    elif [ "$(shows)" != "${mails[$n]}" ]; then
      echo "FAIL The list moved: where ${mails[$n]} was, $(shows) opened"
      exit 1
    fi
    running "Mail $n opens, ${mails[$n]}, turn $round"
    if ! shown "$n"; then
      stuck
      echo "The app says: $(shows)"
      # Where Android has the viewer, and how big.
      adb shell dumpsys activity top | grep -E "WebView|FrameLayout|Avalonia" | tail -n 20
      exit 1
    fi
    echo "OK   It shows its own words"
    # Two of the three, as every other mail locks its page.
    if [ "$round" = 1 ] && [ "$n" != 3 ]; then drags "${mails[$n]}"; show "3-mail-$n-dragged" 0; fi
    adb shell input keyevent BACK
    until_shows "MailList" "Back from mail $n did nothing"
    if [ "$round" = 1 ]; then show "4-back-$n"; fi
    running "Back from mail $n"
  done
done

# Out of sight and short of memory, then back.
adb shell input tap $middle $((high * 68 / 100))
sleep 2
adb shell input keyevent HOME
# Android only asks an app it has put in the background, which takes it a moment.
for try in $(seq 30); do
  if refused=$(adb shell am send-trim-memory $app COMPLETE 2>&1); then break; fi
  if [ "$try" = 30 ]; then echo "$refused"; echo "FAIL Android never put Ignis in the background"; exit 1; fi
  sleep 1
done
sleep 1
adb shell am start -W -n "$screen" > /dev/null
show 5-came-back 3
running "It comes back with the mail still open"
shown 4
echo "OK   The mail can still be read"

# The home screen's widgets, as Android draws them, and what another app shares.
says() {
  # The screen can still be moving when it's first looked at.
  for _ in $(seq 8); do
    adb shell uiautomator dump /sdcard/seen.xml > /dev/null 2>&1 || true
    if adb shell cat /sdcard/seen.xml | grep -q "$1"; then echo "OK   $2"; return; fi
    sleep 2
  done
  echo "FAIL $2"
  adb shell cat /sdcard/seen.xml | grep -oE 'text="[^"]+"' | head -n 30
  stuck
  exit 1
}
adb shell am start -W -n $app/$app.TryOutWidgets > /dev/null
show 6-widgets 3
running "The widgets are drawn"
says "unread" "The mail widget counts the unread"
says "Sender 500\|Sender 499\|Sender 49" "It lists who they're from"
says "Next up" "What's next is there"
adb shell input keyevent BACK
sleep 1
adb shell am start -W -n "$screen" -a android.intent.action.SEND -t text/plain --es android.intent.extra.TEXT "https://example.com/hours" > /dev/null
show 7-shared 3
running "Something shared opens in Ignis"
adb shell input keyevent BACK
sleep 1
adb shell am start -W -a android.intent.action.SENDTO -d "mailto:thandi%40example.com?subject=Hours" -n "$screen" > /dev/null
show 8-mail-link 3
running "A mail link opens a mail"

# How long each mail's words took to be in the viewer, from the app itself.
echo "A mail's words were there after (ms): $(adb logcat -d -s IgnisTryOut:I | grep -oE "Words after [0-9]+" | grep -oE "[0-9]+" | tr '\n' ' ')"

# The made-up mailbox has no password and no server, which Ignis notes, rightly, whenever it would fetch or mark mail.
if adb logcat -d | grep -E "Ignis: |UnobservedTask|FATAL EXCEPTION" | grep -vE "Ignis: [^:]+: The password for tryout@"; then
  echo "FAIL Something went wrong along the way (above)"
  exit 1
fi
echo "Ignis starts and runs on Android."
