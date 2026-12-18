# Season 9 Legacy Client Architecture & C++ Parity Reference

- **Scope Audited (Read-Only):** Legacy Season 9 Episode 2 (`1.05.25`) Win32 PE32 client (`main.exe`, `35,254,272` bytes / `0x219F000`) + companion extension DLL (`194,560` bytes / `0x2F800`), cross-referenced against HNMO `client/src/source/` (`1,892` `.h`/`.hpp`/`.cpp` files), `themes/s9/theme.ini`, and `docs/audit/client-s6-s9-ui-parity.md` (`2026-11-27`).
- **Tooling Used:** MSVC `dumpbin.exe` (`14.44.35230.0`), Python `3.12` (PE header, Shannon entropy, string & XREF analysis).
- **Note on Redactions:** Raw entry patch bytes, third-party vendor/packer/author identifiers, network FTP hosts, and local build paths are excluded and retained only in the private engineering archive.

---

## 1. Executive Summary

1. **Legacy S9 `main.exe` (`35.25 MB`):**
   - Partially unpacked/rebuilt PE32 binary with an appended `.mackt` import-rebuilder section (`21` DLLs), all 5 PE sections marked `RWX` (`0xE0000060`), and an entry trampoline loading the companion extension DLL via `LoadLibraryA`.
   - Only ~274 KB of `.rsrc` are Win32 resources; the remaining **~20.1 MB** (`entropy 7.95–7.9998`) is a commercial VM protector remnant containing mutated stubs around startup/config/packet-serial checks (`config.ini`, `Version dismatch`, `Decrypt error`). Meanwhile **all Scaleform GFx 3.3 UI logic, S9 `.bmd` loaders, OpenGL rendering, and `1,555` RTTI classes are clean and readable in `.text`/`.rdata`/`.data`**.
2. **Legacy S9 Extension DLL (`Version=9.5.1.15`, `194,560` B):**
   - **Unpacked** MSVC `14.00` (VS 2015, LTCG + Control Flow Guard `.gfids`) DLL with **0 exports**, installing runtime hooks from `DllMain` (`0x10023FBD`) referencing `183` virtual addresses inside `main.exe` for 3D camera overrides, Rijndael `ServerInfo.bmd` decryption, `WS2_32` auto-reconnect, GFx `SetHP`/`SetMP`/`SetChatLogText`, Cash Shop currencies, `EventEntry.bmd`, `Glow.bmd`, and crash minidumps.
3. **Key Parity Finding (`docs/audit/client-s6-s9-ui-parity.md` Was Outdated):**
   - Contrary to the `2026-11-27` note that S9 UI windows were absent, `client/src/source/` already implements offline/cache-addressed `.ozg`/`.ozd` decoding (`BmdModulusCipher`, `S9GfxParser`, `S9DdsDecoder`, `S9InterfaceImporter`) mapping **49 of 96** `.ozg` frames (`40` `[S9Documents]`, `33` `[S9Slots]` in `themes/s9/theme.ini`), `.OZP` `CMiniMap` decoding (`OzpFile`), and **6 core S9 gameplay UIs** (`MuunWindow`, `PentagramWindow`, `GremoryCaseWindow`, `EventInventoryWindow`, `MatchingWindow`, `StoreSearchWindow`) over HNMO's `C1/C2 F5` JSON bridge.
   - Features remaining exclusively in legacy S9 `main.exe` + GFx assets include Arca Battle (`ArkaBattle*`), Tormented Square (`OrdealSquare*`), Chaos Castle Survival (`StrongestMatch*`), NPC Shop Buyback (`RebuyList`), separate `MixStone`/`MixSel`/`MuunExchange`/`PetFrame`/`NaviMap` UIs, 3D Muun companion/mount rendering (`CMuun`, `CMuunRide`), and client-side S9 `.bmd` parsers.

---

## 2. PE Metadata, Section Layout & Packing Summary

### 2.1 `main.exe` PE & Section Summary

| Field | Observed Value |
|---|---|
| Format / Machine | PE32 (`0x010B`), x86 (`0x014C`), `Characteristics = 0x0103` (`RELOCS_STRIPPED \| EXECUTABLE_IMAGE \| 32BIT_MACHINE`) |
| Size / Overlay | `35,254,272` B (`0` B overlay) |
| Linker / Build Date | MSVC `9.00` (VS 2008), `2015-03-10` |
| ImageBase / Version | `0x00400000`, `FileVersion = 1, 5, 24, 0`, `requestedExecutionLevel = requireAdministrator` |

| Section | VirtualSize | RawSize | Flags | Entropy | Role |
|---|---:|---:|---|---:|---|
| `.text` | `0x00C68000` | `0x00C68000` | `0xE0000060` (RWX) | `6.6731` | Game code, Scaleform GFx 3.3, Boost, Crypto++, HTTP/SSH lib, DLL loader cave |
| `.rdata` | `0x0019AE00` | `0x0019AE00` | `0xE0000060` (RWX) | `5.8078` | IAT, GFx callbacks, `.bmd` paths, OpenGL/ARB strings, Base64/cert data |
| `.data` | `0x08AAF364` | `0x00028200` | `0xE0000060` (RWX) | `6.3104` | Globals (~145.4 MB BSS), `1,555` unique RTTI type descriptors |
| `.rsrc` | `0x01370A6C` | `0x01370C00` | `0xE0000060` (RWX) | `7.6670` | ~274 KB resource leaves + ~20.1 MB high-entropy VM protection blocks (`7.95–7.9998`) |
| `.mackt` | `0x00003000` | `0x00003000` | `0xE0000060` (RWX) | `5.2221` | Rebuilt Import Directory (`21` DLLs) |

**Static Imports (21 DLLs, statically linked MSVC 9.0 CRT):** `advapi32`, `crypt32`, `dbghelp`, `dsound`, `gdi32`, `glu32`, `imm32`, `iphlpapi`, `kernel32`, `ole32`, `oleaut32`, `opengl32` (77 GL/WGL exports), `shell32`, `shlwapi`, `urlmon`, `user32`, `version`, `wininet`, `winmm`, `ws2_32`, `wzaudio`.

### 2.2 Extension DLL PE & Section Summary

| Field | Observed Value |
|---|---|
| Size / Format | `194,560` B, PE32 x86, `Characteristics = 0x2102`, `DYNAMIC_BASE \| NX_COMPAT` + CFG `.gfids` |
| Linker / Build Date | MSVC `14.00` (VS 2015, LTCG), `2017-02-25`, `FileVersion=9.5.1.15`, `0` exports |
| Sections | `.text` (`6.50`), `.rdata` (`5.39`), `.data` (`5.11`), `.gfids` (`0.28`), `.tls` (`0.02`), `.rsrc` (`3.97`), `.reloc` (`6.50`) |
| Imports (15 DLLs) | `KERNEL32` (`WriteProcessMemory`, `ReadProcessMemory`, `VirtualProtect`, `GetPrivateProfile*`, `IsDebuggerPresent`), `USER32`, `GDI32`, `OPENGL32`, `WS2_32`, `MSVCP140`, `VCRUNTIME140`, 8 UCRT DLLs |

---

## 3. Season 9 `main.exe` Subsystems & Assets Extracted

### 3.1 Scaleform GFx 3.3, `.ozg`/`.ozd`/`.OZP` & Font Configuration

- **SDK Baseline:** Scaleform GFx SDK 3.3 (`GArray`, `GHash`, `GFxZlibSupport`, `GFxPNGSupport`, `CGFxTextClipboardEx`, `GFxAmpServer`).
- **Asset Corpus (`Data/Interface/GFx/`):** `96` `.ozg` frames, `981` `.ozd` textures, `2` `.swf` files (`IME.swf`, `gfxfontlib.swf`), `fontconfig.txt` (`FontConfig "English"`, `fonts/fonts_eng.swf`, `$NormalFont = "Arial Unicode MS"`), `NaviMap/` (`44` `Navimap*.OZP`), `Notice/EventNotice.ozp`.
- **Format Encapsulation (`CGFxFileOpenerEx`):**
  - Maps `.gfx -> .ozg`, `.dds -> .ozd`, `.ozp`.
  - `.ozg` & `.ozd` use a 2-stage **Modulus Cipher** (`TConcreteCipher` RTTI across multiple block ciphers + `CCyclicXorTrans@leaf`) with a 34-byte header matching HNMO `BmdModulusCipher`.
  - `.OZP` prepends a 4-byte `\x89PNG` prefix ahead of a standard PNG stream.
- **Dual UI Architecture in Legacy `main.exe`:**
  - Pre-world scenes, modal message boxes, and Cash Shop remain `CNewUI*` / `CWin*` classes (`CLoginMainWin`, `CServerSelWin`, `CCharSelMainWin`, `CNewUIInGameShop`).
  - In-world HUD and S9 panels are hosted by `CGFxManager` + `CGFxProcess` + `~49` `CGFx*` classes paired with `C*EIHandler` (`ExternalInterface`, `Invoke`, `FSCommand:`).
  - Of `96` `.ozg` files on disk, `92` names match the main `.rdata` table; `BattleFieldNotify`, `GensFrame`, `GuildFrame`, `MatchingAlarm`, plus shared symbol library `Icons.ozg` sit outside that table.

### 3.2 Season 9 Feature RTTI Classes, GFx Callbacks & `.bmd` Inventory

| S9 System | `main.exe` C++ RTTI Classes | GFx Windows & Key Callbacks | `.bmd` Data Files in `.rdata` |
|---|---|---|---|
| **Muun Companion** | `CMuun`, `CMuunRide`, `CMuunTransform`, `CMuunCostume`, `CMuunInfoManager`, `CMuunRenderingManager`, `CMuunExchangeManager`, `CGFxPetInventoryFrame`, `CGFxMuunExchange`, `CGFxPetFrame`, `CGFxPetInfoPopup` + `*EIHandler` | `PetInventoryFrame`, `MuunExchange`, `PetFrame`, `PetInfoPopup`; `SetEquipSlotState`, `SetCurrentPage`, `LockSubEquipSlot`, `EQUIPrequestSlot*`, `RegPet`, `UnRegPet`, `LockMuunExchange`, `onClickExchangeBtn` | `MuunInfo.bmd`, `MuunOption.bmd`, `MuunTooltipInfo.bmd`, `MuunExchange.bmd`, `MuunRenderInfo.bmd`, `MuunMeshInfo.bmd`, `EvolutionMonsterBox.bmd` |
| **Pentagram & Errtel** | `CGFxPentagramItemInfo`, `CGFxMixSel`, `CGFxMixStone`, `CGFxMixInventoryEtc` + handlers | `Pentagram`, `MixSel`, `MixStone`; `InitAttributeText`, `SetElementalInfoText`, `SetSlotState`, `ShowSelectWindow`, `ShowAttachWindow`, `ShowMixUnitWindow`, `ShowDetachWindow` | `PentagramOption.bmd`, `PentagramJewelOptionValue.bmd`, `PentagramMixNeedSource.bmd`, `AttributeVariation.bmd` |
| **Gremory Case** | `CGFxGremoryCase` / `CGremoryCaseEIHandler` (extends `CGFxInventoryBase`) | `GremoryCase`; slot callbacks (`requestSlotInfo`, `requestItemSlotClick/Over/Out`) | Server-driven |
| **Event Inventory & MU Rummy** | `CGFxEventInventoryFrame`, `CGFxMiniGameRummy` + `*EIHandler` | `EventInventoryFrame`, `MiniGameRummy`; `SetCardChanged`, `MoveCard`, `CheckMatchCardSlot`, `SetCurrentScore`, `SetTotalScore`, `OnClickBtnGameStart` | `MuRummyOption.bmd`, `MuRummyCard.bmd`, `MuRummySlot.bmd` |
| **Party / Guild Matching** | `CGFxMatchingBase`, `CGFxMatchingSelectMenu`, `CGFxMatchingPartyMenu`, `CGFxMatchingGuildMenu`, `CGFxAlarm` | `MatchingSelect`, `MatchingParty`, `MatchingGuild`, `Alarm`; `InitSearch`, `InitRecruit`, `SetPartyList`, `SetGuildList`, `AddHuntGroundData` | Server-driven |
| **Store Search & NPC Buyback** | `CGFxSearchPrivateStore`, `CGFxRebuyList` + `*EIHandler` | `SearchPrivateStore`, `RebuyList`; `PushSearchingItemList`, `PushSearchedPrivateStoreList`, `onClickbtnRebuy`, `OnReBuyListCheck` | Server-driven |
| **Arca Battle** | `CGMArkaGuildBattle`, `CGFxArkaGuildBattleRegisterBoard`, `CGFxArkaNotice`, `CGFxArkaProgressInfo`, `CGFxArkaResultInfo` | `ArkaBattleRegister`, `ArkaBattleProgress`, `ArkaBattleNotice`, `ArkaResultInfo`; `AddRegisterGuildInfo`, `SetGuildMasterInfo`, `SetObeliskInfo` | `ArcaBattleBootyMix.bmd`, `ArcaBattleScript_*.bmd` |
| **Tormented Square** | `COrdealSquarePartyInfo`, `CGFxOrdealSquareResult`, `CGFxDevilSquareMatchMenu`, `CGFxDevilSquareMatchScore` | `OrdealSquareEnterMenu`, `OrdealSquareScore`, `OrdealSquareResult`; `SetPartyNameInfo`, `SetMatchInfo`, `SetPartyRank`, `SetResultInfo` | Server-driven |
| **Chaos Castle Survival** | `CGFxStrongestMatchMenu`, `CGFxStrongestMatchRank`, `CGFxStrongestMatchResult` | `StrongestMatchMenu`, `StrongestMatchRank`, `StrongestMatchResult`; `SetRankViewBtnState`, `OnClickPrelimRank`, `OnClickFinalRank`, `SetHeroRankPosition` | Server-driven |
| **NaviMap & Other S9 UI** | `CGFxTotalMap`, `CGFxNpcBattleFieldMain`, `CGFxNpcBattleFieldBigDialog`, `CGFxEventInfo`, `CGFxEventMapTutorial`, `CGFxMonsterCompensation`, `CGFxRideButton`, `CGFxSnsWindow`, `CGFxImageNotice`, `CGFxMacroMain`/`Sub`, `CGMUrke`, `CGMAkeron`, `CGMDeventer` | `Navimap` (`navimap%02d.ozp`, `LoadMap`, `setHeroPos`, `addUnit`, `setMapScale`, `setMapAlpha`), `BattleField_BigDialog`, `EventInfo`, `MonsterCompensation`, `RideButton`, `MacroMain`, `MacroSub` | `StatOption.bmd`, `StatOptionText.bmd`, `InfoTooltip*.bmd`, `ItemTRSData.bmd`, `ExcellentCommonOption.bmd`, `ExcellentWingOption.bmd`, `BonusExp.bmd` |

### 3.3 Protocol, Renderer & Extension DLL Hook Surface

- **Protocol & Packet Twisting:** Legacy S9 uses `Version=1.05.25`, `Enc1.dat`/`Dec2.dat`, `CKeyGenerater`, **`94` `PacketTwister` RTTI classes** (`PacketTwister` + `PacketTwister_1..93`), plus extension DLL Rijndael/ASN.1 decryption of `ServerInfo.bmd` (`Port`, `ChatPort`, `Version`, `Serial`, `Codepage`, `BlockVirtualMachine`) and `WS2_32` auto-reconnect hooks.
- **Renderer & Camera:** OpenGL `1.x` + FBO (`EXT_framebuffer_object`) + Scaleform GFx `GRendererOGL` ARB shaders; `CCameraManager` / `CNewUI3DCamera` with `Camera_Angle_Position.bmd` / `CAP_%d.ini` overrides patched by extension DLL float hooks. No FPS configuration strings exist natively (`timeGetTime` / `QueryPerformanceCounter` timing).
- **GFx & Gameplay Hooks in Extension DLL:** Hooks `CGFxMainFrame` (`SetHP`/`SetMP` > 65535 formatting), `CGFxChatWindow` (`SetChatLogText` HTML formatting), Cash Shop currency labels (`Zen`, `WCoinC`, `WCoinP`, `Goblin Point`), `Glow.bmd`, `EventEntry.bmd` (24 patched Blood Castle / Devil Square level constants), and `Minidump` exception capture.

---

## 4. Cross-Reference Parity Matrix: Legacy S9 vs HNMO C++ (`client/src/source/`)

| Feature / Subsystem | Legacy S9 (`main.exe` + GFx Assets) | HNMO Live C++ Source Status | Exact Remaining S9 Desktop Gap |
|---|---|---|---|
| **GFx `.ozg`/`.ozd` UI Engine** | Scaleform GFx 3.3 (`96` `.ozg`, `981` `.ozd`), ActionScript 2/3, `fontconfig.txt`, `IME.swf`, Modulus cipher | **Replaced by RmlUi + S9 Theme Importer:** `BmdModulusCipher`, `S9GfxParser` (strips ActionScript), `S9DdsDecoder`, `S9InterfaceImporter` (`DefaultS9Recipe` = **49** frames), `themes/s9/theme.ini` (**40** `[S9Documents]`, **33** `[S9Slots]`) | `47` of `96` `.ozg` frames outside `DefaultS9Recipe()` (S9 events, `RebuyList`, `MixStone`, `MixSel`, `MuunExchange`, `PetFrame`, `PetInfoPopup`, `MonsterCompensation`, `RideButton`). |
| **Muun Companion** | `PetInventoryFrame`, `MuunExchange`, `PetFrame`, `PetInfoPopup`; 3D companion & mount (`CMuun`, `CMuunRide`); `Muun*.bmd` | **UI + State (`F5 2C`):** `UI/Windows/MuunWindow.*`, `SeasonNineClientState::Muun()`, `SendHnmoMuunCommand` (bag, feed, level-up, evolve, energy converter, Wizardry Stone exchange) | Missing 3D world Muun follower/mount (`CMuun`/`CMuunRide`), sub-Muun UX, separate `MuunExchange`/`PetFrame` buttons, and `Muun*.bmd` parsers. |
| **Pentagram & Errtel** | `Pentagram.ozg`, `MixSel.ozg`, `MixStone.ozg`; `Pentagram*.bmd` + `AttributeVariation.bmd` | **UI + State (`F5 5C`/`5D`):** `UI/Windows/PentagramWindow.*`, `ItemSlot::Pentagram = 236`, `SendHnmoPentagramCommand` (equip, 5 Errtel slots, attach/extract/upgrade, elemental hit FX) | Unified RmlUi modal rather than separate `MixStone`/`MixSel` GFx dialogs; no `Pentagram*.bmd` / `AttributeVariation.bmd` client parsers. |
| **Gremory Case** | `GremoryCase.ozg`, Char/Account reward claim & expiry | **Implemented (`F5 61/62/63/64/66`):** `UI/Windows/GremoryCaseWindow.*`, `S9ServerFeatures::GremoryCaseModel`, expiry & claim notifications | Visual theme parity mapped in `themes/s9/theme.ini`. |
| **Event Inventory & MU Rummy** | `EventInventoryFrame.ozg`, `MiniGameRummy.ozg`, `MuRummy*.bmd` | **MU Rummy Implemented (`F5 6C/6D`):** `UI/Windows/EventInventoryWindow.*`, server-authoritative `MuRummyState` | RmlUi UI instead of Flash animations; 32-slot Event Inventory bag remains `"coming_soon"`; no `MuRummy*.bmd` parser. |
| **Party / Guild Matching** | `MatchingSelect`, `MatchingParty`, `MatchingGuild`, `Alarm` | **Implemented (`F5 67/68/69`):** `UI/Windows/MatchingWindow.*` (party & guild tabs, applicants, notices) | Unified window; lacks separate `MatchingSelect` / `MatchingAlarm` banner. |
| **Personal Store Search** | `SearchPrivateStore.ozg` | **Implemented (`F5 6A/6B`):** `UI/Windows/StoreSearchWindow.*` | Functionally covered (`store_search.rml`). |
| **NPC Shop Buyback** | `RebuyList.ozg`, `mcRetract` in `NpcShop.ozg` | **Absent:** Intentionally hidden in `themes/s9/theme.ini` (`mcRetract`) | Requires server buyback protocol + UI if desired. |
| **Arca Battle, Tormented Square & CCS** | Dedicated `Arka*`, `OrdealSquare*`, `StrongestMatch*` `.ozg` + `.bmd`s | **No UI/Event Handlers:** `SeasonNineMaps` (`91/92/95/96/97/100/101/102`) & `_enum.h` visual IDs exist; `0` client event panels | Registration, obelisk/wave HUDs, live scoreboards, and result modals needed for S9 events. |
| **NaviMap & S9 Maps** | `NaviMap.ozg` (`CGFxTotalMap`) + `44` `Navimap*.OZP` | **`.OZP` + Map Routing Implemented:** `OzpFile.*`, `SeasonNineMaps.*`, `MiniMap.cpp` loads `Navimap%02d.OZP` | Uses `CMiniMap` RmlUi overlay rather than dynamic GFx `addUnit`/`setMapScale` unit tracking. |
| **Renderer, Camera & Transport** | OpenGL 1.x + FBO + `PacketTwister` + `ServerInfo.bmd` | **Modernized & Replaced:** SDL3 + `SDL_gpu` (`glTF`, shadows, AO, bloom), `CameraManager` (`F9`/`F10`/`F11`), CoreCLR bridge + `ReconnectManager` + `C1/C2 F5` JSON | Surpasses legacy S9 renderer/camera; protocol intentionally diverges (OpenMU + `F5` JSON). |
