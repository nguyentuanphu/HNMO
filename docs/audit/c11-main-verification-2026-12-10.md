# C11 Verification Report on `origin/main` (`3d5ca9d7e`, 2026-12-10)

All items checked on `origin/main` (`3d5ca9d7e`, HNMO 1.0.5). Only tests actually run in this session are marked **PASS**.

| Item | Commit on `main` | Test Run | Result |
|---|---|---|---|
| **i004** (release sets latest on hub) | `e1b1e2c54` (1.0.5 workflow) | `hnmobug` `npm test` (`publish-release.test.mts`) | **PASS** (130/130) |
| **i008** (release-conflict step in `CLAUDE.md`) | `3d5ca9d7e` (`CLAUDE.md` §Release checklist) | Inspected `CLAUDE.md` | **PASS** |
| **i012** (build stamp) | `3d5ca9d7e` (`HnmoBuildStamp.cs`) | `HNMO.Tests --filter BuildStamp` | **PASS** |
| **i018** (release smoke / overview cancel) | `79f3f3963`, `e1b1e2c54` | Not run on 1.0.5 release zip | **NOT RUN** |
| **i073, i075, i076–i082, i126** (money/escrow/defaults) | `966d77d62`, `f7848dc28`, `6fe19742c` | `HNMO.Tests` + `HNMO.Web.Tests --filter MoneySwitch` | **PASS** |
| **i089** (host security) | `65031b713` | `HNMO.Launcher.Tests` (204/204 in session) | **PASS** |
| **i091** (Linux arm64 / `.deb`) | `65031b713` | Windows host only (no Linux/arm64 runner) | **BLOCKED (OS)** |
| **i096** (flaky E2E fixes) | `0612fa594` (draft PR #532) | E1–E5 targeted E2E specs 20/20 each | **PASS** (PR #532) |
| **i098** (hub / release) | `3d5ca9d7e` | `hnmobug` `npm test` | **PASS** |
| **i119** (Windows service mode) | `797ffb906` | `HNMO.Tests --filter WindowsServiceMode` | **PASS** |
| **i120, i121, i128** (admin PG lock/culture) | `61f2c642b`, `a27781170` | `HNMO.Web.Tests --filter AdminRedesign` | **PASS** |
| **i141–i144** (snap, balloon, debuff layers) | `e6b6a8b17`, `5bdafe795`, `a24f54723` | `npm run test:unit` (311/311) | **PASS** |
| **i178** (unified Sydney timezone) | `7fde4cd21`, `d1729f505`, `ccfc4d9a2` | `HNMO.Tests` + `HNMO.Web.Tests --filter HostTimeZone` (44/44 combined) | **PASS** |
| **i182** (S9 / web parity) | `42763315c` | `npm run test:unit` | **PASS** |
