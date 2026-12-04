# VPS IP change: desktop-client fixes and local QA (4 Dec 2026, ~04:00–05:00 AEDT)

Worktree D:\WorkSpace\HNMO-iprediscovery, branch `claude/ip-rediscovery` on `d37896e6f` (PR #509 head). **Local only — not pushed** (the VPS brief asks for local changes only).

| SHA | Commit |
|---|---|
| `b6f089334` | fix(client): bound the /u host copy and the ConnectionInfo address decode |
| `67b298c41` | feat(launcher): pass the profile's host name to Main.exe, not a pre-resolved IPv4 |
| `89611071f` | feat(client): bounded rediscovery of a moved game server during the in-game reconnect |
| `ee03bf892` | test(client): drop the ';' that cut a standby test case name in two for CTest (pre-existing) |

QA build only: `qa/ip-rediscovery` @ `37ad55dc4` = product commits + the i135 `qa-reconnect` hooks (`ac4376aec`) with rediscovery counters; `MU_ENABLE_CONTROL_SOCKET` builds only; not for the PR. QA Main.exe SHA-256 `a3290c8d5c481e31336e5231464659640f86ccf1651a8faf1e768412a247f9a1`. No system DNS/hosts/adapter/firewall change; no live ports.

## Results
| # | Item | Result | Where / evidence |
|---|---|---|---|
| 1a | `/u` bounded copy | PASS | Winmain.cpp:902,916 buffer 50 → 256; `Core::Platform::CopyServerHost` refuses empty/NUL/too long, logs `> /u server host refused (...)`, falls back to config.ini; `test_server_port` 3/3 |
| 1b | ConnectionInfo decode bounded | PASS | `ConnectionInfoPacket.h` DecodeConnectionInfo: ≥22 bytes, C1 .. F4 03, header length ≥22, NUL within 16 address bytes, printable ASCII, port ≠ 0; WSclient.cpp:613-623; logs `[ReceiveServerConnect] malformed ConnectionInfo refused`; `test_connection_info_packet` 5 cases |
| 2 | Launcher passes the host name | PASS | Launcher.cs:27,83 `ClientHost` (as written, ≤255 chars; still resolved once only to refuse an unresolvable host and for the legacy registry value); client resolves names via the OS on every dial (DeferredTcpPipe.cs:141-145); launcher tests 60/60 |
| 3 | Bounded rediscovery | PASS (unit + QA) | ReconnectManager.cpp:519-724, Rediscovery.h; `test_rediscovery` 5 cases |
| 4a | Cutover 127.0.0.2 → 127.0.0.3 | PASS | back in world 9.86 s after the old origin dropped; 1 rediscovery, 1 login |
| 4b | Rollback .3 → .2 | PASS | 9.85 s; 1 rediscovery, 1 login |
| 4c | Cap (no origin answers) | PASS | login screen after 36.6 s; 3 rediscoveries, 0 logins, no dials 15 s later |
| 4d | Same-IP drop/restore | PASS ×2 | 0.91 s, 0.99 s; 0 rediscoveries, 1 login |
| – | ctest network (181) | PASS (180/181 first run) | `deferred_tcp_pipe` (.NET self-check, untouched) failed once under load, passed alone |

Every game dial `encrypted=1`, every connect dial `encrypted=0`; one Main.exe PID (52832).

## Design
- Server ID cached with the game server (`ConsumeValidPendingServerChoice(int* serverIdOut)` RealmDiscovery.cpp:924 → `ConnectAttempt::serverId` → `CacheServer(ip, port, generation, serverId)` ReconnectManager.cpp:86).
- `OnFailedDial` (:519) counts standby timeout/close (Probing), no greeting/closed (Connecting), ConnectForLogin failure (Retrying); `RediscoveryBudget`: dial again / rediscover after 2 failures in a row / give up after 3 rediscoveries; a greeting or open standby resets.
- `StartRediscovery` (:542) opens a separate unencrypted ConnectServer connection to the original `szServerIpAddress:g_ServerPort` (host name re-resolved), never SocketClient, never a login; `HandleRediscoveryPacket` (:586) sends `ConnectionInfoRequest(serverId)` once on hello; list/busy/malformed/closed/10 s timeout spends that rediscovery.
- `CheckRediscovery` (:641) applies the answer only while active and the Realm generation is current (else ends, like IsStaleRealmSession); next dial goes through the unchanged standby/TakeStandby/one-login path.
- `GiveUp` (:708) → login screen (between frames via Begin() in world); Cancel during Rediscovering tears down between frames.
- **Trade-off (owner decision):** a server down for more than ~35 s, even at the same IP, now ends at the login screen instead of probing forever (the requested cap).

## QA setup
Package D:\WorkSpace\qa-i129-pkg (S6.3 connect 44416, game 47901-47906, web 18081), started ~04:35, stopped via /api/control/shutdown 04:55. Gateway `qa_ip_gateway.cs` (control 127.0.0.1:18299): CS front 127.0.0.1/[::1]:47446 → 44416 rewriting `F4 03` to `<origin>:<game port + 1200>`; game listeners 127.0.0.2:49102 and 127.0.0.3:49102 → 47902; endpoints /origin /drop /down /cut /stats. Client `qa-ip.ini`: ServerIP=localhost, ServerPort=47446, ServerRole=connect, WebPort=18081. Cases in `cases\`, driver `run-qa.sh`, evidence `run1\`.

Key MuError.log lines (run1): 2 failed dials of 127.0.0.2 → `reconnect rediscovery 1/3 … asking the connect server localhost:47446 for server 0` → `server 0 moved from 127.0.0.2:49102 to 127.0.0.3:49102` → dial .3 (encrypted=1) → in world; cap: rediscovery 1/3, 2/3, 3/3 "still at 127.0.0.2:49102" → `reconnect gave up … back to the login screen`.

## Not run / limits
S9 and a Realm switch during rediscovery (unit only); a real DNS change (not allowed; QA used a stable `localhost` connect host and a gateway changing the advertised game IP); rediscovery from Retrying on screen (unit/code only); launcher end-to-end (unit only); trace item 7 (login-scene game reconnect) unchanged; malformed packets on the wire (unit only).

## Commands
`build-tests.cmd` (windows-x64 -DBUILD_TESTING=ON); `ctest --test-dir client/out/build/windows-x64/tests/network --build-config Release`; `ctest … tests/core -R "Server (port|host)"`; `python client/tests/check_test_case_names.py client/tests` (2992 OK); launcher `dotnet test -c Release` 60/60; `build-main.cmd` (in-game-tests, qa/ip-rediscovery); `dotnet run qa_ip_gateway.cs -- --cs-listen 47446 --cs-target 44416 --offset 1200 --control 18299 --origin 127.0.0.2`; `bash run-qa.sh run1`.
