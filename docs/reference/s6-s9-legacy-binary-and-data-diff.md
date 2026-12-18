# Season 6.3 & Season 9 Legacy Client vs Server Suite Architecture Diff

- **Scope Audited (Read-Only):** Byte-level SHA-256 tree comparisons, PE header checks, configuration schemas, and patch archive comparisons across the local reference Season 6.3 client, Season 9 client, legacy S6/S9 server suites, and companion editor archives.
- **Note on Redactions:** Specific third-party vendor/developer identifiers, internal PDB paths, deployment IP addresses, and legacy INI file hashes are redacted to keep public documentation clean; raw hashes and binary offsets stay in the private engineering archive.

---

## Executive Summary

| Comparison Pair | Reference Client | Reference Archive | Identical Files (SHA-256) | Modified / Delta | Key Finding |
|---|---|---|---:|---:|---|
| **Season 6.3 Client** | `14,121` files (`1,079,700,055` B) | `14,121` files (`1,079,700,055` B) | **`14,121 / 14,121` (`100%`)** | `0` | **Exact clone** of the original S6.3 reference client pack (all binaries, configs, `Data/Local/` `258` files, extension data `109` files, `Scripts/` `10` `.reg` presets). |
| **Season 9 Client** | `18,990` files (`1,315,266,779` B) | `18,990` files (`1,315,262,940` B) | **`18,989 / 18,990` (`99.995%`)** | `1` (`MuError.log`, `+3,839` B) | **Exact clone** aside from a runtime log append (`MuError.log`) and `option.ini` timestamp update. |
| **Unapplied Client Update Archives** | S6 update (`111` files); S9 updates (`Update#1`, `Update#3.2`) | — | — | — | Neither extracted client pack had the optional legacy sidecar patch archives applied (`Data/<ext>/icon.ico`, optional Camera3D DLL hook, `CharacterFrame.ozg` update). |
| **Legacy Server Suites & Tools** | — | `463` files (`S6`), `508` files (`S9`) | — | — | S6 suite (`Version=6.1.0.49`, `2017-11-14`) had its GameServer update applied; S9 suite remained on base (`Version=9.5.1.15`, `2017-02-25`) without `Update#1`/`#2`/`#3.2` (`Version=9.5.1.16`). |

### Key Configuration Design Contrast

In legacy S6.3 and S9 packs, server IP/port, client `Version`, and `Serial` are **not** hex-patched into `main.exe` per server deployment. Instead, the companion extension DLL loads `Data/Local/ServerInfo.bmd` (obfuscated with a repeating 4-byte XOR key `0xFF 0xFA 0x05 0x88`). Meanwhile, HNMO replaces binary `ServerInfo.bmd` overrides and registry config with first-class `config.ini`, `ServerList.json`, `/data/seasons.json`, and signed `hnmo.pak` assets.

---

## 1. Season 6.3 vs Season 9 Client Layout & Checksum Comparison

### 1.1 Season 6.3 Client Root Inventory (Identical to Source Archive)
- `main.exe` (`10,990,080` B, SHA-256 `45dcb75d1f0fe9d2c89d5bcb8fc1314ad986fb21b6eb251a5bffefc1afce6826`, CRC32 `0xFDA33AEF`)
- Companion Extension DLL (`3,078,656` B, SHA-256 `d636b0cdbdd1118ee9bc4468855038319d2fafebeb7916b16fbea4d13298bed2`, CRC32 `0x4C593765`)
- Supporting runtime DLLs (`FreeImage.dll` `2,799,616` B, `vorbisfile.dll` `999,424` B, `wzAudio.dll` `212,992` B, `ogg.dll` `53,248` B)
- `config.ini` (`123` B: `[LOGIN] Version=1.04.03`, `[FONT] FontSize1..4 = 0`, `[Exe] ExeName = main.exe`)
- `Data/Local/ServerInfo.bmd` (`331` B, SHA-256 `58c637d5f2748217317cba9a4811470e56504697dce11e67fa0f72121690ba6c`, CRC32 `0x0C74BC72`): 4-byte XOR (`FF FA 05 88`) INI schema storing `IP`, `Port` (`44405`), `ChatPort` (`56980`), `Version` (`1.78.85`), `Serial`, `SingleInstance`, `Codepage=65001`, `BlockVirtualMachine`, `AsianLang`, `Launcher.Enabled`, `Patcher.Enabled`, `[File]` integrity password hash.
- `Data/Local/ServerList.bmd` (`165` B): standard 3-byte XOR (`FC CF AB`) decoding server group **`Valhalla`**.
- `Scripts/` (`10` UTF-16 `.reg` presets): resolutions (`640x480`..`1600x1280`), audio on/off, fullscreen/window mode.

### 1.2 Season 9 Client Root Inventory (24 of 25 Root Files Identical)
- `main.exe` (`35,254,272` B, SHA-256 `30ba3e8cd8d9d42cc69628b238e91f5c62184453814ae4871adc12929c780b32`, CRC32 `0xF502C056`)
- Companion Extension DLL (`194,560` B, SHA-256 `1c1d88aae4ce2a2462e90000d14566a87fd8cd0339e225a265e50388f2d31043`, CRC32 `0x5C653E96`)
- Supporting files: `MuResolutionSelector.exe` (`283,648` B), `GameGuard.des` (`396,424` B), audio DLLs (`vorbisfile`, `wzAudio`, `ogg` identical to S6), `wz_zp.dll`, `wsctlcd.dll`, `MFSvc2.dll`, `WZRegPII.dll`, `npgmup.dll`, `mumsg.dll`, `wsctlc.dll`, `list.inf`, `message.wtf`, `MuEng.ini` (`808` B), `MuEngTest.ini` (`389` B), `config.ini` (`92` B, `Version=1.05.25`, `TestVersion=1.05.25`), `option.ini` (`30` B, `[OPTION] Volume=5 Effect=4`).
- `Data/Local/ServerInfo.bmd` (`349` B, SHA-256 `70b673289b8babd49d342bd5915264578a1718c4f39e13bd9ab38cf02c68dc91`, CRC32 `0x88F30A05`): same 4-byte XOR (`FF FA 05 88`) schema (`Port=44405`, `ChatPort=56980`, `Version="1.05.25"`).
- `Data/Local/ServerList.bmd` (`164` B): 3-byte XOR (`FC CF AB`) decoding server groups **`MuOnline`** and **`BattleCore`**.
- **CRC32 Consistency Notes:** S9 base `Common.ini` matched shipped `MainExeCRC = 0xF502C056` and `Skill_eng.bmd` (`SkillCRC = 0x76B51749`), while shipped extension DLL CRC (`0x5C653E96`) differed from base config (`0x36C0CB2E`). Subsequent S9 server update packs set `MainExeCRC = 0` and introduced `ItemCRC` (`0x77A05D29`) and `InfoCRC` (`0x4AC0A34E`).

### 1.3 Unapplied Legacy Patch Archives Inventory
- **S6 Patch (`111` files, `13,013,556` B):** Contains an updated commercial-packer protected S6 extension DLL (`8,065,024` B, `2016-12-09`) plus `110` extension assets (`109` identical to shipped S6 client; only `icon.ico` `39,051` B differed/was missing).
- **S9 Update #1 (`2017-03-04`):** Variant A recompiled S9 extension DLL (`194,560` B, `+0x30` EP shift, added `item_eng.bmd` + `serverinfo.bmd` CRC hooks); Variant B (`207,280` B) appended a `.dlib` section loading a third-party `Custom.dll` (`69,632` B) for `F10`/`F11` camera toggle/reset.
- **S9 Update #3.2 (`2018-04-19`):** Updated S9 extension DLL (`196,096` B, `.text +1,024` B) and an updated `CharacterFrame.ozg` (`158,986` B vs shipped `153,338` B).

---

## 2. Legacy Server Suite Topology & Tooling Comparison (`S6` vs `S9`)

### 2.1 Server Role Topology & Data Formats

| Dimension | Legacy S6 Server Suite (`463` files, `109.85 MB`) | Legacy S9 Server Suite (`508` files, `138.13 MB`) |
|---|---|---|
| **Process Executables** | `DataServer` (`1,987,072` B, `Version=6.0.0.0`), `ConnectServer` (`1,064,448` B, `Version=6.0.0.0`), GameServer `_R` Regular (`56900`), `_C` Siege (`56914`), `_U` Universal (`Version=6.1.0.49`) | `DataServer` & `_B` (`1,468,928` B, `Version=9.5.1.15`), `ConnectServer` (`2,604,032` B Debug build, `Version=9.5.1.15`), GameServer `_R` Regular, `_A` Arca (`56913`), `_M` Market (`56912`), `_C` Siege, `_B` BattleCore (`56120`, Group `6`) + dedicated `DataServer_BattleCore` (`56760`/`56770`), plus `lua52.dll` scripting |
| **Config & Event Schema** | XML item/map/server lists (`ServerList.xml`, `MapServerInfo.xml`, `ItemList.xml`) paired with `.ini` event configs (`BloodCastle.ini`, `ChaosCastle.ini`, `DevilSquare.ini`, `OffTrade.ini`, `DS.ini` `MAX_SERVER = 10`, `MachineIDConnectionLimitPerGroup = 3`) | XML-ized S9 systems & events (`ArcaBattle`, `ChaosCastle_Survival`, `Tormented Square`, `MuunSystem`, `Pentagram*`, `OffLevelling.xml`, `MasterSkillTree.xml`, `DS.ini` `MAX_SERVER = 100`, `Common.ini` CRC guards) |
| **Database Scripts / Backups** | `5` SQL setup scripts (`Me_MuOnline`, `MuOnline`, `Events`, `Ranking`, Summoner/RF creation) + `2` extras (`7` files / `484,685` B) | SQL scripts (`MuOnline(MD5)`, `MuOnline(Without_MD5)`, `BattleCore`, `Events`, `Ranking`, Summoner/RF creation) + `5` `.bak` backups (`16.22 MB` total) |
| **Companion Tools (`65` S6 / `37` S9)** | `ServerInfoEditor.exe` (`164,352` B), `EssentialTools.exe` (`33,146,880` B + Lua libs), `BmdDec.exe` (`268,800` B, `.bmd` decompiler present in S6 suite only), `MU.ToolKit` + `CashShop Converter`, `9` Registry scripts | `ServerInfoEditor.exe`, `EssentialTools.exe` (S9 `Version = 3` config & Lua header diffs), `Editor/ServerInfo.bmd` template; standalone `ToolKit Silver` archive adds `8` CashShop files (`isEx700ItemList=1`) and Muun/Pet items `212–271` |

### 2.2 Relevance to HNMO S6.3 / S9 / Classic `0.97d` Parity

1. **Client Pack Baseline Confirmed Unaltered:** Knowing the local S6.3 and S9 client binaries/assets are exact 1:1 clones of their reference packs means any S6/S9 visual/data behavior difference in HNMO comes from HNMO's decoded JSON/RmlUi pipeline or protocol bridge rather than hidden binary patches in the reference client folders.
2. **XML / LUA / INI Audit Already Harvested:** Server suite structural files (`S6`: `391` config/script files; `S9`: `404` config/script files) correspond to the rules catalogued under `docs/audit/references/` and `docs/audit/inventory/`.
3. **Unapplied Legacy Updates Documented:** Any future check of S9 GFx `CharacterFrame.ozg` or S9 server `Common.ini` / CRC behavior should note the shipped reference folder matches base `Version=9.5.1.15` rather than `Update #3.2`.
