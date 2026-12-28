#!/usr/bin/env bash
# Usage: scripts/smoke-live.sh <base-url>
# Checks a deployed ssp site with curl. Exits non-zero and prints the failing URL.
set -uo pipefail

if [ $# -ne 1 ]; then
  echo "usage: $0 <base-url>" >&2
  exit 2
fi
base="${1%/}"
fail=0

bad() {
  echo "FAIL $1: $2" >&2
  fail=1
}

status() { curl -s -o /dev/null -w '%{http_code}' --max-time 20 "$1"; }

# Home page: 200 and the title.
page="$(mktemp)"
trap 'rm -f "$page"' EXIT
code="$(curl -s -o "$page" -w '%{http_code}' --max-time 20 "$base/")"
if [ "$code" != "200" ]; then
  bad "$base/" "status $code, expected 200"
elif ! grep -q '<title>SSP: design and simulate guitar pedal circuits</title>' "$page"; then
  bad "$base/" "the title does not name the app"
fi

# SPA fallback routes.
for path in /editor /gallery; do
  code="$(status "$base$path")"
  [ "$code" = "200" ] || bad "$base$path" "status $code, expected 200"
done

# The rendered documents.
# The static host rewrites paths without a dot to the app, so check the file itself.
docs="$(mktemp)"
trap 'rm -f "$page" "$docs"' EXIT
code="$(curl -s -o "$docs" -w '%{http_code}' --max-time 20 "$base/docs/index.html")"
if [ "$code" != "200" ]; then
  bad "$base/docs/index.html" "status $code, expected 200"
elif ! grep -q 'docs\.css' "$docs"; then
  bad "$base/docs/index.html" "body does not link docs.css (app shell?)"
fi

# First fingerprinted runtime script named in the page.
js="$(grep -oE '_framework/dotnet\.[A-Za-z0-9]{10}\.js' "$page" | head -n 1)"
if [ -z "$js" ]; then
  bad "$base/" "no fingerprinted _framework/dotnet.*.js in the page"
else
  code="$(status "$base/$js")"
  [ "$code" = "200" ] || bad "$base/$js" "status $code, expected 200"
fi

# Each style sheet of the site named in the page.
sheets="$(grep -oE 'css/[A-Za-z0-9.]+\.css\?v=[0-9a-f]+' "$page")"
[ -n "$sheets" ] || bad "$base/" "no style sheet with its hash in the page"
for css in $sheets; do
  code="$(status "$base/$css")"
  [ "$code" = "200" ] || bad "$base/$css" "status $code, expected 200"
done

# Cross-origin isolation headers.
headers="$(curl -s -o /dev/null -D - --max-time 20 "$base/" | tr -d '\r')"
for h in Cross-Origin-Opener-Policy Cross-Origin-Embedder-Policy; do
  echo "$headers" | grep -qi "^$h:" || bad "$base/" "missing header $h"
done

if [ "$fail" -eq 0 ]; then
  echo "OK $base"
fi
exit "$fail"
