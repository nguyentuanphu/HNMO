# Client Test Matrix — S6 & S9 (I5, 2026-12-10)

Automated vs. manual test coverage for **Season 6.3** and **Season 9** across Web and Desktop.

## Shared (Web + Desktop)

| # | Area | Status | Evidence (`file:line`) |
|---|---|---|---|
| 1 | Entry (website login → server → create/pick char → map, space-in-name validation, switch char/server) | Covered | `client/web/tests/e2e/web-login-ticket.spec.ts:1`, `client/web/tests/e2e/server-choice-seasons.spec.ts:1`, `client/web/tests/web-ui-a1-a5.test.mjs:1` |
| 2 | Pictures (7 classes unequipped + starter gear, icon/ground/worn model sweep S6+S9) | Covered | `client/web/tests/e2e/rage-fighter.spec.ts:1`, `client/web/tests/e2e/item-class-sweep.spec.ts:1`, `client/web/tests/item-models-complete.test.mjs:26`, `client/tests/data/test_item_model_files.cpp:372` |
| 3 | Combat (skills, effects, cooldowns, mana/AG match tooltip & server) | Covered | `client/web/tests/e2e/combat.spec.ts:1`, `client/web/tests/e2e/cooldown.spec.ts:1`, `client/web/tests/e2e/skill-effects-cast.spec.ts:1`, `client/web/tests/skill-cooldowns.test.mjs:1`, `server/tests/HNMO.Tests/SkillCooldownAuditTests.cs:1` |
| 4 | Items (pickup, drag/drop, NPC shop, vault, trade, chaos machine, cash shop, market F6, escrow Shift+F6, jewel bank F7) | Covered | `client/web/tests/e2e/inventory.spec.ts:1`, `shop.spec.ts:1`, `trade.spec.ts:1`, `chaos.spec.ts:1`, `cash-shop.spec.ts:1`, `market.spec.ts:1`, `escrow-contracts.spec.ts:1`, `jewel-bank.spec.ts:1` |
| 5 | Quests/NPCs (accept → live kill counter → turn in; Quarrel 407 & Gatekeeper 408 confirm dialogs) | Covered | `client/web/tests/e2e/quests.spec.ts:1`, `client/web/tests/e2e/muun-window.spec.ts:1`, `server/tests/HNMO.Tests/QuestMonsterKillCountAndAvailableQuestsTest.cs:1` |
| 6 | Events (Blood Castle, Devil Square, Chaos Castle, timetable `H`) | Covered | `client/web/tests/e2e/events-instance.spec.ts:1`, `client/web/tests/e2e/timetable.spec.ts:1`, `server/tests/HNMO.Web.Tests/AdminBugsH1ToH5Tests.cs:1` |
| 7 | Connection (relog exact cell, drop network → auto-reconnect) | Covered | `client/web/tests/e2e/reconnect.spec.ts:1`, `server/tests/HNMO.Tests/NoriaReconnectPositionTimelineTests.cs:1` |
| 8 | Admin → game (EXP rate, item drops, map spawns, announcements) | Covered | `client/web/tests/e2e/admin-website-settings.spec.ts:1`, `server/tests/HNMO.Web.Tests/AdminBugsH1ToH5Tests.cs:1` |
| 9 | Language (EN + VI complete) | Covered | `client/web/tests/e2e/language.spec.ts:1`, `client/web/tests/e2e/public-vietnamese.spec.ts:1`, `client/web/tests/control-localization.test.mjs:16` |

## Web Only

| Area | Status | Evidence (`file:line`) |
|---|---|---|
| Desktop Chrome/Edge + Mobile portrait/landscape overflow | Covered + Added | `client/web/tests/e2e/mobile-hud.spec.ts:1`, `phone-320.spec.ts:1`, **Added:** `client/web/tests/e2e/mobile-emulation.spec.ts:1` |
| Performance (first-load time & town FPS) | Covered | `client/web/tests/e2e/perf-report.spec.ts:1` |
| Cache (new bundle after update, no stale `index.html`/JS) | Covered | `client/web/tests/sw-game.test.mjs:1` |
| Tailscale (`100.64.0.0/10` and `*.ts.net`) | Covered (I3) | `client/web/launcher-tests/TailscaleTests.cs:1` |

## Desktop Only

| Area | Status | Evidence (`file:line`) |
|---|---|---|
| C7 Host-served updates (SHA-256 + minVersion) | Covered | `client/web/launcher-tests/ClientUpdateTests.cs:1` |
| Themes (`legacy` / `modern` / `s9` + S9 windows) | Covered | `client/tests/data/test_s9_frame_layout.cpp:665`, `client/tests/ui/test_rml_preview.py:1` |
| Tray app (`Start HNMO.exe`) | Covered | `client/web/launcher-tests/TrayStateTests.cs:1` |
| **Manual before each release** | **Manual** | Real iPhone Safari + Tailscale; Android Chrome PWA install; Windows SmartScreen; `HNMO-client.zip` unzip + `hnmo-server.json` connect; two-monitor resolution/fullscreen; 1–2 h desktop soak |
