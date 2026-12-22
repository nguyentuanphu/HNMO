#!/usr/bin/env python3
import tempfile
import unittest
import zipfile
from importlib.machinery import SourceFileLoader
from pathlib import Path

MODULE_PATH = Path(__file__).with_name("check-client-names.py")
mod = SourceFileLoader("check_client_names", str(MODULE_PATH)).load_module()


def make_zip(path: Path, entries: dict[str, bytes]) -> Path:
    with zipfile.ZipFile(path, "w") as zf:
        for name, data in entries.items():
            zf.writestr(name, data)
    return path


class CheckClientNamesTests(unittest.TestCase):
    def test_clean_client_zip_passes(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            zp = make_zip(Path(tmp) / "HNMO-client.zip", {
                "HNMO-client/HNMO Launcher.exe": "HNMO Launcher".encode("utf-16-le"),
                "HNMO-client/game/HNMO-game.exe": b"mz",
                "HNMO-client/licenses/DejaVuSans-LICENSE": b"license",
                "HNMO-client/README.txt": b"Errors are written to HNMO-error.log.",
            })
            self.assertEqual(mod.main([str(zp)]), 0)

    def test_negative_controls_fail_closed(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            self.assertEqual(mod.main([str(make_zip(root / "bad1.zip", {"HNMO-client/Main.exe": b"mz"}))]), 1)
            self.assertEqual(mod.main([str(make_zip(root / "bad2.zip", {"HNMO-client/MuError.log": b"err"}))]), 1)
            self.assertEqual(mod.main([str(make_zip(root / "bad3.zip", {"HNMO-client/HNMO Launcher.exe": "MU Game Client Launcher".encode("utf-16-le")}))]), 1)
            self.assertEqual(mod.main([str(make_zip(root / "bad4.zip", {"HNMO-client/HNMO Launcher.exe": "127.127.127.127".encode("utf-16-le")}))]), 1)
            self.assertEqual(mod.main([str(make_zip(root / "bad5.zip", {"HNMO-client/HNMOIcon.png": b"png"}))]), 1)
            self.assertEqual(mod.main([str(make_zip(root / "bad6.zip", {"HNMO-client/HNMO.ico": b"ico"}))]), 1)
            self.assertEqual(mod.main([str(make_zip(root / "bad7.zip", {"HNMO-client/fonts/DejaVuSans.ttf": b"ttf"}))]), 1)
            self.assertEqual(mod.main([str(make_zip(root / "bad8.zip", {"fonts/DejaVuSans.ttf": b"ttf"}))]), 1)
            self.assertEqual(mod.main([str(make_zip(root / "bad9.zip", {"HNMO.app/Contents/Resources/fonts/NotoSansJP-Regular.otf": b"otf"}))]), 1)
            self.assertEqual(mod.main([str(make_zip(root / "bad10.zip", {"HNMO-client/game/custom.ttf": b"ttf"}))]), 1)


if __name__ == "__main__":
    unittest.main()
