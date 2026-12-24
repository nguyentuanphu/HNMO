# GM Manager & In-Game GM Commands (`/gm`)

GM Manager (ROADMAP 14.17 + 14.11) assigns per-GM command permissions and enforces them centrally when any Game Master runs an in-game GM command.

## Permission Groups

| Flag | Commands Enforced |
| --- | --- |
| **Announce** | `/goldnotice`, `/slidenotice`, `/gmannounce` |
| **Move / Summon / Go To** | `/teleport`, `/trace`, `/goto`, `/track`, `/summon`, `/move`, `/guildmove`, `/gmmove`, `/hide`, `/unhide` |
| **Spawn Monster / Boss** | `/createmonster`, `/spawn`, `/boss`, `/npc`, `/removenpc`, `/killall`, `/walkmonster`, `/movemonster`, `/fireworks`, `/xmasfireworks`, `/showids` |
| **Start Event** | `/startevent <bc\|cc\|ds\|it\|kanturu>`, `/startbc`, `/startcc`, `/startds`, `/startit`, `/startkanturu`, `/skipwait`, `/crywolf`, `/startroyale`, `/startguildwar` |
| **Inspect Inventory & Info** | `/inspectinv <char>`, `/charinfo`, `/getlevel`, `/get <stat>`, `/getmoney`, `/getresets`, `/online` |
| **Mute / Kick / Ban** | `/mute`, `/chatban`, `/chatunban`, `/kick`, `/disconnect`, `/guilddisconnect`, `/banacc`, `/banchar`, `/unbanacc`, `/unbanchar` |
| **Direct Character Edits** | `/setlevel`, `/set <stat>`, `/setmoney`, `/setresets`, `/item`, `/clearinventory`, `/openware`, `/pk`, `/pkclear`, `/skin` |

Every allowed or denied GM command attempt is recorded in both the GM Command Audit table and the central Activity Log (`ActivityKind.Administration`).
