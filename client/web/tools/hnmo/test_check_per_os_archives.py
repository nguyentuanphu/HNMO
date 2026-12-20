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
            })
            self.assertEqual(mod.main(["--target", "win-x64", str(win)]), 0)

            lx64 = make_targz(root / "HNMO-linux-x64.tar.gz", {
                "HNMO/postgres/linux-x64/share/extension/plpgsql--1.0.sql": b"sql",
                "HNMO/postgres/linux-x64/share/timezone/UTC": b"tz",
                "HNMO/postgres/linux-x64/lib/plpgsql.so": b"elf",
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


if __name__ == "__main__":
    unittest.main()
