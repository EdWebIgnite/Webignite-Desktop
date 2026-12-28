#!/usr/bin/env bash
# Puts Ignis on an Android emulator and sees that it starts, scrolls and opens mail one after the other without
# falling over: what the drawn screens (tools/PhoneSnapshot) can't show, as the APK is trimmed and compiled ahead.
#   tools/PhoneStart/check.sh <apk built with -p:PhoneChip=android-x64 -p:TryOut=true> <folder for the pictures>
# Needs adb on the path and an emulator that has started.
set -euo pipefail
apk=$1
pictures=$2
app=za.co.webignite.ignis
mkdir -p "$pictures"

show() { sleep "${2:-1}"; adb exec-out screencap -p > "$pictures/$1.png"; }
running() {
  if [ "$(adb shell pidof $app | tr -d '\r')" != "$first" ]; then
    echo "FAIL Ignis stopped $1"
    adb logcat -d | grep -E "FATAL|AndroidRuntime|DOTNET|mono|F DEBUG|Ignis" | tail -n 80
    exit 1
  fi
  echo "OK   $1"
}

# The words the open mail's viewer shows, read the way a screen reader does.
words() {
  for _ in 1 2 3 4 5; do
    adb shell uiautomator dump /sdcard/screen.xml > /dev/null 2>&1 || true
    adb exec-out cat /sdcard/screen.xml > "$pictures/screen.xml" 2> /dev/null || true
    python3 - "$pictures/screen.xml" <<'PY' && return 0
import re, sys, xml.etree.ElementTree as tree
try:
    screen = tree.parse(sys.argv[1])
except tree.ParseError:
    sys.exit(1)
said = " ".join(n.get(k) or "" for web in screen.iter("node") if web.get("class") == "android.webkit.WebView"
                for n in web.iter("node") for k in ("text", "content-desc"))
found = re.search(r"Mail number \d+", said) if "Words to scroll" in said else None
print(found.group() if found else "")
sys.exit(0 if found else 1)
PY
    sleep 1
  done
  return 1
}

adb install -r "$apk" > /dev/null
adb shell pm grant $app android.permission.POST_NOTIFICATIONS || true
screen=$(adb shell cmd package resolve-activity --brief $app | tail -n 1 | tr -d '\r')
# The first start after an install also unpacks and fills the made-up mail, so the second one is timed.
adb shell am start -W -n "$screen" > /dev/null
sleep 8
adb shell am force-stop $app
sleep 2
adb logcat -c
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
for _ in 1 2 3 4 5 6 7; do adb shell input swipe $middle $((high / 3)) $middle $((high * 3 / 4)) 120; done
sleep 2

# Each mail uses the same viewer again: the pictures show whose mail is in it.
for n in 1 2 3; do
  adb shell input tap $middle $((high * (20 + n * 12) / 100))
  show "3-mail-$n" 3
  running "Mail $n opens"
  shown=$(words | tail -n 1) || true
  if [ -z "$shown" ] || [[ " ${seen:-} " == *"[$shown]"* ]]; then
    echo "FAIL Mail $n shows '${shown}' (before it: ${seen:-none})"
    grep -oE 'class="[^"]*(Web|Avalonia)[^"]*"|text="[^"]{1,60}"' "$pictures/screen.xml" | head -n 40
    exit 1
  fi
  seen="${seen:-}[$shown]"
  echo "OK   It shows its own words: $shown"
  adb shell input keyevent BACK
  show "4-back-$n"
  running "Back from mail $n"
done

# Out of sight and short of memory, then back.
adb shell input tap $middle $((high * 32 / 100))
sleep 2
adb shell input keyevent HOME
sleep 1
adb shell am send-trim-memory $app COMPLETE
sleep 1
adb shell am start -W -n "$screen" > /dev/null
show 5-came-back 3
running "It comes back with the mail still open"

if adb logcat -d | grep -E "Ignis: |UnobservedTask|FATAL EXCEPTION"; then
  echo "FAIL Something went wrong along the way (above)"
  exit 1
fi
echo "Ignis starts and runs on Android."
