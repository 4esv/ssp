#!/usr/bin/env bash
# Publish src/Ssp.Web, serve it, and run the Playwright tests against it.
#
# Usage: scripts/playwright.sh
# Needs: dotnet, python3. The first run downloads Chromium.
# Set SSP_PLAYWRIGHT_WITH_DEPS=1 to also install system packages (Linux, needs sudo).
set -euo pipefail

cd "$(dirname "$0")/.."
port="${SSP_PORT:-5099}"
out="$(mktemp -d)"

dotnet publish src/Ssp.Web -c Release -o "$out"

# NOTE: #486: python3 -m http.server has a listen queue of 5. A page load overflows it, and a dropped connection waits 1 s, 3 s, 7 s...
python3 - "$port" "$out/wwwroot" >/dev/null 2>&1 <<'PY' &
import functools, http.server, sys
class Server(http.server.ThreadingHTTPServer):
    request_queue_size = 128
handler = functools.partial(http.server.SimpleHTTPRequestHandler, directory=sys.argv[2])
Server(("127.0.0.1", int(sys.argv[1])), handler).serve_forever()
PY
server=$!
trap 'kill "$server" 2>/dev/null || true; rm -rf "$out"' EXIT

for _ in $(seq 1 50); do
  curl -fs "http://127.0.0.1:$port/" >/dev/null && break
  sleep 0.2
done

SSP_BASE_URL="http://127.0.0.1:$port/" \
  dotnet test tests/Ssp.Web.Tests -c Release --filter "FullyQualifiedName~Ssp.Web.Tests.Playwright" --logger "console;verbosity=detailed"
