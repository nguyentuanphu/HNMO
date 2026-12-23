# Control API v2 Contract

Shared JSON Schema and canonical 4-realm fixture suite for `/api/control/v2/*` management endpoints.

## Realms

Every realm-scoped payload uses explicit lowercase canonical realm keys:

- `s6` (Season 6.3)
- `s9` (Season 9)
- `arena` (Arena)
- `classic` (Classic 0.97d)

## Error Envelope

All non-2xx `/api/control/v2/*` responses (including `401`/`403` auth denials, validation errors, conflicts, and server failures) return the canonical JSON envelope (`error.schema.json`) without leaking raw exception messages.

```json
{
  "apiVersion": "v2",
  "ok": false,
  "error": "snake_case_code",
  "message": "...",
  "messageVi": "...",
  "details": {}
}
```

Auth errors:
- `401 unauthorized`
- `403 forbidden_peer`
- `403 insufficient_role` (`details: { requiredRole, actualRole }`)

## Files

- `error.schema.json` / `error.fixture.json` — canonical error envelope for all non-2xx `/api/control/v2/*` responses
- `status.schema.json` / `status.fixture.json` — `GET /api/control/v2/status` (`Viewer`)
- `players.schema.json` / `players.fixture.json` — `GET /api/control/v2/players` (`Viewer`)
- `logs.schema.json` / `logs.fixture.json` — `GET /api/control/v2/logs` (`Viewer`)
- `backups.schema.json` / `backups.fixture.json` — `GET /api/control/v2/backups` (`Viewer`); `GET /api/control/v2/backups/{fileName}` requires `Administrator`
- `backup-create.schema.json` / `backup-create.fixture.json` — `POST /api/control/v2/backups` (`Operator`)
- `operation.schema.json` / `operation.fixture.json` — `POST /api/control/v2/realms/{realm}/{start|stop|restart}` (`Operator`), `POST /api/control/v2/restart` (`Administrator`), `GET /api/control/v2/operations/{operationId}` (`Viewer`)
- `update.schema.json` / `update.fixture.json` — `GET /api/control/v2/update` (`Viewer`)
- `update-trigger.schema.json` / `update-trigger.fixture.json` — `POST /api/control/v2/update` (`Administrator`)
- `emergency-lock.schema.json` / `emergency-lock.fixture.json` — `POST /api/control/v2/emergency-lock` (`Operator`, requires typing machine name or configured host label)
- `restore.schema.json` / `restore.fixture.json` — `POST /api/control/v2/restore` (`Administrator`, requires typing machine name or configured host label)
- `host-window.schema.json` / `host-window.fixture.json` — `POST /api/control/v2/host-window/{maintenance|weekend-boost|restart-countdown|restart-countdown/cancel}` (`Operator`)

## Hosts with a shared program

`status.mode` says how the host runs its games:

- `shared`: one program has the admin panel and the server list of all seasons, and each season has its own program. `sharedHost` tells
  whether that program runs (`running`, `state`, `uptimeSeconds`, `crashRestarts24h`) and whether its admin panel and all server lists
  answer (`adminPanelUp`, `connectServerUp`). `healthy` needs it. There is one admin panel (`adminUrl`), not one per realm.
- `perSeason`: the older way, one program with everything per season. `sharedHost` is `null`.

`uptimeSeconds` and `crashRestarts24h` of a realm are those of its own program.

## Backups and restores

- `POST /api/control/v2/backups` takes `{"manual": true}`: such a backup stays when old backups are cleaned up.
- `POST /api/control/v2/restore` starts the games again by itself; `restarted` and `message` tell how that went. A backup of an older
  HNMO without checksums is refused with `409 legacy_backup_unverified` until it is sent with `allowLegacyUnverified: true`.
- A backup is encrypted with the key of its computer. A downloaded copy can only be read with that key.

Both `HNMO` and external fleet managers validate serialized payloads against these schemas and fixtures to catch API shape drift automatically.
