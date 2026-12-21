# HNMO Core Parity Harness

Standalone `.NET 10` parity harness skeleton (`Wave 0` enabler) for comparing old and new HNMO Core implementations without changing runtime behavior or touching `server/src/HNMO.sln`.

## Realms & Database Contracts

Mirrors `HNMO.Interfaces.HnmoSeasonInstance`:

| `--realm` key | Display Name | Database Name | Port Offset |
|---|---|---|---:|
| `s6` | Season 6.3 | `hnmo` | `0` |
| `s9` | Season 9 | `hnmo_s9` | `+100` |
| `arena` | Arena | `hnmo_arena` | `+200` |
| `classic` | Classic 0.97d | `hnmo_classic` | `+300` |
| `all` | All four realms | all four above | — |

## Safety Guard

`replay` mode strictly enforces `HNMO_DEVELOPER_HUB=off` (matching `HNMO.Interfaces.DeveloperHubAddress.EnvironmentVariableName`). Unset, empty, `none`, or any URL is refused with exit code `2` so test/replay runs can never report to the live developer hub.

## Runners

### 1. Vector runner (`vector`)
Loads JSON vector files containing `id`, `realm`, `input`, and `expected` (bare array or `{ "handler": "...", "vectors": [...] }` suite object). Executes registered `old` vs `new` handler pairs and reports exact mismatches as:

```text
<id> / <realm> / <input> -> expected <expected> vs actual <actual> [<kind>] (field <path>)
```

Source code of handlers is never printed in reports.

### 2. Packet replay runner (`replay`)
Decoupled reader compatible with existing `server/src/Network/` capture contracts:
- `IPacketCaptureFrameSink` mirrors `HNMO.Network.IPacketCaptureSink.PacketCaptured(ReadOnlySpan<byte>, bool)` (`sent == true` is S2C, `sent == false` is C2S).
- `PacketFrameReader.ReadRawStream` splits concatenated C1/C2/C3/C4 frames using the same header/length rules as `CapturedPacketReader`.
- `PacketFrameReader.ReadCaptureCsv` parses semicolon-delimited analyzer/archive capture files (`ticks;toServer;size;hexBytes[;sequence]`).
- `PacketFrameReader.ReadNormalizedJson` parses normalized JSON frame envelopes.

Compares decrypted S2C byte streams byte-for-byte after applying only the documented normalization allowlist.

#### Documented Packet Normalization Allowlist
- Metadata fields ignored by default:
  - `timestamp` (`PacketFrame.Timestamp` — wall-clock capture delta varies across runs)
  - `connectionId` (`PacketFrame.ConnectionId` — ephemeral connection GUID varies per replay)
  - `sessionId` (`PacketFrame.SessionId` — ephemeral capture session identifier varies per replay)
- Byte-level masks: **none by default**. Volatile in-packet offsets (timestamps, connection IDs, ephemeral session IDs) must be supplied explicitly via `PacketByteMaskRule` (`--rules <json>`), scoped by opcode/subcode and optional realm. A byte is only skipped if both sides match the rule.

### 3. DB snapshot diff runner (`db-diff`)
Compares `pg_dump --schema-only` and `pg_dump --data-only` (`COPY ... FROM stdin` and `INSERT INTO ...`) snapshots across `hnmo`, `hnmo_s9`, `hnmo_arena`, and `hnmo_classic`:
- `--schema-only`: splits SQL statements safely (respecting quotes and dollar-quoted blocks), sorts canonically, and diffs statement multisets.
- `--data-only`: parses table rows, resolves primary keys via `--pk-map` (falling back to `id`/`Id` or full row), sorts by `(table, primaryKey)`, and reports exact row diffs (`<MISSING>` for missing/extra rows).
- Directory mode expects `<db>.schema.sql` and `<db>.data.sql` per realm DB.

#### Documented DB Normalization Allowlist
- Default ignored `pg_dump` boilerplate lines:
  - `-- PostgreSQL database dump` / `-- PostgreSQL database dump complete`
  - `-- Dumped from database version ...` / `-- Dumped by pg_dump version ...`
  - `-- Started on ...` / `-- Completed on ...`
  - `\restrict ...` / `\unrestrict ...`
  - Blank lines and CRLF/LF line-ending differences
- Volatile columns: **none by default**. Ephemeral columns must be explicitly allowlisted via `DbDataColumnRule` (`--rules <json>`). `SELECT pg_catalog.setval(...)` is preserved unless explicitly opted in.

## Build & Test

```powershell
dotnet test -m:1 server/tools/core-parity-harness/HNMO.CoreParityHarness.sln
```

Tests use NUnit `3.14.0` / `NUnit3TestAdapter` `4.6.0` / `Microsoft.NET.Test.Sdk` `18.0.1` to match the repository's existing .NET test stack and offline package cache.

## CLI Examples

```powershell
$env:HNMO_DEVELOPER_HUB = 'off'
dotnet run --project server/tools/core-parity-harness/src -- realms
dotnet run --project server/tools/core-parity-harness/src -- normalization
dotnet run --project server/tools/core-parity-harness/src -- vector --vectors <path> --realm all --handler harness.identity
dotnet run --project server/tools/core-parity-harness/src -- replay --old <old.csv> --new <new.csv> --realm all
dotnet run --project server/tools/core-parity-harness/src -- db-diff --old-dir <old> --new-dir <new> --realm all --mode both
```

Exit codes: `0` = pass, `1` = mismatch(es), `2` = safety guard refusal or usage/input error.
