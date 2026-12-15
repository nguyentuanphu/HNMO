#!/usr/bin/env python3
import tempfile
import unittest
from importlib.machinery import SourceFileLoader
from pathlib import Path

MODULE_PATH = Path(__file__).with_name("pack-client-data.py")
mod = SourceFileLoader("pack_client_data", str(MODULE_PATH)).load_module()


class PackClientDataTests(unittest.TestCase):
    def test_pack_and_verify_with_s9_overlay_and_tamper_rejection(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            (root / "Data" / "Item").mkdir(parents=True)
            (root / "Data_S9" / "Item").mkdir(parents=True)
            (root / "shaders").mkdir(parents=True)

            (root / "Data" / "Item" / "sword.bmd").write_bytes(b"s6-sword-data" * 10)
            (root / "Data_S9" / "Item" / "sword.bmd").write_bytes(b"s9-sword-data" * 10)
            (root / "shaders" / "basic.vert").write_bytes(b"void main() {}")

            pak = root / "Data" / "hnmo.pak"
            manifest = root / "Data" / "hnmo.pak.manifest.json"
            res = mod.pack(root, pak, manifest)
            self.assertEqual(res["entryCount"], 3)
            self.assertEqual(res["format"], "HNMOPAK1")
            self.assertNotIn("entries", res)
            self.assertLess(manifest.stat().st_size, 512)

            mod.verify_pak(pak, manifest)

            # Negative control: tampering a single byte inside hnmo.pak must fail verification
            data = bytearray(pak.read_bytes())
            data[30] ^= 0xFF
            pak.write_bytes(data)
            with self.assertRaises(ValueError):
                mod.verify_pak(pak, manifest)


if __name__ == "__main__":
    unittest.main()
