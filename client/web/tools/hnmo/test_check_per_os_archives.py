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
                "HNMO/server/HNMO.Startup.exe": b"mz",
                "HNMO/postgres/bin/postgres.exe": b"mz",
                "HNMO/Data/World1/Terrain1.att": b"data",
            })
            self.assertEqual(mod.main(["--target", "win-x64", str(win)]), 0)

            lx64 = make_targz(root / "HNMO-linux-x64.tar.gz", {
                "HNMO/server/HNMO.Startup": b"elf",
                "HNMO/postgres/linux-x64/bin/postgres": b"elf",
                "HNMO/server/libe_sqlite3.so": b"elf",
            })
            self.assertEqual(mod.main(["--target", "linux-x64", str(lx64)]), 0)

            inner_mac = io.BytesIO()
            with zipfile.ZipFile(inner_mac, "w") as zf:
                zf.writestr("HNMO/runtime/osx-arm64/dotnet", b"macho")
                zf.writestr("HNMO/postgres/osx-x64/bin/postgres", b"macho")
            mac = make_zip(root / "HNMO-macos.zip", {
                "Start HNMO.app/Contents/MacOS/start": b"macho",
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


class TestControlHtmlRemovedGuard(unittest.TestCase):
    def test_removed_control_ui_files_fail_closed_across_targets(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            for name in (
                "HNMO/web/wwwroot/control.html",
                "HNMO/web/wwwroot/js/controlPage.js",
                "HNMO/web/wwwroot/js/controlPage.min.js",
            ):
                bad_zip = make_zip(root / f"bad-{Path(name).name}.zip", {name: b"legacy"})
                self.assertEqual(mod.main(["--target", "win-x64", str(bad_zip)]), 1, name)
                bad_tar = make_targz(root / f"bad-{Path(name).name}.tar.gz", {name: b"legacy"})
                self.assertEqual(mod.main(["--target", "linux-x64", str(bad_tar)]), 1, name)

    def test_control_recovery_html_remains_allowed(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            ok_zip = make_zip(root / "ok.zip", {
                "HNMO/web/wwwroot/control-recovery.html": b"<!doctype html>",
                "HNMO/web/wwwroot/js/controlRecoveryPage.js": b"// recovery",
            })
            self.assertEqual(mod.main(["--target", "win-x64", str(ok_zip)]), 0)


if __name__ == "__main__":
    unittest.main()
