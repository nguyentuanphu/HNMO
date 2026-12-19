# Control API v2 Contract

Shared JSON Schema and canonical 4-realm fixture suite for `/api/control/v2/*` management endpoints.

## Realms

Every realm-scoped payload uses explicit lowercase canonical realm keys:

- `s6` (Season 6.3)
- `s9` (Season 9)
- `arena` (Arena)
- `classic` (Classic 0.97d)

## Files

- `status.schema.json` / `status.fixture.json` — `GET /api/control/v2/status` (`Viewer`)
- `players.schema.json` / `players.fixture.json` — `GET /api/control/v2/players` (`Viewer`)
- `logs.schema.json` / `logs.fixture.json` — `GET /api/control/v2/logs` (`Viewer`)
- `backups.schema.json` / `backups.fixture.json` — `GET /api/control/v2/backups` (`Viewer`)

Both `HNMO` and external fleet managers validate serialized payloads against these schemas and fixtures to catch API shape drift automatically.
