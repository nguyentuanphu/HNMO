# 1.0.8 soak plan (i231)

Status: **plan, not yet run.** It starts when the must-have PRs are on `main` and a release
candidate package is built: #677, #660, Classic (i249/i292), i263 Part 2 and i122.
Owner decisions this plan follows (15 Dec, i231):
- Use the server bot feature (`BotFeaturePlugIn` / `BotManager`), not the C5 test-tool bots: those
  never enter the game.
- Start with 50 bots, then 100–150.
- Use Lv1 characters for the first-hour path and Lv400 full-set characters for load.
- Run 24–48 h with one real web session and one real desktop session.
- A crash or data-loss finding stops the run and gets fixed before the release.

The rows to cover come from `docs/qa/coverage-matrix.md` (#690). This plan says how to drive them
over a long run and what to record.

## 1. Setup

| Item | Value |
|---|---|
| Build | The 1.0.8 release candidate package (Windows host), from the exact commit to be signed. Record the SHA. |
| Realms on | S6.3, S9 and Arena. Classic 0.97d too if it is merged; if it is not, record "Classic not in build". |
| Bots | `BotConfiguration`: `Enabled` true; `NumberOfAccounts` 10 × `MaxCharactersPerAccount` 5 = 50 bots; `BotCapacityPercent` 60 and `MinOnlineSharePercent` 60 (defaults); `ForbidBossAndGoldenTargets` true. |
| Bot step-up | After hour 6, if hours 0–6 are clean: `NumberOfAccounts` 20 (100 bots), then 30 (150 bots) at hour 12. |
| Real sessions | One web client session (desktop browser) and one desktop client session, each on a separate test account. Accounts come from the admin panel test tools, never from real player data. |
| Database | Real PostgreSQL, one database per realm (`hnmo`, `hnmo_s9`, `hnmo_arena`, and `hnmo_classic` if Classic is in the build). |
| Not used | The owner's own save, the production database, the VPS and production storage. |

## 2. Hourly record (one row per hour, per realm)

| Measure | Source | Pass condition |
|---|---|---|
| Server alive | Host window summary (`/api/control/host-window/summary`): every enabled realm shows running | All enabled realms running |
| Players online | Same summary, online count per realm | Bots online ≥ 60 % of the population per realm after warm-up |
| Host memory (MB) | Same summary, `ramUsedMb`; plus each game server process working set from the OS | Grows less than 10 % per 6 h after hour 2 (no steady climb) |
| CPU | OS process monitor, 1-min average | No realm pinned at 100 % for more than 5 min |
| Log errors | `/api/control/logs?file=all&q=[Error]&lines=1000` and the same with `q=[Fatal]` (the call without a query returns only the last 120 server and 60 database lines); also check the `files` list for new log files. Count the lines per realm since the last hour | 0 `[Fatal]`; each `[Error]` gets a note (known or new) |
| Database | Size of each realm database; count of open connections | No connection leak (count stable) |
| Web client | Browser task manager memory and FPS during 2 min of play | Memory stable; FPS ≥ 30 on the test PC |
| Desktop client | Process memory and FPS during 2 min of play | Memory stable; no freeze when switching realm |

## 3. Player paths (real sessions, repeated every 4 h)

Run each path on S6.3, S9 and Arena (and Classic if it is in the build). Mark it pass, fail or not testable, citing the coverage-matrix row.

1. Sign in on the website, go to Play, pick a realm and a channel. The game must not ask for the account again (i265).
2. Create a Lv1 character and play the first hour: starter kit delivered, first quests, potions, warp.
3. Lv400 full-set character: hunt on a bot map for 10 min next to bots, then a party with a bot, then a trade with the other real session.
4. Switch realm from the server list on the web and on the desktop: no freeze, and the world names match the host's settings (i263).
5. VIP: daily bonus once per host day, per realm (#689); the web VIP page shows the right realm.
6. Arena: the realm follows Arena rules; it is entered only while S6.3 and S9 are on.
7. Chat, whisper and guild chat across both real sessions.

## 4. Fault drills (once each, logged with the time)

| Drill | When | Expected |
|---|---|---|
| Restart one realm (the S6.3 row's "Restart" button on the server control page, not "Restart all") | Hour 3 | That realm comes back. The other realms keep running. Start and Stop stay usable (1.0.7 known issue 1). |
| Restart all | Hour 8 | All realms back; bots respawn; real sessions can sign in again; at most 1 min of progress lost. |
| Turn S9 off, then on again | Hour 10 | Players see S9 as closed, then open again; Arena follows the admission rule (#677). |
| Backup now, then restore into a copy | Hour 14 | The backup lists every realm database. A restore into a scratch copy succeeds and the character counts match (i273). |
| Kill the network for 60 s on the real web session | Hour 16 | The client reconnects or shows a clear message; no duplicated items. |
| Per-IP login limit | Hour 18 | With a limit of 2, a 3rd login from the same IP is refused, and Anti-Cheat does not need to be on (i250). |
| Update check | Hour 20 | The update screen shows "Preparing" before the plan (i295), and nothing is applied during the soak. |

## 5. Stop rules
- **Stop at once:** a server crash, a lost or duplicated item or currency, a broken save, or a realm that does not come back after a restart. Post on #506 with the hour, the realm and the log lines. Fix the problem, then restart the soak from hour 0.
- **Note and continue:** visual glitches, wrong text, and errors already filed (for example i222).
- **Finish:** at least 24 h with all hourly rows passing and every drill passing. Run 48 h if the owner asks.

## 6. Report
At the end, post on #506:
- the SHA;
- hours run and peak bots;
- the hourly table as a summary (min/max memory per realm, error counts);
- the result of each path and drill;
- open findings, each with an issue id.

Screenshots go to the owner directly, not into the repo.
