# Reconnect with real tickets (audit of PR 463)

Isolated loopback stack (own PostgreSQL cluster, Season 6.3 / Season 9 / Arena game programs, web bridge) and a browser
suite that reconnects with the website's real one-time tickets. Test code only: no product file changes.

```bash
cp .env.example .env                     # optional; defaults match the example
export HNMO_DEVELOPER_HUB=off DOTNET_ROOT=... PATH=$PATH:$DOTNET_ROOT
dotnet publish server/src/Startup/HNMO.Startup.csproj -c Release -o /home/hnmo/rc-publish
dotnet build client/web/bridge/HNMO.Web.csproj -c Release && npm ci --prefix client/web && npm run build --prefix client/web
client/web/tests/reconnect-real/stack.sh boot      # as root it runs the programs as user hnmo; PostgreSQL refuses root
client/web/tests/reconnect-real/stack.sh health
BASE_URL=http://127.0.0.1:8081 npx playwright test -c playwright.reconnect-real.config.ts --workers=1   # in client/web
client/web/tests/reconnect-real/stack.sh stop
```

Set `HNMO_CHROME=/usr/bin/google-chrome` to run with an installed Chrome when Playwright's own browser is missing.

Preflight fails (spec `beforeAll`, `stack.sh`) when the host is not 127.0.0.1, `HNMO_DEVELOPER_HUB` is not `off`, the accounts are
not the seeded `test<N>` accounts, or the database / relay settings point outside the stack. Evidence goes to
`client/web/test-results/reconnect-real/evidence.jsonl` (counts, statuses, timings, ticket hash prefixes only; no cookie,
password, key, ticket, URL fragment or payload). Trace, video and screenshots are off.
