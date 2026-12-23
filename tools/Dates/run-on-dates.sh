#!/usr/bin/env bash
# Runs the tests as if today were each of a list of days, to catch a test or a rule that only breaks on some dates
# (the 1st, a Friday early in a month, the end of February, just after midnight). Linux only: it needs libfaketime
# (apt-get install faketime). Build first; pass the configuration, Release by default.
#
#   tools/Dates/run-on-dates.sh [Release|Debug]
#
# The days: each of the next seven, so a break shows here a week before it would on the day, then the ends of
# months and of the tax year (1 March to the end of February), a leap day, and either side of midnight.
set -uo pipefail
config=${1:-Release}
root=$(cd "$(dirname "$0")/../.." && pwd)
export DOTNET_ROOT=${DOTNET_ROOT:-$(dirname "$(readlink -f "$(command -v dotnet)")")}
export FAKETIME_DONT_FAKE_MONOTONIC=1 # timers and timeouts keep real time; only the date and clock move
export FAKE_UTIME=1 # a date put on a file reads back the same; it works only with the day given as seconds from now, as below

days=()
for ahead in 0 1 2 3 4 5 6 7; do days+=("$(date -d "+$ahead day" '+%Y-%m-%d') 10:00:00"); done
next=$(date -d "$(date '+%Y-%m-01') +1 month" '+%Y-%m')
year=$(date '+%Y')
days+=(
  "$(date -d "$next-01 -1 day" '+%Y-%m-%d') 10:00:00"  # the last day of this month
  "$next-01 10:00:00" "$next-07 10:00:00" "$next-08 10:00:00"
  "$((year + 1))-02-28 10:00:00" "$((year + 1))-03-01 10:00:00" "2028-02-29 10:00:00"
  "$next-01 00:20:00" "$(date -d "$next-01 -1 day" '+%Y-%m-%d') 23:30:00"
)

# Left out here (they run as usual in the main test run): the sync server's tests, whose web host won't start under
# a faked clock; and the ones that time threads or read files' dates, which libfaketime also shifts.
skip=(
  -class- Webignite.Tests.AccountClientTests -class- Webignite.Tests.FinanceSyncTests -class- Webignite.Tests.LicenceTests
  -class- Webignite.Tests.PlannerSyncTests -class- Webignite.Tests.SyncServerAccountTests -class- Webignite.Tests.SharedNumberTests -class- Webignite.Tests.TeamActivityTests -class- Webignite.Tests.FileClearingTests
  -class- Webignite.Tests.StoreClosingTests -class- Webignite.Tests.DataSafetyTests -class- Webignite.Tests.ServerFilesTests
)

failed=()
for day in "${days[@]}"; do
  for suite in Webignite.Tests Webignite.Desktop.Tests; do
    folder="$root/tests/$suite/bin/$config/net10.0"
    output=$(cd "$folder" && faketime -f "$(printf '%+d' $(($(date -d "$day" +%s) - $(date +%s))))" "./$suite" "${skip[@]}" 2>&1)
    summary=$(sed 's/\x1b\[[0-9;]*m//g' <<<"$output" | grep -E 'Total: [0-9]+' | tail -1)
    if [[ -z "$summary" || ! "$summary" =~ Failed:\ 0, ]]; then
      failed+=("$day $suite")
      echo "FAIL  $day  $suite"
      sed 's/\x1b\[[0-9;]*m//g' <<<"$output" | grep -E '\[FAIL\]$' -A3
      [[ -z "$summary" ]] && tail -20 <<<"$output"
    else
      echo "OK    $day  $suite  ${summary##*Total: }"
    fi
  done
done

if ((${#failed[@]})); then
  echo
  echo "${#failed[@]} run(s) failed:"; printf '  %s\n' "${failed[@]}"
  exit 1
fi
echo "Every day passed."
