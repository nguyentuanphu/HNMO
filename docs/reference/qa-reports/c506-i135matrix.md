### i135 — Realm switch while the desktop client auto-reconnects: local QA matrix (3 Dec, ~21:20–21:35 AEDT)

Client: PR #509 head `d731cf663` + **local QA-only hooks** (branch `qa/i135-matrix`, `ac4376aec`, not pushed; `MU_ENABLE_CONTROL_SOCKET` builds only). Windows 11 x64, one Main.exe PID for the whole matrix. Fixture: local QA package (own DB 55442, dual Realm behind a QA proxy with greeting hold/release, cut, drop).

| case | runs (S6.3→S9 + S9→S6.3) | result | reconnect ended after the switch |
|---|---|---|---|
| A — switch before the greeting (greeting held by proxy, released after) | 3 + 3 | **PASS 6/6** | 14.6 s (budget CONNECT 10 s + RETRY 5 s); "greeting of an older Realm session ignored" ×6 |
| B — switch when the standby opened (before Begin) | 3 + 3 | **PASS 6/6** | ~60 ms |
| C — switch while Retrying | 3 + 3 | **PASS 6/6** | ~4.6 s (budget RETRY 5 s) |
| D — switch right before TakeStandby | 3 + 3 | **PASS 6/6** | ~5 ms |
| positive control, same Realm | 3 | **PASS 3/3** | back in world, exactly 1 reconnect login |
| negative control C, stale check in `UpdateRetrying` removed | 1 | **fails as expected** | never ends; then the old reconnect logged in over the player's manual login |

Every case: 0 reconnect logins after the switch, no dial to the old game port afterwards, then a manual login with the real Realm selector on the same PID reached the right character/map (24/24). 52/52 game dials `encrypted=1`.
All triggers are **HOOK_ONLY** (QA control command mirroring `CServerSelWin::SwitchRealmByKey` without touching sockets); a player can't switch Realm during a reconnect (the tabs are on the login screen). Not covered: macOS (no Mac), server-side receive counters. Report, logs and re-run commands are stored in the local QA archive (`matrix`).

Also: HNMO package now green on both PRs after the owner's targeted reruns (#509 macos-package was never given a runner; #508 package hit an npm registry timeout).
#509 stays **NO-GO** until Web game tests shards 7/10 are green; i130 HOLD.
