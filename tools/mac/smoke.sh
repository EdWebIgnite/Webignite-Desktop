#!/bin/bash
# Starts the finished app twice on data of its own, to see that it opens, stays open, and reads its data again the
# second time: smoke.sh <the .app> <folder>. Says what it found in <folder>/smoke.txt. Runs on a Mac.
set -uo pipefail
app=$1 out=$2 failed=0
mkdir -p "$out"
export WEBIGNITE_DATA_DIR="$out/data"
say() { echo "$1  $2" | tee -a "$out/smoke.txt"; [ "$1" = ok ] || failed=1; }
for start in first second; do
  "$app/Contents/MacOS/Webignite" > "$out/$start.log" 2>&1 &
  pid=$!
  sleep 30
  if kill -0 $pid 2> /dev/null; then say ok "the $start start is still open after 30 s, $(( $(ps -o rss= -p $pid) / 1024 )) MB"; else say FAIL "the $start start stopped: $(tail -c 1500 "$out/$start.log")"; fi
  screencapture -x "$out/$start.png"
  kill $pid 2> /dev/null; wait $pid 2> /dev/null
done
if [ -s "$WEBIGNITE_DATA_DIR/vault.key" ] && [ -s "$WEBIGNITE_DATA_DIR/webignite.db" ]; then say ok "its data and key are there"; else say FAIL "no data or key was made"; fi
if cat "$WEBIGNITE_DATA_DIR"/logs/*.log > "$out/app.log" 2> /dev/null && [ -s "$out/app.log" ]; then say FAIL "the app logged: $(head -c 3000 "$out/app.log")"; else say ok "nothing in the app's log"; fi
hello='{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"smoke","version":"1"}}}'
answer=$( (echo "$hello"; sleep 5) | "$app/Contents/MacOS/Webignite.Connector" 2> "$out/connector.log" | head -c 400)
case "$answer" in *Ignis*) say ok "the connector answers" ;; *) say FAIL "the connector said: $answer $(head -c 800 "$out/connector.log")" ;; esac
codesign -dv "$app" 2>&1 | grep -E "Signature|flags" | sed 's/^/      /' | tee -a "$out/smoke.txt"
exit $failed
