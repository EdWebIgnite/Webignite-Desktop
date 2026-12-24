#!/bin/bash
# Puts a text file on the GitHub run as notes (GitHub cuts a long one, so a few): note.sh <title> <file>.
[ -s "$2" ] || { echo "::warning title=$1::Nothing was written."; exit 0; }
sed 's/%/%25/g' "$2" | awk -v title="$1" '
  length(note) + length($0) > 3000 { print "::notice title=" title "::" note; note = "" }
  { note = note $0 "%0A" }
  END { print "::notice title=" title "::" note }'
