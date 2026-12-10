# i145 — Noria `[219, 132]` → `[172, 111]` Reconnect Timeline (Cases A–D)

Why a character at Noria `[219, 132]` can reconnect at Noria's safezone gate `[172, 111]` (`ExitGate` of Noria `SafezoneMap`):

| Case | Scenario | Server / Persistence / Client Timeline | Resulting Coordinates |
|---|---|---|---|
| **A** | Stationary on a walkable Noria cell (`[219, 132]`) | 1. Client `Walker` finishes walk → `MoveAction` updates `player.Position` → `Character.PositionX = 219, PositionY = 132` (`Player.cs:477`).<br>2. Disconnect persists `Account` + `Character` (`PositionX=219, PositionY=132`).<br>3. Reconnect calls `PlayerMapTransitions.EnterMapAsync()` (`PlayerMapTransitions.cs:258`): `WalkMap[219, 132]` is `true` → `ResynchronizeAfterMapChangeAsync()` (`PlayerMapTransitions.cs:287`). | `[219, 132]` (preserved) |
| **B** | S6.3 → S9 → S6.3 | 1. S6.3 (`hnmo` DB) and S9 (`hnmo_s9` DB) store separate `Character` rows (`GameLauncher.SeasonDatabaseName`, `GameLauncher.cs:772`).<br>2. If the same DB is reused and the saved map is inactive (`IsActive == false`), `Player.MoveOutOfInactiveMap` (`Player.cs:2175-2193`) moves the character to `targetMap.GetSafezoneGate()`. | `[219, 132]` in separate DBs; `[172, 111]` safezone if map inactive |
| **C** | Dead & respawn / disconnect while dead | 1. On death, `Player.IsAlive = false` and `RespawnAsync` / `GetSpawnGateOfCurrentMapAsync()` (`PlayerMapTransitions.cs:311`) selects Noria's safezone `ExitGate`.<br>2. Client receives `MapChange` / `Respawn` to `[172, 111]`. | `[172, 111]` (safezone gate) |
| **D** | Blocked saved cell (`!Terrain.WalkMap[x, y]`) | 1. On reconnect, `PlayerMapTransitions.cs:279-284` checks `!player.CurrentMap.Terrain.WalkMap[PositionX, PositionY]`.<br>2. If `false` (e.g. obstacle/out-of-safezone-edge or unacknowledged walk), `RecoverFromBlockedSpawnAsync()` warps to Noria's safezone `ExitGate` (`[172, 111]`). | `[172, 111]` (safezone gate) |
