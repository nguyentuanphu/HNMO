# Kanturu gateway route (manual runtime check)

Scripts that drive the real web game against a loopback stack (own PostgreSQL, one game server, the web bridge):
a normal character warps to Kanturu Relics (`/move KanturuRelics`), walks the whole 156-step route to the
gateway machine, clicks it, reads the D1 00 dialog and presses Enter (D1 01). Ports and paths are those of the
stack that was used (web 8181, connect 44706, PostgreSQL 55640); edit `clib.mjs`, `stage2.sh`, `restage.sh` first.

- `node route.mjs closed|nopendant|full` (a game master account starts the event for the last two)
- A staged character must be saved offline with the game server stopped (`restage.sh`), else the server's
  in-memory copy wins.
- Connect and game server ports of a second stack must differ from the first one's (config tables
  `ConnectServerDefinition.ClientListenerPort`, `GameServerEndpoint.NetworkPort`), else the browser talks to the
  other stack's server.

Finding: the long walk does not stall in the client (15-step parts chained by `walkNextPart`) nor on the server
(no walk rejection seen). A character with about 1100 life dies to the map's monsters on the way, respawns at the
gate and the walk goal is dropped; with enough life the 156 steps take 40-50 s.
