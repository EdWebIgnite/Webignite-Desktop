#!/usr/bin/env bash
# Temporary: who holds Play services' fonts, for how long, and what happens to Ignis when Play services goes.
apk=$1 noweb=$2 app=za.co.webignite.ignis
adb root >/dev/null; adb wait-for-device; sleep 20
adb shell settings put global hide_error_dialogs 1
adb shell settings put global ignis_noweb $noweb
adb shell dumpsys package com.google.android.webview com.android.webview | grep -m2 versionName
adb install -r "$apk" >/dev/null; adb shell pm grant $app android.permission.POST_NOTIFICATIONS
main=$(adb shell cmd package resolve-activity --brief $app | tail -n 1 | tr -d '\r')
adb shell am start -W -n "$main" >/dev/null; sleep 10; adb shell am force-stop $app; sleep 40
held() { adb shell "dumpsys activity providers" | tr -d '\r' | grep -E "FontsProvider|$app" | grep -iE "font.*|-> .*$app" | grep -A6 FontsProvider | grep "$app" | sort -u | head -4 | tr '\n' '|'; }
watch() { local t=$SECONDS; while [ $((SECONDS-t)) -lt "$1" ]; do echo "$2 +$((SECONDS-t))s [$(adb shell pidof $app|tr -d '\r')] $(held)"; sleep 1; done; }
kill_gms() { echo "KILL before: $(adb shell pidof $app) held: $(held)"; adb shell 'kill -9 $(pidof com.google.android.gms.persistent)'; sleep 4; echo "AFTER KILL ($1): Ignis is [$(adb shell pidof $app)]"; }
adb shell am start -W -n "$main" | grep Total
watch 25 start
adb shell dumpsys activity providers | grep -A25 "FontsProvider" | head -60
kill_gms "list, noweb=$noweb"
adb shell am start -W -n "$main" >/dev/null; sleep 12
adb shell input tap 500 750; watch 15 mail
kill_gms "mail open, noweb=$noweb"
adb shell dumpsys activity exit-info $app | grep -E "process=|description" | head -12
adb logcat -d -b all | grep -iE "FontLog|fonts.provider|FontsProvider" | cut -c1-260 | head -40
