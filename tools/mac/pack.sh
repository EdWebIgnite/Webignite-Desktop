#!/bin/bash
# Packs a Mac app so it can update itself: pack.sh <the .app> <program> <pack id> <version> <out folder> <name> <channel>. Runs on a Mac.
# The channel keeps the two kinds of Mac apart, so each only finds its own updates: osx is Intel, osx-arm64 an Apple chip.
# Signed "ad hoc", without an Apple account ("-"). vpk has to do it, as it adds its updater to the app first.
set -euo pipefail
command -v vpk > /dev/null || dotnet tool install -g vpk --version "$(sed -n 's/.*Include="Velopack" Version="\([^"]*\)".*/\1/p' Directory.Packages.props)"
export PATH="$PATH:$HOME/.dotnet/tools"
vpk pack --packId "$3" --packVersion "$4" --packDir "$1" --mainExe "$2" --outputDir "$5" --signAppIdentity - --noInst --packTitle "$6" --channel "$7"

# The app to hand out is named by its id inside the zip; people should see its name.
zip=$(ls "$5"/*Portable.zip)
open=$(mktemp -d)
ditto -x -k "$zip" "$open"
[ -d "$open/$6.app" ] || mv "$open"/*.app "$open/$6.app"
rm "$zip"
ditto -c -k --keepParent "$open/$6.app" "$zip"
