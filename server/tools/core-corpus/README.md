# HNMO Core Packet Capture Corpus Tooling

Manifest, recording guide, and validation/redaction checks for the HNMO Core Wave 0 deterministic packet capture corpus.

> **Security & Storage Rule**
> - Store recorded captures **only** in the private `HNMspare core-corpus/` directory.
> - **Never** commit packet captures, raw `.mucap` logs, or unredacted `session.json` files into the public `HNMO` repository.
> - Archived sessions contain **decrypted login packets in plaintext** (see `NetworkObservationOptions.cs`). Always use synthetic QA accounts, never real passwords, tokens, or live player traffic.
> - **Never** touch owner preview ports `28080` / `28095` or `HNMO-108-owner-preview-data*`.

## Files in this folder

| File | Purpose |
|---|---|
| `corpus-manifest.json` | Canonical scenario matrix across all 4 realms (`s6`, `s9`, `arena`, `classic`) and both clients (`desktop`, `web`), with explicit `na` reasons (for example Castle Siege is `s6`/`s9` only). |
| `validate_corpus.py` | Python 3 stdlib validator checking manifest integrity, recording metadata (`realm`, `client`, `scenario`, `seed`, `clockUtc`, `hubOff: true`), `.mucap` row format, per-realm/per-client coverage gaps, and forbidden content (non-loopback IPs, secrets/tokens/keys, local paths, banned 3-letter token). |
| `test_validate_corpus.py` | `unittest` suite covering manifest integrity, full synthetic corpus pass, missing scenario detection, `hubOff` rejection, and secret/IP/path/banned-token rejection. |

## How Packet Capture Works in HNMO

1. **`IPacketCaptureSink`** (`server/src/Network/IPacketCaptureSink.cs`): receives complete, decrypted frames via `PacketCaptured(ReadOnlySpan<byte> packet, bool sent)` on the connection network thread. Zero overhead when no sink is registered. Note the direction flag:
   - `sent == true` means server-to-client (`ToServer = false`).
   - `sent == false` means client-to-server (`ToServer = true`).
2. **`CapturedPacketReader`** (`server/src/Network/CapturedPacketReader.cs`): re-frames outgoing `PipeWriter` bytes into complete packets (`MaxPacketSize = ushort.MaxValue`) through a non-blocking pipe (`pauseWriterThreshold: 0`, `resumeWriterThreshold: 0`) so capturing never stalls gameplay.
3. **`Connection`** (`server/src/Network/Connection.cs`): `AddCaptureSink` / `RemoveCaptureSink` attaches/detaches `CapturedPacketReader` on packet boundaries via `ExtendedPipeWriter.PendingCaptureWriter` for outgoing packets, and emits incoming complete packets in `ReadPacketAsync`.
4. **`PacketCaptureService`** (`server/src/Network/Analyzer/PacketCaptureService.cs`): discovers in-process `IConnectionSource` servers and manages reference-counted `LiveCapturedConnection` buffers (`DefaultMaximumPacketCount = 5000`, overridden by `SystemConfiguration.NetworkAnalyzerLiveBufferSize`).
5. **`PacketArchive` & `ArchivedSessionWriter`** (`server/src/Network/Analyzer/Archive/`): saves `session.json` (`ArchivedSessionMetadata`) and rolling `part-NNN.mucap` files (bounded queue capacity `10000`; sequence numbers expose any drops in `DroppedPacketCount`).
6. **`.mucap` wire format** (`CapturedConnectionExtensions.cs` / `ArchivedSessionWriter.cs`):
   - Line 1: session start UTC timestamp (ISO-8601 `"O"` for archived sessions).
   - Packet rows: `<ticks>;<toServer>;<size>;<space-separated uppercase hex>[;<sequence>]`

## Isolated QA Server Ports & Environment

Always disable the developer hub before launching any QA server:

- `HNMO_DEVELOPER_HUB=off` (`DeveloperHubAddress.Resolve` disables telemetry and update checks; use `off` on Windows because empty variables are dropped).
- `HNMO_SEASON=s6|s9|arena|classic` (`HnmoSeasonInstance`; validated at startup by `Program.TryValidateRequestedSeason`).
- `HNMO_PORT_OFFSET=3000` (read by `Program.DeterminePersistenceContextProviderAsync` in `-demo` in-memory mode; total offset is `HNMO_PORT_OFFSET + HnmoSeasonInstance.PortOffsetFor(current)`).
- `-devfast` (or `HNMO_DEV_FAST=1`): resolves advertised IP to loopback and enables autostart (`StartupDevPreset`).
- `HNMO_TEST_ACCOUNTS=1` (enabled automatically with `-demo`): seeds synthetic test accounts only (`test0`..`test9`, `test300`, `test400`, `testgm`, `testgm2`, etc.).
- Optional `HNMO_ACTOR_PORT`: enables loopback `ActorControlService` for multi-player scenarios (party, trade, guild, duel, Chaos Castle, Illusion Temple, Castle Siege, Arena matches).

| Realm (`HNMO_SEASON`) | Base offset | DB name | QA connect port (`HNMO_PORT_OFFSET=3000`, `-demo`) | QA admin port offset |
|---|---:|---|---:|---:|
| `s6` (Season 6.3) | `+0` | `hnmo` | `47406` | `18095` (`+0`) |
| `s9` (Season 9) | `+100` | `hnmo_s9` | `47506` | `18096` (`+1`) |
| `arena` (Arena) | `+200` | `hnmo_arena` | `47606` | `18097` (`+2`) |
| `classic` (Classic 0.97d) | `+300` | `hnmo_classic` | `47706` | `18098` (`+3`) |

> Note: In PostgreSQL mode, `HNMO_PORT_OFFSET` is **not** applied by `Program.cs`; instead `MoveSeasonNinePortsAsync` shifts secondary realm ports once on first database creation using `HnmoSeasonInstance.PortOffsetFor`. For isolated DB runs, configure dedicated non-conflicting ports and a throwaway database, never live or preview ports.
> Also enable `S6EventsPlugIn` (for `event_s6_extras` on `s6`) and `SeasonNineEventsPlugIn` (for `event_s9_*` on `s9`), since both ship with `IDisabledByDefault`.

## Step-by-Step Recording Guide

### 1. Start an isolated QA server (`-demo` example)

PowerShell (substitute `s6`, `s9`, `arena`, or `classic` for `$season` and the matching admin port from the table above):

```powershell
$env:HNMO_DEVELOPER_HUB = "off"
$env:HNMO_PORT_OFFSET   = "3000"
$env:HNMO_SEASON        = "s6"
$env:HNMO_TEST_ACCOUNTS = "1"
$env:ASPNETCORE_URLS    = "http://127.0.0.1:18095"
dotnet run --project server/src/Startup/HNMO.Startup.csproj -- -demo -devfast
```

Bash:

```bash
HNMO_DEVELOPER_HUB=off \
HNMO_PORT_OFFSET=3000 \
HNMO_SEASON=s6 \
HNMO_TEST_ACCOUNTS=1 \
ASPNETCORE_URLS="http://127.0.0.1:18095" \
dotnet run --project server/src/Startup/HNMO.Startup.csproj -- -demo -devfast
```

For `s6` or `s9` event suites that require plug-ins disabled by default, toggle them on in the isolated QA Admin Panel (never on production or preview instances) before recording.

### 2. Record each scenario into private `HNMspare core-corpus/`

1. Create a folder per recording under your private `HNMspare core-corpus/` directory:
   `<corpus-root>/<realm>/<client>/<scenario>/`
2. Attach an `IPacketCaptureSink` / observation session (`ArchivedSessionWriter`) to the synthetic QA account connection.
3. Run the scenario end-to-end with synthetic accounts only, recording fixed seed and UTC start clock (`clockUtc`).
4. Close the session cleanly so `part-NNN.mucap` flushes and `session.json` records `EndTimestamp`, `PacketCount`, and `DroppedPacketCount`.
5. Repeat for every required `(realm, client, scenario)` cell in `corpus-manifest.json`.
   - `castle_siege` is required for `s6` and `s9` only; `arena` and `classic` are explicitly marked `na` in the manifest with reasons.
   - Arena policy-refusal notices (`Trade`, `Store`, `Drop`, `PickUp`, `Warp`, `Command`, `CashShop`, `Vault`) are captured under `arena_rules_refusal` on `arena`.
   - Classic 0.97d covers DW/DK/Elf/MG classes, Blood Castle 1-6, Devil Square 1-4, and 0.97d invasions only.

### 3. Redact before saving

Before keeping a capture in `HNMspare core-corpus/`:

- Replace any non-loopback `RemoteEndPoint` / host values with `127.0.0.1` (or `::1`).
- Scrub/redact plaintext login credential payloads and any accidental password, bearer token, API key, JWT, or PEM key bytes.
- Remove any local filesystem paths from `metadata.json`, `session.json`, logs, or filenames.
- Verify no restricted 3-letter abbreviation appears anywhere in metadata, filenames, or packet text payloads.
- Do not include real player accounts, emails, or production database exports.

### 4. Write `metadata.json`

Every recording directory must contain `metadata.json` with all six required fields (`hubOff` must be strictly JSON boolean `true`):

```json
{
  "realm": "s6",
  "client": "web",
  "scenario": "walk",
  "seed": 42,
  "clockUtc": "2026-01-01T00:00:00Z",
  "hubOff": true,
  "remoteEndPoint": "127.0.0.1",
  "accountAlias": "qa_synthetic_01"
}
```

### 5. Validate manifest and corpus

Validate the manifest schema and hygiene only (safe in public CI):

```bash
python server/tools/core-corpus/validate_corpus.py --check-manifest-only
```

Validate a complete private corpus directory (fails on missing scenarios, bad metadata, `hubOff != true`, malformed `.mucap`, non-loopback IPs, secrets, local paths, or banned tokens):

```bash
python server/tools/core-corpus/validate_corpus.py --corpus "<path-to-HNMspare-core-corpus>"
```

Check an in-progress corpus without failing on coverage gaps (still enforces metadata and hygiene checks):

```bash
python server/tools/core-corpus/validate_corpus.py --corpus "<path-to-HNMspare-core-corpus>" --allow-partial --json
```

Run the unit tests:

```bash
python -m unittest discover -s server/tools/core-corpus -v
```
