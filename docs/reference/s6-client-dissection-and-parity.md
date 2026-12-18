# Season 6.3 Legacy Client Architecture & C++ Parity Reference

- **Scope Audited (Read-Only):** Legacy Season 6 Episode 3 (`1.04.03`) Win32 PE32 client (`main.exe`, `10,990,080` bytes) + companion extension DLL (`3,078,656` bytes), supporting `config.ini` / `Data/Local/*.bmd` / legacy extension assets, cross-referenced against HNMO `client/src/source/`.
- **Tooling Used:** MSVC `dumpbin.exe` (`14.44.35230.0`, `/HEADERS /IMPORTS /EXPORTS` and `/DISASM`), Python `3.12` PE/entropy/resource/string analysis.
- **Note on Redactions:** Raw PE crack/bypass offsets, code-cave shellcode bytes, third-party vendor/packer/licensee identifiers, and local machine paths are intentionally excluded and retained only in the private engineering archive.

---

## Executive Summary

1. **Legacy Host Executable (`main.exe`, `1.04.03`):**
   - Unpacked MSVC `9.00` (VS 2008, PE32 x86, no ASLR/DEP) Win32 client (`TimeDateStamp = 2011-12-21`).
   - Uses an entry-point loader trampoline redirecting into `.text` alignment slack to call `KERNEL32!LoadLibraryA` on the companion extension DLL before entering CRT `__security_init_cookie` / `__tmainCRTStartup`, with static jumps skipping external launcher checks, third-party anti-cheat initialization, and checksum exit checks.
   - Statically links a third-party HTTP/SSH/SFTP/TLS networking library alongside legacy minidump crash telemetry (`dbghelp!MiniDumpWriteDump`, `StackWalk64`) and fixed-function OpenGL `1.x` rendering (`opengl32.dll`, `glu32.dll`).
2. **Legacy Extension DLL (`Version=6.1.0.23`):**
   - MSVC `10.00` (VS 2010 SP1, `2015-07-08`) x86 DLL with **0 exported functions** and **0 TLS callbacks**, protected by commercial PE virtualization/packing (`7.95+` bit/byte entropy encrypted `ERW` sections, minimal 3-DLL loader stub IAT, dynamic runtime API resolution, and a certificate-signing section).
   - Because it has zero exports, all legacy S6 behavioral extensions (connection host/port/version/serial overrides, `127.0.0.1` loopback unlock, widescreen resolution `5` `1366x768`, custom jewels/UI skinning, and monster HP bar overrides) run from `DllMain` via in-memory hooks over `main.exe`.
3. **HNMO Native C++ Client Parity (`client/src/source/`):**
   - Replaces legacy DLL hooking and packed overrides with first-party C++ / SDL3 / `SDL_gpu` / RmlUi implementations across config (`config.ini` + `ServerList.json`), rendering (`Vulkan`/`D3D12`/`Metal`, `0/2/4/8x` MSAA, anisotropy, fog/lighting, uncapped/configured FPS), 3D camera (`F9`/`F10`/`F11`), `F8` Monster HP Bar, MU Helper (`Home`), auto-reconnect, and multi-client support.
   - Intentionally excludes legacy S6-only binary extensions (`ServerInfo.bmd`, `Glow.bmd`, `DataBase.bmd`, `MonsterBar.bmd`, `MacroConfig.bmd`, legacy extension UI skins/jewels, Windows Registry `.reg` config, third-party SFTP crash uploads, and in-process Win32 tray minimize).

---

## 1. PE Header, Section Layout & Subsystem Summary

### 1.1 Side-by-Side PE Comparison

| Property | Legacy S6 `main.exe` | Legacy S6 Extension DLL |
|---|---|---|
| **File Size** | `10,990,080` B | `3,078,656` B |
| **MD5** | `a61f46d2f1442693f557198a913e3995` | `6465ad6a52905ebf594608ac8f56382e` |
| **SHA-256** | `45dcb75d1f0fe9d2c89d5bcb8fc1314ad986fb21b6eb251a5bffefc1afce6826` | `d636b0cdbdd1118ee9bc4468855038319d2fafebeb7916b16fbea4d13298bed2` |
| **Architecture / Magic** | `0x14C` (x86), `0x10B` (PE32) | `0x14C` (x86), `0x10B` (PE32) |
| **Characteristics** | `0x0103` (Relocs stripped, Executable, 32-bit) | `0x2102` (Executable, 32-bit, DLL) |
| **Subsystem / OS Ver** | `2` (Windows GUI), OS/Subsys `5.00` | `2` (Windows GUI), OS/Subsys `5.01` |
| **DLL Characteristics** | `0x8000` (Terminal Server Aware; **No ASLR / No DEP**) | `0x0040` (`IMAGE_DLLCHARACTERISTICS_DYNAMIC_BASE` / ASLR) |
| **Linker Version** | `9.00` (MSVC 2008) | `10.00` (MSVC 2010 SP1) |
| **ImageBase / SizeOfImage** | `0x00400000` / `0x0947C000` | `0x10000000` / `0x00858000` |
| **Export / TLS Directories** | `0 [0]` / `0 [0]` | `0 [0]` / `0 [0]` |
| **Protection Posture** | **Unpacked** standard MSVC PE + static entry/gate patches | **Packed / Virtualized** (`7.95+` entropy `ERW` sections + minimal loader IAT) |

### 1.2 Section Tables & Entropy Analysis

#### `main.exe` Sections (4 Sections — Unpacked)

| # | Name | VirtualSize | RawSize | Flags | Entropy | Notes |
|---:|---|---:|---:|---|---:|---|
| 1 | `.text` | `0x0091EF2F` | `0x0091F000` | `0x60000020` (ER) | `6.3625` | Standard x86 code + entry trampoline in alignment slack |
| 2 | `.rdata` | `0x0013C5E0` | `0x0013C600` | `0x40000040` (R) | `5.6616` | IAT (`0x860` B), Import Dir, game/library strings |
| 3 | `.data` | `0x08A1B104` | `0x0001D400` | `0xC0000040` (RW) | `6.4407` | Static RTTI, game arrays, ~144.8 MB BSS reserve |
| 4 | `.rsrc` | `0x0000228C` | `0x00002400` | `0x40000040` (R) | `4.5256` | Icons, dialogs (`166`), version info, `requireAdministrator` UAC manifest |

#### Extension DLL Sections (9 Sections — Packed)

| # | Name Characteristics | VirtualSize | RawSize | Flags | Entropy | Notes |
|---:|---|---:|---:|---|---:|---|
| 1 | Blank padded | `0x00087000` | `0x0002F400` | `0xE0000040` (ERW) | **`7.9740`** | Encrypted/compressed payload (`ERW`) |
| 2 | `.rsrc` | `0x000006B8` | `0x00000800` | `0xC0000040` (RW) | `4.8697` | Version=6.1.0.23 (LCID `1045`), VC100 CRT + UAC manifests |
| 3 | `.idata` | `0x00001000` | `0x00000200` | `0xC0000040` (RW) | `3.9378` | Minimal 3-DLL loader stub IAT (`12` APIs total) |
| 4 | Blank | `0x0050C000` | `0x00000200` | `0xE0000040` (ERW) | `0.2608` | Unpacked runtime scratch region (~5.29 MB virtual) |
| 5–7 | Randomized 8-byte names | `0x002BA000`+ | `0x002B9A00`+ | `0xE0000040` (ERW) | **`7.9495`** / `3.31` / `5.51` | VM + protected code, protector stub metadata, BaseReloc (`0x38` B) |
| 8 | `.data` | `0x00001000` | `0x00000000` | `0xE0000040` (ERW) | `0.0000` | Virtual RWX scratch page (`RawSize = 0`) |
| 9 | Certificate/signing section | `0x00003000` | `0x00002200` | `0xE0000040` (ERW) | `6.5686` | EntryPoint (`0x00855000`) + embedded packer signing metadata |

---

## 2. Imports, Subsystems & Legacy Data Pipeline

### 2.1 `main.exe` Imported DLLs (19 DLLs, 0 Exports)

| DLL | Subsystem Role |
|---|---|
| `KERNEL32.dll` | Win32 process/file/sync, `GetPrivateProfileStringA` (`config.ini`), `WinExec`, `LoadLibraryA`, `CreateMutexA`, `VirtualProtect`, `IsDebuggerPresent` |
| `USER32.dll` | Windowing, input, `CreateWindowExA`, `FindWindowA` (`"MuPlayer"` + 6 legacy cheat window scans), `SetWindowsHookExA` |
| `GDI32.dll` | Pixel format (`ChoosePixelFormat`, `SetPixelFormat`), fonts (`CreateFontA`) |
| `OPENGL32.dll` / `GLU32.dll` | Legacy OpenGL `1.x` immediate/fixed-function (`glBegin`, `glEnd`, `glVertex3f`, `glColor*`, `glFogf`/`glFogfv`/`glFogi`, `glStencilFunc`/`Op`, `wglCreateContext`, `glReadPixels`, 47 imports) + `gluPerspective` / `gluOrtho2D` (2 imports) |
| `DSOUND.dll` / `WINMM.dll` / `wzAudio.dll` | DirectSound (`Ordinal 1, 2`), `timeBeginPeriod`/`timeSetEvent`/`mmio*` (12), audio wrapper `wzAudio.dll` (6; paired dynamically with `ogg.dll`, `vorbisfile.dll`, `FreeImage.dll`) |
| `IMM32.dll` / `WS2_32.dll` / `ADVAPI32.dll` | IME text composition (12), Winsock2 (31 ordinals + `WSASend`), Windows Registry config reads & crypto (`SOFTWARE/<vendor>/Mu/Config` & `Connection`) |
| `dbghelp.dll` / `IPHLPAPI.DLL` | Minidumps & stack walks (`MiniDumpWriteDump`, `StackWalk64`), `GetAdaptersInfo` |
| `WININET.dll` / `CRYPT32.dll` / `urlmon.dll` / `ole32.dll` / `SHELL32.dll` / `VERSION.dll` | HTTP/FTP (`HttpOpenRequestW`, `FtpPutFileA`, `InternetOpenUrlA` - 15), X.509/PKCS7 (`CertOpenStore`, `CryptSignMessage`, `CryptDecryptMessage` - 33), `URLDownloadToFileA/W` (2), `ShellExecuteA`, version/COM helpers |

### 2.2 Extension DLL Stub Imports (3 DLLs, 12 APIs, 0 Exports)

- **`KERNEL32.dll` (10):** `GetCurrentThreadId`, `GetModuleHandleA`, `GetProcAddress`, `GetProcessHeap`, `GetCommandLineA`, `HeapAlloc`, `HeapFree`, `LoadLibraryA`, `GetVersionExA`, `FreeLibrary`
- **`USER32.dll` (1):** `MessageBoxA`
- **`IMM32.dll` (1):** `ImmSetCompositionWindow`

### 2.3 Legacy Runtime Behaviors vs Patched Hooks

- **Widescreen Resolution `5` (`1366x768`):** Unpatched `main.exe` switches `Resolution` only across 5 4:3 indices (`0..4`: `640x480`, `800x600`, `1024x768`, `1280x1024`, `1600x1200`), whereas companion `Scripts/1366x768.reg` sets `Resolution=dword:00000005`. The extension DLL hooks resolution lookup/sizing at runtime.
- **Connection Host, Port, Version, Serial & `127.0.0.1` Block:** Unpatched `main.exe` encodes a 5-byte `Version` via `byte - (i + 1)`, copies a 16-byte `Serial`, and explicitly rejects `127.0.0.1` (`cmp edx, 7Fh` -> `return 0`). `Data/Local/ServerInfo.bmd` (`331` B) is completely unreferenced by `main.exe` and decoded at runtime by the extension DLL.
- **Custom Legacy Extension BMDs & Skin Assets:** `main.exe` has zero string references to `Glow.bmd` (`122,880` B), `DataBase.bmd` (`40,172` B), `MacroConfig.bmd` (`4` B), `MonsterBar.bmd` (`175` B), or the legacy custom UI skin directory (`Data/...`: custom logo, `.OZJ`/`.OZT` panels, HP bars/balls, and `85` custom gem/jewel `.bmd` files).
- **Single-Instance & OpenGL Pipeline:** `main.exe` calls `FindWindowA(nullptr, "MuPlayer")` and sets up a 16-bit OpenGL `1.x` `PIXELFORMATDESCRIPTOR` (`dwFlags=0x25`, zero MSAA, no shaders).
- **Referenced Standard Data Files (`Data/`):** `main.exe` reads `config.ini` (`[LOGIN] Version=1.04.03`, `[FONT] FontSize1..4 = 0`, `[Exe] ExeName = main.exe`), `Data/Enc1.dat`, `Data/Dec2.dat`, `Data/Macro.txt`, `Data/Gate.bmd`, `Data/Local/ServerList.bmd`, `Mix.bmd`, `ItemAddOption.bmd`, `NPCDialogue.bmd`, `QuestProgress.bmd`, `Filter.bmd`, `FilterName.bmd`, `MonsterSkill.bmd`, `MasterSkillTreeData.bmd`, `MapCharacters.bmd`, `credit.bmd`, `pet.bmd`, `petdata.bmd`, `JewelOfHarmonyOption.bmd`, `JewelOfHarmonySmelt.bmd`, localized `Data/Local/<lang>/{Dialog,Item,movereq,Quest,Skill,SocketItem,Text}_<lang>.bmd`, `NpcName(<lang>).txt`, `Minimap_<lang>_<map>.bmd`, and InGameShop `IBS*.txt` scripts (with **zero `.pak` strings** in `main.exe`).
- **RTTI Highlights Observed in `main.exe`:** `CNewUI3DCamera` (`SEASON3B`), `CNewUIMainFrameWindow` (`SEASON3B`), `CShadowVolume`, `CSkillEffectMgr`, `CErrorReport`, `CCallStackDump`.

---

## 3. Feature Parity Comparison: Legacy S6 vs HNMO (`client/src/source/`)

| Feature / Subsystem | Legacy S6 (`main.exe` + Extension DLL) | HNMO (`client/src/source/`) | Parity Status |
|---|---|---|---|
| **Configuration Storage** | Split across Windows Registry (`Resolution`, `WindowMode`, `Sound/MusicOnOff`, `VolumeLevel`, `LangSelection`), minimal `config.ini`, and binary `ServerInfo.bmd` | Unified `config.ini` via `Data/GameConfig/GameConfig.h/.cpp` & `GameConfig*.h` (the game-config constants header) (`[Window]`, `[Audio]`, `[LOGIN]` w/ DPAPI `Dpapi.h`, `[CONNECTION SETTINGS]`, `[UI]`, `[Camera]`, `[Render]`, `[EnhancedTuning]`) | **Superseded / Clean C++** |
| **Server List & Connection Info** | Encrypted `ServerList.bmd` (`165` B) + extension-loaded `ServerInfo.bmd` (`331` B) + unpatched `127.0.0.1` reject | JSON `Data/Local/ServerList.json` (`ServerListJson.h`, `ServerListManager`, `ZzzOpenData.cpp`), `config.ini` (`ServerIP`/`ServerPort`/`WebPort`/`WebScheme`/`ServerRole`/`LastRealm`), `/u` validation, native `localhost`/`127.0.0.1` | **Superseded / Clean C++** |
| **Version & Serial** | Subtractive 5-byte `Version` + 16-byte `Serial`, overridden by extension DLL / `ServerInfo.bmd` | Defined in `Network/Server/WSclient.cpp` (`Version = {'2','0','4','0','4'}`, `Serial = "k1Pk2jcET48mxL3b"`) and `Dotnet/PacketFunctions_ClientToServer.cpp` | **Clean C++** |
| **Launcher / Multi-Client** | Static bypass of launcher gate; `FindWindowA("MuPlayer")` + `"MU launching"` class; multi-client in packed DLL | No legacy launcher gate; closes `"MuPlayer"` only at shutdown (`Winmain.cpp`); no `CreateMutex` single-instance lock | **Clean C++ (Multi-client open)** |
| **Resolutions, DPI & UI Scaling** | Unpatched `main.exe` has 5 4:3 modes (`640x480`..`1600x1200`); extension DLL unlocks `1366x768` | `Winmain.cpp` SDL3 display resolution helpers; `UI/Scaling/UITransform.h` (`PanelTransform`, `TypographyScale`, `UIScalePercent` 75–150%, `RmlTheme` `legacy`/`modern`) + `BundledFonts.h` & `OptionWindow.cpp` | **Clean C++ (Surpasses S6)** |
| **Minimize-to-Tray (`F12`/Tray)** | Common extension DLL feature (inside packed payload) | Not in game client (`BOOL g_bMinimizedEnabled = FALSE` unused in `Winmain.cpp`; tray app is separate `client/web/tray/HNMO.Tray.csproj`) | **Intentionally Not In-Process** |
| **Render Pipeline, MSAA & Fog** | OpenGL `1.x` `PFD` (16-bit, zero MSAA) + fixed-function `glFog*` | Cross-platform `SDL_gpu` (`MuRendererSDLGpu.cpp`: Vulkan / D3D12 / Metal), `0/2/4/8x` MSAA, `1..16x` Anisotropy, `Classic`/`Enhanced` look, `PostProcessing`, `SceneLighting.cpp` shader fog (`glFog*` stubbed in `GLCompatShim.cpp`) | **Surpassed in C++** |
| **FPS Limiter & VSync** | Legacy 25 FPS loop unless hooked | `SceneManager.cpp` (`SetTargetFps`), `OptionWindow.cpp` (`24, 30, 60, 120, 144, -1` Uncapped), `VSync`, focus-loss throttle, `FPS_ANIMATION_FACTOR` | **Clean C++** |
| **3D Camera (`F9`/`F10`/`F11`) & Zoom** | `CNewUI3DCamera` RTTI + runtime extension patches | `CameraManager.h/.cpp`, `DefaultCamera.cpp`, `OrbitalCamera.cpp` (`F9` cycle, `F10` zoom lock default `true`, `F11` reset, `[Camera] Zoom` default `1735`) | **Ported Cleanly in C++** |
| **Monster HP Bar (`F8`)** | Legacy `MonsterBar.bmd` + custom `.OZT` bars/balls | `NameWindow.cpp` (`VK_F8` toggle) + `MonsterHealthBar.cpp` using `DrawHealthBar` (custom legacy `.OZT` bars/balls unused) | **Native C++ (Different UI)** |
| **MU Helper & Auto-Reconnect** | Stock `1.04.03` `MacroUI` + `MacroConfig.bmd` + extension hooks | Full C++ & RmlUi `MUHelper/MuHelper.cpp`, `MuHelperBar.cpp` (`Home`), `MuHelperConfigWindow`, `UltimateAutoPlayWindow`, native `ReconnectManager.cpp` | **Clean C++ (Expanded)** |
| **Custom Jewels, Item Glow & Skinning** | Custom gem/jewel `.bmd`s (`85` files), `Glow.bmd` (`122,880` B), `DataBase.bmd`, custom `.OZJ`/`.OZT` skin pack | Not ported (legacy-extension specific): `Render/Items/ItemGlow.h` reads `Data/Effects/GlowColors.json` + item model JSONs | **Not Ported (Legacy-Only)** |
| **Integrity & Crash Logging** | Bypassed third-party anti-cheat/checksum + remote crash upload + minidumps | Signed `hnmo.pak` Ed25519 manifest (`Data/SeasonData/HnmoPak.cpp`); `ErrorReport.cpp` writes local `spdlog` logs with `VersionFiles` | **Replaced Cleanly** |
