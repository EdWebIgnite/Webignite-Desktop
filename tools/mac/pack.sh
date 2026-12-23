#!/bin/bash
# Packs a Mac app so it can update itself: pack.sh <the .app> <program> <pack id> <version> <out folder>. Runs on a Mac.
# Signed "ad hoc", without an Apple account ("-"). vpk has to do it, as it adds its updater to the app first.
set -euo pipefail
command -v vpk > /dev/null || dotnet tool install -g vpk --version "$(sed -n 's/.*Include="Velopack" Version="\([^"]*\)".*/\1/p' Directory.Packages.props)"
export PATH="$PATH:$HOME/.dotnet/tools"
vpk pack --packId "$3" --packVersion "$4" --packDir "$1" --mainExe "$2" --outputDir "$5" --signAppIdentity - --noInst
