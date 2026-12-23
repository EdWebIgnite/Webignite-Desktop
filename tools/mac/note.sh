#!/bin/bash
# Puts a text file on the GitHub run as one note: note.sh <title> <file>.
[ -s "$2" ] || { echo "::warning title=$1::Nothing was written."; exit 0; }
printf '::notice title=%s::%s\n' "$1" "$(sed 's/%/%25/g' "$2" | awk '{printf "%s%%0A", $0}')"
