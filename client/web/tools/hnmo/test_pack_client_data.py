#!/usr/bin/env python3
import re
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
            # Duplicate bytes across seasons at different paths should share the same pak offset (CAS dedup).
            shared_payload = b"shared-mesh-payload-" * 32
            (root / "Data" / "Item" / "IngameShop" / "wing.bmd") if False else None
            (root / "Data" / "Item" / "IngameShop").mkdir(parents=True)
            (root / "Data_S9" / "Item" / "Wing").mkdir(parents=True)
            (root / "Data" / "Item" / "IngameShop" / "wing.bmd").write_bytes(shared_payload)
            (root / "Data_S9" / "Item" / "Wing" / "wing.bmd").write_bytes(shared_payload)
            # Unneeded editor/backup files must never enter hnmo.pak.
            (root / "Data_S9" / "Object7").mkdir(parents=True)
            (root / "Data_S9" / "Object7" / "au_02.psd").write_bytes(b"8BPS-junk")
            (root / "Data_S9" / "World7").mkdir(parents=True)
            (root / "Data_S9" / "World7" / "EncTerrain7.attbak").write_bytes(b"attbak-junk")
            (root / "Data" / "Item" / "tmp.bak").write_bytes(b"bak-junk")
            (root / "shaders" / "basic.vert").write_bytes(b"void main() {}")
            (root / "fonts").mkdir(parents=True)
            (root / "fonts" / "DejaVuSans.ttf").write_bytes(b"TTF-DATA" * 8)
            (root / "fonts" / "NotoSansJP-Regular.otf").write_bytes(b"OTF-DATA" * 8)
            # Font licence/notice files must stay out of hnmo.pak (they ship under licenses/).
            (root / "fonts" / "DejaVuSans-LICENSE").write_bytes(b"license-text")
            (root / "fonts" / "Cousine-LICENSE.txt").write_bytes(b"license-text")
            (root / "fonts" / "MuMapName-NOTICE").write_bytes(b"notice-text")
            (root / "fonts" / "OFL.txt").write_bytes(b"ofl-text")

            pak = root / "Data" / "hnmo.pak"
            manifest = root / "Data" / "hnmo.pak.manifest.json"
            res = mod.pack(root, pak, manifest)
            self.assertEqual(res["entryCount"], 7)
            self.assertEqual(res["format"], "HNMOPAK1")
            self.assertNotIn("entries", res)
            self.assertLess(manifest.stat().st_size, 512)

            mod.verify_pak(pak, manifest)

            # Verify CAS offset sharing between Data and Data_S9 entries with identical bytes.
            import struct
            raw_pak = pak.read_bytes()
            idx = raw_pak[res["indexOffset"] :]
            pos = 0
            offsets = {}
            for _ in range(res["entryCount"]):
                _layer, _flags, plen, offset, _csize, _rsize, _sha = mod.ENTRY_STRUCT.unpack_from(idx, pos)
                pos += mod.ENTRY_STRUCT.size
                epath = idx[pos : pos + plen].decode("utf-8")
                pos += plen
                offsets[(_layer, epath)] = offset
            self.assertEqual(
                offsets[(0, "data/item/ingameshop/wing.bmd")],
                offsets[(1, "data/item/wing/wing.bmd")],
            )
            self.assertIn((0, "fonts/dejavusans.ttf"), offsets)
            self.assertIn((0, "fonts/notosansjp-regular.otf"), offsets)
            self.assertFalse(any(p.endswith((".psd", ".attbak", ".bak")) for _, p in offsets))
            self.assertFalse(any("license" in p or "notice" in p or p.endswith("ofl.txt") for _, p in offsets))

            # Negative control: tampering a single byte inside hnmo.pak must fail verification
            data = bytearray(pak.read_bytes())
            data[30] ^= 0xFF
            pak.write_bytes(data)
            with self.assertRaises(ValueError):
                mod.verify_pak(pak, manifest)

    def test_pack_includes_ingame_shop_scripts_and_banners(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            s6_script = root / "Data" / "InGameShopScript" / "512.2012.084"
            s6_banner = root / "Data" / "InGameShopBanner" / "583.2011.001"
            s9_script = root / "Data_S9" / "InGameShopScript" / "512.2014.124"
            s6_script.mkdir(parents=True)
            s6_banner.mkdir(parents=True)
            s9_script.mkdir(parents=True)

            for name in ("IBSCategory.txt", "IBSPackage.txt", "IBSProduct.txt"):
                (s6_script / name).write_text(f"sample-{name}\n", encoding="utf-8")
                (s9_script / name).write_text(f"s9-{name}\n", encoding="utf-8")
            (s6_banner / "IBSBanner.txt").write_text("1@Banner\n", encoding="utf-8")

            pak = root / "Data" / "hnmo.pak"
            manifest = root / "Data" / "hnmo.pak.manifest.json"
            res = mod.pack(root, pak, manifest)
            mod.verify_pak(pak, manifest)

            raw_pak = pak.read_bytes()
            idx = raw_pak[res["indexOffset"] :]
            pos = 0
            entries = set()
            for _ in range(res["entryCount"]):
                layer, _flags, plen, _off, _cs, _rs, _sha = mod.ENTRY_STRUCT.unpack_from(idx, pos)
                pos += mod.ENTRY_STRUCT.size
                epath = idx[pos : pos + plen].decode("utf-8")
                pos += plen
                entries.add((layer, epath))

            self.assertIn((0, "data/ingameshopscript/512.2012.084/ibscategory.txt"), entries)
            self.assertIn((0, "data/ingameshopscript/512.2012.084/ibspackage.txt"), entries)
            self.assertIn((0, "data/ingameshopscript/512.2012.084/ibsproduct.txt"), entries)
            self.assertIn((0, "data/ingameshopbanner/583.2011.001/ibsbanner.txt"), entries)
            self.assertIn((1, "data/ingameshopscript/512.2014.124/ibscategory.txt"), entries)

    def test_require_s9_interface_fails_when_mainframe_ozg_is_missing(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            (root / "Data" / "Item").mkdir(parents=True)
            (root / "Data" / "Item" / "sword.bmd").write_bytes(b"s6-sword")
            (root / "Data_S9" / "Interface" / "GFx").mkdir(parents=True)

            pak = root / "Data" / "hnmo.pak"
            manifest = root / "Data" / "hnmo.pak.manifest.json"
            with self.assertRaises(ValueError):
                mod.pack(root, pak, manifest, require_s9_interface=True)

            mod.pack(root, pak, manifest, require_s9_interface=False)
            with self.assertRaises(ValueError):
                mod.verify_pak(pak, manifest, require_s9_interface=True)

            (root / "Data_S9" / "Interface" / "GFx" / "MainFrame.ozg").write_bytes(b"ozg-bytes")
            mod.pack(root, pak, manifest, require_s9_interface=True)
            mod.verify_pak(pak, manifest, require_s9_interface=True)

    def test_loose_files_stay_out_of_the_pak(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            for rel in (
                "Data/Item/sword.bmd",
                "Data/Macro.txt",
                "Data/TexturePacks/upscaled/Item/sword.OZJ",
                "Data/InGameShopScript/512.2012.084/IBSProduct.txt",
                "Data/hnmo.client.integrity.json",
                "Data/hnmo.client.integrity.json.sig",
                "Data_S9/Macro.txt",
                "Data_S9/World96/Terrain.map",
            ):
                (root / rel).parent.mkdir(parents=True, exist_ok=True)
                (root / rel).write_bytes(rel.encode())
            self.assertEqual(
                [(layer, path) for layer, path, _ in mod.collect_entries(root)],
                [
                    (0, "data/ingameshopscript/512.2012.084/ibsproduct.txt"),
                    (0, "data/item/sword.bmd"),
                    (1, "data/world96/terrain.map"),
                ],
            )
            self.assertTrue(all(reason.strip() for reason in mod.LOOSE_FILES.values()))

    def test_the_game_has_the_same_list_of_loose_files(self) -> None:
        source = (MODULE_PATH.parents[3] / "src/source/Data/SeasonData/SeasonDataRoot.cpp").read_text(encoding="utf-8")
        listed = re.search(r"LooseBesidePak\[\] = \{(.*?)\};", source, re.S)
        self.assertIsNotNone(listed)
        self.assertEqual(re.findall(r'"([^"]+)"', listed.group(1)), list(mod.LOOSE_FILES))

    def test_the_delivered_package_has_its_data_in_the_pak_only(self) -> None:
        """Both package scripts pack always: no switch goes back to loose files, and what was packed is deleted."""
        for name in ("package-client.ps1", "package-client-macos.sh"):
            script = MODULE_PATH.with_name(name).read_text(encoding="utf-8-sig")
            self.assertRegex(script, r"pack-client-data\.py", name)
            self.assertIn("--require-s9-interface", script, name)
        windows = MODULE_PATH.with_name("package-client.ps1").read_text(encoding="utf-8-sig")
        self.assertIn("foreach ($d in @('Data_S9', 'shaders', 'fonts'))", windows)


if __name__ == "__main__":
    unittest.main()
