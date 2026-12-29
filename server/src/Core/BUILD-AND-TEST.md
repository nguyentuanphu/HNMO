# HNMO Core Build and Test Guide

Concise reference for building, verifying, and launching the standalone clean-room Core solution (`server/src/HNMO.Core.sln`). For project inventory see [`README.md`](README.md); for wave baseline counts and environment-gated skip breakdowns see [`READINESS.md`](READINESS.md).

## 1. Solution Layout

`server/src/HNMO.Core.sln` contains **50 `.csproj` projects** (52 entries including 2 solution folders):

- **`src/` (31 projects):** libraries, source generators, tooling, and host under `server/src/Core/*/*.csproj`
- **`tests/` (19 projects):** test suites under `server/tests/HNMO.Core.*/*.csproj`

List all projects:

```powershell
dotnet sln server/src/HNMO.Core.sln list
```

## 2. Environment Variables

| Variable | Value / Purpose |
|---|---|
| `HNMO_DEVELOPER_HUB` | Always set to `off` for builds and tests so runs never contact an external developer hub. |
| `HNMO_GAME_DATA` | Optional root containing realm folders (`s6`, `s9`, `arena`, `classic`). When unset, data-dependent tests in `HNMO.Core.Persistence.Initialization.Tests` and `HNMO.Core.Startup.Tests` are skipped cleanly. |
| `HNMO_TEST_POSTGRES` | Optional dedicated PostgreSQL test connection string. When unset, database-dependent tests in `HNMO.Core.Persistence.EntityFramework.Tests` and `HNMO.Core.Startup.Tests` are skipped cleanly. |
| `HNMO_SEASON` | Optional realm selector (`s6`, `s9`, `arena`, or `classic`; defaults to `s6`). |

## 3. Single-Project Build and Test Commands

Always pass `-m:2` and target single `.csproj` files locally to keep memory usage bounded:

```powershell
$env:HNMO_DEVELOPER_HUB = 'off'

# Build a single Core project
dotnet build server/src/Core/Startup/HNMO.Core.Startup.csproj -m:2

# Run targeted test suites
dotnet test server/tests/HNMO.Core.Packets.Tests/HNMO.Core.Packets.Tests.csproj -m:2
dotnet test server/tests/HNMO.Core.Interfaces.Tests/HNMO.Core.Interfaces.Tests.csproj -m:2
dotnet test server/tests/HNMO.Core.GameLogic.Tests/HNMO.Core.GameLogic.Tests.csproj -m:2
dotnet test server/tests/HNMO.Core.Web.Tests/HNMO.Core.Web.Tests.csproj -m:2
dotnet test server/tests/HNMO.Core.Startup.Tests/HNMO.Core.Startup.Tests.csproj -m:2
```

When running the environment-gated suites against real realm data and a dedicated PostgreSQL test database:

```powershell
$env:HNMO_DEVELOPER_HUB = 'off'
$env:HNMO_GAME_DATA = '<game-data-root>'
$env:HNMO_TEST_POSTGRES = '<postgres-test-connection-string>'

dotnet test server/tests/HNMO.Core.Persistence.Initialization.Tests/HNMO.Core.Persistence.Initialization.Tests.csproj -m:2
dotnet test server/tests/HNMO.Core.Persistence.EntityFramework.Tests/HNMO.Core.Persistence.EntityFramework.Tests.csproj -m:2
dotnet test server/tests/HNMO.Core.Startup.Tests/HNMO.Core.Startup.Tests.csproj -m:2
```

Check transitive package vulnerabilities for any project:

```powershell
dotnet list server/tests/HNMO.Core.Web.Tests/HNMO.Core.Web.Tests.csproj package --vulnerable --include-transitive
```

## 4. Packet Generator Drift Check

Verify that the generated C# packets under `server/src/Core/Packets/Generated` match the bundled definitions with zero drift (exit code `0` means clean):

```powershell
dotnet run --project server/src/Core/PacketGenerator/HNMO.Core.PacketGenerator.csproj -m:2 -- `
  --spec-dir server/src/Core/PacketGenerator/Spec/definitions `
  --verify-csharp server/src/Core/Packets/Generated
```

Additional output flags supported by `PacketGenerator`: `--csharp-out`, `--web-out`, and `--desktop-out`.

## 5. Launching the Core Host with Embedded Admin Panel

The embedded Admin Panel is opt-in via `--with-admin-panel` (omitting it preserves the headless host behavior):

```powershell
$env:HNMO_DEVELOPER_HUB = 'off'
$env:HNMO_SEASON = 's6'
$env:HNMO_GAME_DATA = '<game-data-root>'

dotnet run --project server/src/Core/Startup/HNMO.Core.Startup.csproj -m:2 -- --with-admin-panel -autostart
```

- **`AdminPanel:BasePort` (env override `AdminPanel__BasePort`):** When set to a positive non-reserved port and `ASPNETCORE_URLS` is unset, `AdminPanelHostExtensions` binds loopback `BasePort + realm.AdminPortOffset` (`+0` `s6`, `+1` `s9`, `+2` `arena`, `+3` `classic`).
- **`ASPNETCORE_URLS`:** Explicit bind URL override (for example, loopback ephemeral port `0` in tests).
- **Probe endpoint:** `GET /healthz` returns `200 OK` with JSON `{"status":"ok"}`.

## 6. Conventions

- Keep builds at **0 warnings, 0 errors**.
- Core localization resources support English (neutral/base) and Vietnamese (`.vi.resx`) only.
- Package versions are centralized in `server/src/Directory.Packages.props`; analyzers are configured in `server/src/.editorconfig` and `server/src/stylecop.json`.
