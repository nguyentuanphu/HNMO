# HNMO reference

Facts checked in the client data and the server, kept so they are not read again. The owner approved putting this in the repo on 4 Dec 2026. The original reference copy was maintained on a local workstation outside the repository.

| Path | What |
|---|---|
| `NOTES.md` | Verified facts: client data formats, packaging and running, real-game details, Dec 4–18 2026 findings (S6/S9 quirks, QA packages, Master Tree, S9 features, updater safety, `1.0.8` audit summary & Owner `A1–A5` / runtime invariants) |
| `s6-client-dissection-and-parity.md` | Season 6.3 legacy PE/extension DLL architecture dissection and parity comparison vs HNMO C++ client |
| `s9-client-dissection-and-parity.md` | Season 9 Scaleform GFx (`.ozg`/`.ozd`/`.OZP`), RTTI/BMD inventory and updated C++ client parity matrix |
| `s6-s9-legacy-binary-and-data-diff.md` | Byte/SHA-256 baseline diff, configuration schemas, unapplied patches, and topology comparison across legacy S6/S9 clients and server suites |
| `gameplay-events-qa-gaps.md` | In-game gameplay, progression & event parity gaps (`S6`/`S9`/`Web`/`C++`) and isolated live playtest blueprint |
| `108-audits-and-qa-summary.md` | Curated `1.0.8` audit index, public-vs-private classification, source/QA counts, engineering track summaries, `A1–A5` Owner decisions & `docs/audit/` corpus map |
| `tables/item-sizes-hnmo.csv`, `tables/item-sizes-hnmo_s9.csv` | Every item's group, number, width, height, storable, tradable, durability and English name: Season 6.3 realm (856) and Season 9 realm (1119) |
| `reports/` | Values read from the Season 9 client pack for #425 (buffs/items), #427 (Muun), #428 (Pentagram) |
| `s9-client-decode/` | The Season 9 `.bmd` decoder (`decode_s9.py`), comparison scripts and the decoded CSV/JSON dumps |
| `s9-interface-extract/` | The Season 9 interface: tools for the 981 textures (PNGs made locally, not committed), 96 Scaleform `GFX` window layouts, and the tools that made them |
| `qa-reports/` | QA and audit reports: Master Tree differences, S9 UI alignment audit, account safety, bridge readiness, reconnect coordinate trace, VPS/IP rediscovery QA, CI notes and the drafts of the #506 updates |

Rule: when a client or server fact is read or verified, add it to `NOTES.md` (or a whole table to `tables/`) and read this folder before checking something again. Never name the client packs' vendor here.
