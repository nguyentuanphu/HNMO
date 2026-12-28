#!/usr/bin/env python3
import io
import tarfile
import tempfile
import unittest
import zipfile
from pathlib import Path

from importlib.machinery import SourceFileLoader

MODULE_PATH = Path(__file__).with_name("check-per-os-archives.py")
mod = SourceFileLoader("check_per_os_archives", str(MODULE_PATH)).load_module()

REQUIRED_MAP_JS = "HNMO/server/wwwroot/_content/HNMO.Web.Map/js/HNMO.Web.Map.js"


def make_zip(path: Path, entries: dict[str, bytes]) -> Path:
    with zipfile.ZipFile(path, "w") as zf:
        for name, data in entries.items():
            zf.writestr(name, data)
    return path


def make_targz(path: Path, entries: dict[str, bytes]) -> Path:
    with tarfile.open(path, "w:gz") as tf:
        for name, data in entries.items():
            info = tarfile.TarInfo(name)
            info.size = len(data)
            tf.addfile(info, io.BytesIO(data))
    return path


class CheckPerOsArchivesTests(unittest.TestCase):
    def test_clean_archives_pass(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            win = make_zip(root / "HNMO-windows-x64.zip", {
                "HNMO/Start HNMO.bat": b"@echo off\r\n",
                "HNMO/launcher/start-hidden.vbs": b"' hidden\r\n",
                "HNMO/launcher/hnmo-tray.ps1": b"# tray\r\n",
                "HNMO/launcher/Start HNMO.exe": b"mz",
                "HNMO/launcher/Start HNMO.dll": b"mz",
                "HNMO/server/HNMO.Startup.exe": b"mz",
                "HNMO/server/HNMO.Security.Native.dll": b"mz",
                "HNMO/postgres/bin/postgres.exe": b"mz",
                "HNMO/Data/World1/Terrain1.att": b"data",
                REQUIRED_MAP_JS: b"System.register([],function(){});",
            })
            self.assertEqual(mod.main(["--target", "win-x64", str(win)]), 0)

            lx64 = make_targz(root / "HNMO-linux-x64.tar.gz", {
                "HNMO/start-hnmo.sh": b"#!/usr/bin/env bash\n",
                "HNMO/stop-hnmo.sh": b"#!/usr/bin/env bash\n",
                "HNMO/server/HNMO.Startup": b"elf",
                "HNMO/postgres/linux-x64/bin/postgres": b"elf",
                "HNMO/server/libe_sqlite3.so": b"elf",
                REQUIRED_MAP_JS: b"System.register([],function(){});",
            })
            self.assertEqual(mod.main(["--target", "linux-x64", str(lx64)]), 0)

            larm64 = make_targz(root / "HNMO-linux-arm64.tar.gz", {
                "HNMO/start-hnmo.sh": b"#!/usr/bin/env bash\n",
                "HNMO/stop-hnmo.sh": b"#!/usr/bin/env bash\n",
                "HNMO/server/HNMO.Startup": b"elf",
                "HNMO/postgres/linux-arm64/bin/postgres": b"elf",
                "HNMO/server/libe_sqlite3.so": b"elf",
                REQUIRED_MAP_JS: b"System.register([],function(){});",
            })
            self.assertEqual(mod.main(["--target", "linux-arm64", str(larm64)]), 0)

            inner_mac = io.BytesIO()
            with zipfile.ZipFile(inner_mac, "w") as zf:
                zf.writestr("HNMO/start-hnmo.sh", b"#!/usr/bin/env bash\n")
                zf.writestr("HNMO/stop-hnmo.sh", b"#!/usr/bin/env bash\n")
                zf.writestr("HNMO/Start HNMO.command", b"#!/usr/bin/env bash\n")
                zf.writestr("HNMO/runtime/osx-arm64/dotnet", b"macho")
                zf.writestr("HNMO/postgres/osx-x64/bin/postgres", b"macho")
                zf.writestr("HNMO/server/HNMO.GameLogic.dll", b"il")
                zf.writestr(REQUIRED_MAP_JS, b"System.register([],function(){});")
            mac = make_zip(root / "HNMO-macos.zip", {
                "Start HNMO.app/Contents/MacOS/start": b"macho",
                "Start HNMO.app/Contents/Resources/start.sh": b"#!/usr/bin/env bash\n",
                "Start HNMO.app/Contents/Resources/HNMO.zip": inner_mac.getvalue(),
            })
            self.assertEqual(mod.main(["--target", "macos", str(mac)]), 0)

    def test_cross_os_files_fail_closed(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            bad_win = make_zip(root / "HNMO-windows-x64.zip", {
                "HNMO/server/HNMO.Startup.exe": b"mz",
                "HNMO/postgres/linux-x64/bin/postgres": b"elf",
            })
            self.assertEqual(mod.main(["--target", "win-x64", str(bad_win)]), 1)

            bad_lx64 = make_targz(root / "HNMO-linux-x64.tar.gz", {
                "HNMO/server/HNMO.Startup": b"elf",
                "HNMO/postgres/linux-arm64/bin/postgres": b"elf",
            })
            self.assertEqual(mod.main(["--target", "linux-x64", str(bad_lx64)]), 1)

    def test_cross_os_launcher_scripts_fail_closed(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            for name in ("HNMO/start-hnmo.sh", "HNMO/stop-hnmo.sh", "HNMO/Start HNMO.command"):
                with self.subTest(target="win-x64", entry=name):
                    archive = make_zip(root / f"win-{Path(name).name}.zip", {
                        "HNMO/server/HNMO.Startup.exe": b"mz",
                        name: b"#!/usr/bin/env bash\n",
                    })
                    self.assertEqual(mod.main(["--target", "win-x64", str(archive)]), 1)

            linux_forbidden = (
                "HNMO/Start HNMO.bat",
                "HNMO/launcher/start-hidden.vbs",
                "HNMO/launcher/hnmo-tray.ps1",
                "HNMO/launcher/Start HNMO.exe",
                "HNMO/launcher/Start HNMO.dll",
                "HNMO/Start HNMO.command",
            )
            for target in ("linux-x64", "linux-arm64"):
                for name in linux_forbidden:
                    with self.subTest(target=target, entry=name):
                        archive = make_targz(root / f"{target}-{Path(name).name}.tar.gz", {
                            "HNMO/server/HNMO.Startup": b"elf",
                            name: b"data",
                        })
                        self.assertEqual(mod.main(["--target", target, str(archive)]), 1)

            mac_forbidden = (
                "HNMO/Start HNMO.bat",
                "HNMO/launcher/start-hidden.vbs",
                "HNMO/launcher/hnmo-tray.ps1",
                "HNMO/launcher/Start HNMO.exe",
                "HNMO/launcher/Start HNMO.dll",
            )
            for name in mac_forbidden:
                with self.subTest(target="macos", entry=name):
                    inner = io.BytesIO()
                    with zipfile.ZipFile(inner, "w") as zf:
                        zf.writestr("HNMO/runtime/osx-arm64/dotnet", b"macho")
                        zf.writestr(name, b"data")
                    archive = make_zip(root / f"mac-{Path(name).name}.zip", {
                        "Start HNMO.app/Contents/MacOS/start": b"macho",
                        "Start HNMO.app/Contents/Resources/HNMO.zip": inner.getvalue(),
                    })
                    self.assertEqual(mod.main(["--target", "macos", str(archive)]), 1)

    def test_single_file_loose_server_dlls_and_configs_fail_closed(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            for idx, entry in enumerate((
                "HNMO/server/HNMO.GameLogic.dll",
                "HNMO/server/vi/HNMO.Startup.resources.dll",
                "HNMO/server/runtimes/win-x64/native/HNMO.Security.Native.dll",
                "HNMO/server/HNMO.Startup.deps.json",
                "HNMO/server/HNMO.Startup.runtimeconfig.json",
                "HNMO/./server/HNMO.GameLogic.dll",
                "HNMO/foo/../server/HNMO.GameLogic.dll",
                "HNMO//server/HNMO.GameLogic.dll",
                "usr/lib/hnmo/./server/HNMO.Startup.deps.json",
                "HNMO/server/hnmo.security.native.dll",
            )):
                with self.subTest(target="win-x64", entry=entry):
                    bad = make_zip(root / f"bad-win-{idx}.zip", {
                        "HNMO/server/HNMO.Startup.exe": b"mz",
                        entry: b"bad",
                    })
                    self.assertEqual(mod.main(["--target", "win-x64", str(bad)]), 1)

            for target in ("linux-x64", "linux-arm64"):
                for idx, entry in enumerate((
                    "HNMO/server/HNMO.GameLogic.dll",
                    "HNMO/server/HNMO.Security.Native.dll",
                    "HNMO/server/vi/HNMO.Startup.resources.dll",
                    "HNMO/server/HNMO.Startup.deps.json",
                    "HNMO/server/HNMO.Startup.runtimeconfig.json",
                    "HNMO/./server/HNMO.GameLogic.dll",
                    "HNMO/foo/../server/HNMO.GameLogic.dll",
                    "HNMO//server/HNMO.GameLogic.dll",
                    "usr/lib/hnmo/./server/HNMO.Startup.deps.json",
                )):
                    with self.subTest(target=target, entry=entry):
                        bad = make_targz(root / f"bad-{target}-{idx}.tar.gz", {
                            "HNMO/server/HNMO.Startup": b"elf",
                            entry: b"bad",
                        })
                        self.assertEqual(mod.main(["--target", target, str(bad)]), 1)


class TestControlHtmlRemovedGuard(unittest.TestCase):
    def test_removed_control_ui_files_fail_closed_across_targets(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            for name in (
                "HNMO/web/wwwroot/control.html",
                "HNMO/web/wwwroot/js/controlPage.js",
                "HNMO/web/wwwroot/js/controlPage.min.js",
                "HNMO/web/wwwroot/control-recovery.html",
                "HNMO/web/wwwroot/js/controlRecoveryPage.js",
            ):
                bad_zip = make_zip(root / f"bad-{Path(name).name}.zip", {name: b"legacy"})
                self.assertEqual(mod.main(["--target", "win-x64", str(bad_zip)]), 1, name)
                bad_tar = make_targz(root / f"bad-{Path(name).name}.tar.gz", {name: b"legacy"})
                self.assertEqual(mod.main(["--target", "linux-x64", str(bad_tar)]), 1, name)
class TestPostgresTrimGuards(unittest.TestCase):
    def test_clean_trimmed_postgres_entries_pass(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            win = make_zip(root / "HNMO-windows-x64.zip", {
                "HNMO/postgres/share/timezone/UTC": b"tz",
                "HNMO/postgres/share/timezonesets/Default": b"tzs",
                "HNMO/postgres/share/tsearch_data/english.stop": b"stop",
                "HNMO/postgres/share/extension/plpgsql.control": b"ext",
                "HNMO/postgres/lib/plpgsql.dll": b"dll",
                "HNMO/postgres/bin/libcurl.lib": b"lib",
                REQUIRED_MAP_JS: b"System.register([],function(){});",
            })
            self.assertEqual(mod.main(["--target", "win-x64", str(win)]), 0)

            lx64 = make_targz(root / "HNMO-linux-x64.tar.gz", {
                "HNMO/postgres/linux-x64/share/extension/plpgsql--1.0.sql": b"sql",
                "HNMO/postgres/linux-x64/share/timezone/UTC": b"tz",
                "HNMO/postgres/linux-x64/lib/plpgsql.so": b"elf",
                REQUIRED_MAP_JS: b"System.register([],function(){});",
            })
            self.assertEqual(mod.main(["--target", "linux-x64", str(lx64)]), 0)

    def test_forbidden_postgres_trim_entries_fail_closed(self) -> None:
        win_cases = [
            "HNMO/postgres/share/locale/vi/LC_MESSAGES/postgres-16.mo",
            "HNMO/postgres/lib/libpq.lib",
            "HNMO/postgres/lib/pkgconfig/libpq.pc",
            "HNMO/postgres/include/libpq-fe.h",
        ]
        lx64_cases = [
            "HNMO/postgres/linux-x64/share/locale/vi/LC_MESSAGES/postgres-16.mo",
            "HNMO/postgres/linux-x64/lib/pkgconfig/libpq.pc",
            "HNMO/postgres/linux-x64/include/libpq-fe.h",
            "HNMO/postgres/linux-x64/lib/libpq.lib",
        ]
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            for idx, entry in enumerate(win_cases):
                with self.subTest(target="win-x64", entry=entry):
                    archive = make_zip(root / f"bad-win-{idx}.zip", {entry: b"bad"})
                    self.assertEqual(mod.main(["--target", "win-x64", str(archive)]), 1)

            for idx, entry in enumerate(lx64_cases):
                with self.subTest(target="linux-x64", entry=entry):
                    archive = make_targz(root / f"bad-lx64-{idx}.tar.gz", {entry: b"bad"})
                    self.assertEqual(mod.main(["--target", "linux-x64", str(archive)]), 1)

            bad_arm64 = make_targz(root / "bad-arm64.tar.gz", {
                "HNMO/postgres/linux-arm64/lib/pkgconfig/libpq.pc": b"bad",
            })
            self.assertEqual(mod.main(["--target", "linux-arm64", str(bad_arm64)]), 1)

            inner_mac = io.BytesIO()
            with zipfile.ZipFile(inner_mac, "w") as zf:
                zf.writestr("HNMO/postgres/osx-arm64/lib/pkgconfig/libpq.pc", b"bad")
            bad_mac = make_zip(root / "bad-mac.zip", {
                "Start HNMO.app/Contents/MacOS/start": b"macho",
                "Start HNMO.app/Contents/Resources/HNMO.zip": inner_mac.getvalue(),
            })
            self.assertEqual(mod.main(["--target", "macos", str(bad_mac)]), 1)


class TestSingleHostDataGuard(unittest.TestCase):
    def test_single_host_s9_overlay_passes_and_legacy_data_s9_fails(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            ok_win = make_zip(root / "HNMO-windows-x64-ok.zip", {
                "HNMO/server/HNMO.Startup.exe": b"mz",
                "HNMO/Data/packs/world1.hpk": b"hpk",
                "HNMO/Data/packs/s9/world92.hpk": b"hpk",
                "HNMO/Data_S9x/custom.bmd": b"not-legacy-data-s9",
                REQUIRED_MAP_JS: b"System.register([],function(){});",
            })
            self.assertEqual(mod.main(["--target", "win-x64", str(ok_win)]), 0)

            bad_win = make_zip(root / "HNMO-windows-x64-legacy.zip", {
                "HNMO/server/HNMO.Startup.exe": b"mz",
                "HNMO/Data_S9/packs/world92.hpk": b"hpk",
            })
            self.assertEqual(mod.main(["--target", "win-x64", str(bad_win)]), 1)

            bad_bare = make_zip(root / "HNMO-linux-bare-legacy.zip", {
                "data_s9/world92.hpk": b"hpk",
            })
            self.assertEqual(mod.main(["--target", "linux-x64", str(bad_bare)]), 1)

            bad_lx64 = make_targz(root / "HNMO-linux-x64-legacy.tar.gz", {
                "HNMO/server/HNMO.Startup": b"elf",
                "HNMO/data_s9/packs/world92.hpk": b"hpk",
            })
            self.assertEqual(mod.main(["--target", "linux-x64", str(bad_lx64)]), 1)

            inner_mac = io.BytesIO()
            with zipfile.ZipFile(inner_mac, "w") as zf:
                zf.writestr("HNMO/runtime/osx-arm64/dotnet", b"macho")
                zf.writestr("HNMO/Data_S9/Interface/GFx/MainFrame.gfx", b"gfx")
            bad_mac = make_zip(root / "HNMO-macos-legacy.zip", {
                "Start HNMO.app/Contents/MacOS/start": b"macho",
                "Start HNMO.app/Contents/Resources/HNMO.zip": inner_mac.getvalue(),
            })
            self.assertEqual(mod.main(["--target", "macos", str(bad_mac)]), 1)


class TestControlHtmlRemovedGuard(unittest.TestCase):
    def test_removed_control_ui_files_fail_closed_across_targets(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            for name in (
                "HNMO/web/wwwroot/control.html",
                "HNMO/web/wwwroot/js/controlPage.js",
                "HNMO/web/wwwroot/js/controlPage.min.js",
                "HNMO/web/wwwroot/control-recovery.html",
                "HNMO/web/wwwroot/js/controlRecoveryPage.js",
            ):
                bad_zip = make_zip(root / f"bad-{Path(name).name}.zip", {name: b"legacy"})
                self.assertEqual(mod.main(["--target", "win-x64", str(bad_zip)]), 1, name)
                bad_tar = make_targz(root / f"bad-{Path(name).name}.tar.gz", {name: b"legacy"})
                self.assertEqual(mod.main(["--target", "linux-x64", str(bad_tar)]), 1, name)


class TestRequiredWebMapScriptGuard(unittest.TestCase):
    def test_missing_empty_or_wrong_case_web_map_js_fails_all_targets(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            win_missing = make_zip(root / "win-missing.zip", {"HNMO/server/HNMO.Startup.exe": b"mz"})
            self.assertEqual(mod.main(["--target", "win-x64", str(win_missing)]), 1)

            win_empty = make_zip(root / "win-empty.zip", {
                "HNMO/server/HNMO.Startup.exe": b"mz",
                REQUIRED_MAP_JS: b"",
            })
            self.assertEqual(mod.main(["--target", "win-x64", str(win_empty)]), 1)

            for target in ("linux-x64", "linux-arm64"):
                lx_missing = make_targz(root / f"{target}-missing.tar.gz", {"HNMO/server/HNMO.Startup": b"elf"})
                self.assertEqual(mod.main(["--target", target, str(lx_missing)]), 1)
                lx_case = make_targz(root / f"{target}-case.tar.gz", {
                    "HNMO/server/HNMO.Startup": b"elf",
                    REQUIRED_MAP_JS.lower(): b"System.register([],function(){});",
                })
                self.assertEqual(mod.main(["--target", target, str(lx_case)]), 1)

            mac_folder_missing = make_zip(root / "mac-folder-missing.zip", {"HNMO/runtime/osx-arm64/dotnet": b"macho"})
            self.assertEqual(mod.main(["--target", "macos", str(mac_folder_missing)]), 1)

            inner_missing = io.BytesIO()
            with zipfile.ZipFile(inner_missing, "w") as zf:
                zf.writestr("HNMO/runtime/osx-arm64/dotnet", b"macho")
            mac_app_missing = make_zip(root / "mac-app-missing.zip", {
                "Start HNMO.app/Contents/MacOS/start": b"macho",
                "Start HNMO.app/Contents/Resources/HNMO.zip": inner_missing.getvalue(),
            })
            self.assertEqual(mod.main(["--target", "macos", str(mac_app_missing)]), 1)

            mac_folder_ok = make_zip(root / "mac-folder-ok.zip", {
                "HNMO/runtime/osx-arm64/dotnet": b"macho",
                REQUIRED_MAP_JS: b"System.register([],function(){});",
            })
            self.assertEqual(mod.main(["--target", "macos", str(mac_folder_ok)]), 0)

    def test_runtime_state_and_secrets_fail_closed(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            clean_client = make_zip(root / "HNMO-client.zip", {
                "HNMO-client/HNMO.exe": b"mz",
                "HNMO-client/game/HNMO-game.exe": b"mz",
                "HNMO-client/Data/hnmo.pak": b"pak",
            })
            self.assertEqual(mod.main(["--target", "client", str(clean_client)]), 0)

            planted = [
                ("HNMO/save/hnmo-settings.json", b"{}"),
                ("HNMO/save/host-setup.token", b"secret"),
                ("HNMO/logs/server.log", b"log"),
                ("HNMO/updates/1.0.9.update", b"upd"),
                ("HNMO/server/signing.pem", b"key"),
                ("HNMO/server/api.key", b"key"),
                ("HNMO/server/auth.token", b"tok"),
            ]
            for idx, (entry_name, data) in enumerate(planted):
                bad_win = make_zip(root / f"bad-win-{idx}.zip", {
                    "HNMO/server/HNMO.Startup.exe": b"mz",
                    REQUIRED_MAP_JS: b"System.register([],function(){});",
                    entry_name: data,
                })
                self.assertEqual(mod.main(["--target", "win-x64", str(bad_win)]), 1, entry_name)

                bad_lx = make_targz(root / f"bad-lx-{idx}.tar.gz", {
                    "HNMO/server/HNMO.Startup": b"elf",
                    REQUIRED_MAP_JS: b"System.register([],function(){});",
                    entry_name: data,
                })
                self.assertEqual(mod.main(["--target", "linux-x64", str(bad_lx)]), 1, entry_name)

                client_entry = entry_name.replace("HNMO/", "HNMO-client/", 1)
                bad_cli = make_zip(root / f"bad-cli-{idx}.zip", {
                    "HNMO-client/HNMO.exe": b"mz",
                    "HNMO-client/game/HNMO-game.exe": b"mz",
                    client_entry: data,
                })
                self.assertEqual(mod.main(["--target", "client", str(bad_cli)]), 1, client_entry)


if __name__ == "__main__":
    unittest.main()
