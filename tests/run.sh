#!/usr/bin/env bash
# Runs the suites that need no capture device, sound device or real tape.
set -u
cd "$(dirname "$0")/.."
dotnet build tests -c Release || exit 1
work="$(mktemp -d)"; bad=0
for s in s0 s1 s2 shift rep jump name tone lev stamp; do
  mkdir -p "$work/$s"
  echo "== $s"
  tests/bin/Release/net35/tests.exe "$(cygpath -w "$work/$s")" "$s" || { echo "FAILED: $s"; bad=1; }
done
rm -rf "$work"
exit $bad
