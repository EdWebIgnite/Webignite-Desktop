#!/bin/bash
# Makes the Mac's kind of icon file from the Windows one: icon.sh <ignis.ico> <out.icns>. Runs on a Mac.
set -euo pipefail
set_=$(mktemp -d)/app.iconset
mkdir "$set_"
sips -s format png "$1" --out "$set_/whole.png" > /dev/null
for size in 16 32 128 256; do
  sips -z $size $size "$set_/whole.png" --out "$set_/icon_${size}x${size}.png" > /dev/null
done
cp "$set_/icon_32x32.png" "$set_/icon_16x16@2x.png"
cp "$set_/icon_256x256.png" "$set_/icon_128x128@2x.png"
rm "$set_/whole.png"
iconutil -c icns "$set_" -o "$2"
