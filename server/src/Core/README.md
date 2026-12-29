# HNMO Core

`HNMO.Core` contains the clean-room server rewrite under `server/src/Core/` and its matching test suites under `server/tests/HNMO.Core.*`.

## Standalone Solution

Use `server/src/HNMO.Core.sln` to inspect, restore, build, or test the Core projects independently of legacy projects:

- **`src/` solution folder:** 31 Core library, generator, tooling, and host projects (`server/src/Core/*/*.csproj`)
- **`tests/` solution folder:** 19 Core test projects (`server/tests/HNMO.Core.*/*.csproj`)

List all projects in the solution:

```powershell
dotnet sln server/src/HNMO.Core.sln list
```

## Core Projects (`src/`)

- **Foundation & Contracts:** `Annotations`, `AttributeSystem`, `Interfaces`, `Pathfinding`, `PlugIns`, `PlugIns.Generators`, `SourceGenerators`, `Telemetry`
- **Networking & Packets:** `Network`, `Network.Analyzer`, `PacketGenerator`, `Packets`
- **Data Model & Persistence:** `DataModel`, `Persistence`, `Persistence.Generators`, `Persistence.InMemory`, `Persistence.EntityFramework`, `Persistence.EntityFramework.DesignTime`, `Persistence.SourceGenerator`, `Persistence.Initialization`
- **Game Server & Hosting:** `GameLogic`, `GameServer`, `SmallServers`, `Discord`, `Startup`
- **Web Admin & Editors:** `Web.Shared`, `Web.AdminPanel`, `Web.AdminPanel.Operations`, `Web.AdminPanel.Mcp`, `Web.ItemEditor`, `Web.Map`

## Core Test Projects (`tests/`)

- `HNMO.Core.AttributeSystem.Tests`
- `HNMO.Core.DataModel.Tests`
- `HNMO.Core.Discord.Tests`
- `HNMO.Core.GameLogic.Tests`
- `HNMO.Core.GameServer.Tests`
- `HNMO.Core.GeneratorsAndTelemetry.Tests`
- `HNMO.Core.Interfaces.Tests`
- `HNMO.Core.Network.Analyzer.Tests`
- `HNMO.Core.Network.Tests`
- `HNMO.Core.Packets.Tests`
- `HNMO.Core.Pathfinding.Tests`
- `HNMO.Core.Persistence.EntityFramework.Tests`
- `HNMO.Core.Persistence.Initialization.Tests`
- `HNMO.Core.Persistence.InMemory.Tests`
- `HNMO.Core.Persistence.Tests`
- `HNMO.Core.PlugIns.Tests`
- `HNMO.Core.SmallServers.Tests`
- `HNMO.Core.Startup.Tests`
- `HNMO.Core.Web.Tests`

## Test Environment Variables

- **`HNMO_DEVELOPER_HUB=off`:** Always set when running tests or CI checks so no test run reports telemetry to an external developer hub.
- **`HNMO_GAME_DATA`:** Optional path to realm data folders (`s6`, `s9`, `arena`, `classic`). When unset, data-dependent tests in `HNMO.Core.Persistence.Initialization.Tests` are skipped cleanly.
- **`HNMO_TEST_POSTGRES`:** Optional PostgreSQL connection string used by integration tests in `HNMO.Core.Persistence.EntityFramework.Tests`. When unset, database-dependent tests are skipped cleanly.

## Documentation

- [`BUILD-AND-TEST.md`](BUILD-AND-TEST.md) — build, single-project test commands, `PacketGenerator --verify-csharp`, and embedded Admin Panel launch options
- [`OPS-AND-MIGRATIONS.md`](OPS-AND-MIGRATIONS.md) — four-realm topology, PostgreSQL bootstrap/advisory locking, shared schema DDL, RealmData manifest verification, Discord keys, and rollback runbook
- [`READINESS.md`](READINESS.md) — Wave 6 baseline snapshot, 19/19 test scorecard, environment-gated skip breakdown, and source hygiene audit
- [`WAVE6-CHECKLIST.md`](WAVE6-CHECKLIST.md) — concise Wave 6 completion, live-environment, and owner-decision checklist

## Localization & Conventions

- Core resources support English (neutral/base) and Vietnamese (`.vi.resx`) only.
- Projects use centralized package versions from `server/src/Directory.Packages.props` and StyleCop / threading analyzers from `server/src/.editorconfig` and `server/src/stylecop.json`.
- Target individual projects during local verification when limiting memory usage (for example, `dotnet test server/tests/HNMO.Core.Network.Tests/HNMO.Core.Network.Tests.csproj -m:2`).
