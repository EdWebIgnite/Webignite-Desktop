#!/bin/bash
# Turns a published folder into a Mac app: bundle.sh <published folder> <program> <name on screen> <id> <version> <out folder> [icon.icns]
# Signed "ad hoc": a free signature that says nothing about who made it, which is enough for a Mac to run it once the
# person has allowed it (docs/mac.md). Runs on a Mac.
set -euo pipefail
from=$1 program=$2 name=$3 id=$4 version=$5 out=$6 icon=${7:-}
app="$out/$name.app"
rm -rf "$app"
mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources"
cp -R "$from/." "$app/Contents/MacOS/"
[ -n "$icon" ] && cp "$icon" "$app/Contents/Resources/app.icns"
sed -e "s|@PROGRAM@|$program|g" -e "s|@NAME@|$name|g" -e "s|@ID@|$id|g" -e "s|@VERSION@|$version|g" "$(dirname "$0")/Info.plist" > "$app/Contents/Info.plist"
chmod +x "$app/Contents/MacOS/$program"
codesign --force --deep --sign - "$app"
codesign --verify --deep "$app"
ditto -c -k --keepParent "$app" "$out/$name.zip"
