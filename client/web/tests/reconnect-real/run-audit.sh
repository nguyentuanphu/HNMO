#!/usr/bin/env bash
# One pass of the real-ticket reconnect audit on an already booted stack (stack.sh boot): preflight (inside the spec), the
# server invariants, the type check and the browser cases. Prints the SHAs and Sydney times of the run.
set -uo pipefail
HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO="$(cd "$HERE/../../../.." && pwd)"
export HNMO_DEVELOPER_HUB=off BASE_URL="${BASE_URL:-http://127.0.0.1:8081}"
stamp() { TZ=Australia/Sydney date '+%Y-%m-%d %H:%M:%S %Z (%z)'; }
echo "start  $(stamp)"
echo "web/bridge/server sources: $(git -C "$REPO" rev-parse HEAD)"
"$HERE/stack.sh" health || { echo "BLOCKED: stack is not healthy"; exit 3; }
PGPW="$(cat "${HNMO_RC_ROOT:-/home/hnmo/rc}/save/db-password.txt")"
export HNMO_E2E_PG_ADMIN="Host=127.0.0.1;Port=${HNMO_RC_DB_PORT:-55633};Username=postgres;Password=$PGPW;Database=postgres"
echo "== server invariants"; (cd "$REPO" && dotnet test server/tests/HNMO.Tests/HNMO.Tests.csproj -c Release --filter 'FullyQualifiedName~WebLoginTicketTests|FullyQualifiedName~SharedLoginTicketTest|FullyQualifiedName~WebLoginTicketInvariantTests'); echo "exit $?"
echo "== type check"; (cd "$REPO/client/web" && npx tsc -p tsconfig.tests.json --noEmit); echo "exit $?"
echo "== browser cases"; (cd "$REPO/client/web" && npx playwright test -c playwright.reconnect-real.config.ts --workers=1); echo "exit $?"
echo "end    $(stamp)"
