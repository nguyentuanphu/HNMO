#!/usr/bin/env python3
import os
import re
import shutil
import subprocess
import tempfile
import unittest
import wave
from importlib.machinery import SourceFileLoader
from pathlib import Path

MODULE_PATH = Path(__file__).with_name("pack-client-data.py")
mod = SourceFileLoader("pack_client_data", str(MODULE_PATH)).load_module()

BIT_EXACT = "-map_metadata -1 -fflags +bitexact -flags:a +bitexact"


def read_entries(data_dir: Path, manifest: dict) -> dict[tuple[int, str], tuple[str, int]]:
    """(layer, path) -> (pack, offset) of every entry of every pack."""
    found: dict[tuple[int, str], tuple[str, int]] = {}
    for line in manifest["packs"]:
        idx = (data_dir / line["name"]).read_bytes()[line["indexOffset"] :]
        pos = 0
        for _ in range(line["entryCount"]):
            layer, _flags, plen, offset, _csize, _rsize, _sha = mod.ENTRY_STRUCT.unpack_from(idx, pos)
            pos += mod.ENTRY_STRUCT.size
            found[(layer, idx[pos : pos + plen].decode("utf-8"))] = (line["name"], offset)
            pos += plen
    return found


def write_tree(root: Path, files: dict[str, bytes]) -> None:
    for rel, data in files.items():
        (root / rel).parent.mkdir(parents=True, exist_ok=True)
        (root / rel).write_bytes(data)


# One file for every pack, and for the folders that have none of their own.
SAMPLE = {
    "Data/Interface/button.ozt": b"button" * 50,
    "Data/Local/Eng/Text.bmd": b"text" * 50,
    "Data/Monsters/table.json": b"{}",
    "Data/readme.cws": b"walk",
    "Data/Monster/monster01.bmd": b"monster" * 50,
    "Data/NPC/npc01.bmd": b"npc" * 50,
    "Data/Item/sword.bmd": b"sword" * 50,
    "Data/Player/player.bmd": b"player" * 50,
    "Data/Object1/tree.bmd": b"tree" * 50,
    "Data/World1/Terrain.map": b"terrain" * 50,
    "Data/Music/theme.mp3": b"theme" * 50,
    "Data/Sound/hit.ogg": b"hit" * 50,
    "Data_S9/Item/sword.bmd": b"s9sword" * 50,
    "Data_S9/Sound/hit.ogg": b"hit" * 50,
    "shaders/basic.vert": b"void main() {}",
    "fonts/DejaVuSans.ttf": b"ttf" * 50,
}


class PackClientDataTests(unittest.TestCase):
    def test_every_file_is_in_the_pack_of_its_group(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            write_tree(root, SAMPLE)
            manifest = mod.pack(root, root / "out")
            mod.verify_packs(root / "out")
            packs: dict[str, list[str]] = {name: [] for name in mod.PACKS}
            for (layer, path), (name, _) in read_entries(root / "out", manifest).items():
                packs[name].append(f"{layer}:{path}")
            self.assertEqual(
                packs,
                {
                    "hnmo.pak": [
                        "0:data/interface/button.ozt",
                        "0:data/local/eng/text.bmd",
                        "0:data/monsters/table.json",
                        "0:data/readme.cws",
                        "0:fonts/dejavusans.ttf",
                        "0:shaders/basic.vert",
                    ],
                    "hnmo-monster.pak": ["0:data/monster/monster01.bmd", "0:data/npc/npc01.bmd"],
                    "hnmo-character.pak": ["0:data/item/sword.bmd", "0:data/player/player.bmd"],
                    "hnmo-map.pak": ["0:data/object1/tree.bmd", "0:data/world1/terrain.map"],
                    "hnmo-sound.pak": ["0:data/music/theme.mp3", "0:data/sound/hit.ogg"],
                    "hnmo-season9.pak": ["1:data/item/sword.bmd", "1:data/sound/hit.ogg"],
                },
            )

    def test_the_same_files_give_the_same_bytes_and_a_change_touches_only_its_pack(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            # Written in another order, at other times, in another folder: nothing of that may reach a pack.
            first, second = Path(tmp) / "first", Path(tmp) / "second folder"
            write_tree(first, SAMPLE)
            write_tree(second, dict(reversed(SAMPLE.items())))
            for index, path in enumerate(sorted(second.rglob("*"))):
                os.utime(path, (1_000_000_000 + index, 1_000_000_000 + index))
            one, two = mod.pack(first, first / "out"), mod.pack(second, second / "out")
            self.assertEqual(one, two)
            # What the launchers of 1.0.9 read describes hnmo.pak.
            self.assertEqual(
                [one[key] for key in ("schemaVersion", "format", "entryCount", "indexOffset", "indexSha256", "pakSize")],
                [1, "HNMOPAK1", *(one["packs"][0][key] for key in ("entryCount", "indexOffset", "indexSha256", "size"))],
            )
            for name in (*mod.PACKS, mod.MANIFEST_NAME):
                self.assertEqual((first / "out" / name).read_bytes(), (second / "out" / name).read_bytes(), name)

            write_tree(second, {"Data/Local/Eng/Text.bmd": b"another text" * 50})
            three = mod.pack(second, second / "out")
            self.assertEqual(len(one["packs"]), len(three["packs"]))
            changed = [
                new["name"] for old, new in zip(one["packs"], three["packs"]) if old["sha256"] != new["sha256"]
            ]
            self.assertEqual(changed, ["hnmo.pak"])

    def test_packs_of_two_releases_or_a_missing_or_swapped_pack_are_refused(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            write_tree(root / "old", SAMPLE)
            write_tree(root / "new", SAMPLE | {"Data/Item/sword.bmd": b"SWORD" * 50})
            for release in ("old", "new"):
                mod.pack(root / release, root / release / "out")
            out = root / "new" / "out"
            good = {name: (out / name).read_bytes() for name in mod.PACKS}
            for name, data in (
                ("hnmo-character.pak", (root / "old" / "out" / "hnmo-character.pak").read_bytes()),
                ("hnmo-map.pak", good["hnmo-sound.pak"]),
                ("hnmo.pak", good["hnmo.pak"] + b"\0"),
            ):
                (out / name).write_bytes(data)
                with self.assertRaises(ValueError, msg=name):
                    mod.verify_packs(out)
                (out / name).write_bytes(good[name])
            mod.verify_packs(out)
            (out / "hnmo-sound.pak").unlink()
            with self.assertRaises(OSError):
                mod.verify_packs(out)

    def test_the_sound_converter_writes_the_same_bytes_every_time(self) -> None:
        """Without the bit-exact flags every OGG file has a random stream number, so the sound pack changes every build."""
        for name in ("package-client.ps1", "package-client-macos.sh"):
            script = MODULE_PATH.with_name(name).read_text(encoding="utf-8-sig")
            lines = [line for line in script.splitlines() if "-c:a libvorbis" in line]
            self.assertTrue(lines, name)
            for line in lines:
                self.assertIn(BIT_EXACT, line, name)

        ffmpeg = shutil.which("ffmpeg")
        if ffmpeg is None:
            self.skipTest("ffmpeg is not installed")
        with tempfile.TemporaryDirectory() as tmp:
            wav = Path(tmp) / "a.wav"
            with wave.open(str(wav), "wb") as out:
                out.setnchannels(1)
                out.setsampwidth(2)
                out.setframerate(22050)
                out.writeframes(bytes(i * 7 % 251 for i in range(44100)))
            results = []
            for index in range(2):
                ogg = Path(tmp) / f"{index}.ogg"
                subprocess.run(
                    [ffmpeg, "-nostdin", "-v", "error", "-y", "-i", str(wav), *BIT_EXACT.split(), "-c:a", "libvorbis", str(ogg)],
                    check=True,
                )
                results.append(ogg.read_bytes())
            self.assertEqual(results[0], results[1])

    def test_pack_and_verify_with_s9_overlay_and_tamper_rejection(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            (root / "Data" / "Item").mkdir(parents=True)
            (root / "Data_S9" / "Item").mkdir(parents=True)
            (root / "shaders").mkdir(parents=True)

            (root / "Data" / "Item" / "sword.bmd").write_bytes(b"s6-sword-data" * 10)
            (root / "Data_S9" / "Item" / "sword.bmd").write_bytes(b"s9-sword-data" * 10)
            shared_payload = b"shared-mesh-payload-" * 32
            (root / "Data" / "Item" / "IngameShop").mkdir(parents=True)
            (root / "Data_S9" / "Item" / "Wing").mkdir(parents=True)
            (root / "Data" / "Item" / "IngameShop" / "wing.bmd").write_bytes(shared_payload)
            (root / "Data_S9" / "Item" / "Wing" / "wing.bmd").write_bytes(shared_payload)
            (root / "Data_S9" / "Item" / "Wing" / "wing-again.bmd").write_bytes(shared_payload)
            # Unneeded editor/backup files must never enter a pack.
            (root / "Data_S9" / "Object7").mkdir(parents=True)
            (root / "Data_S9" / "Object7" / "au_02.psd").write_bytes(b"8BPS-junk")
            (root / "Data_S9" / "World7").mkdir(parents=True)
            (root / "Data_S9" / "World7" / "EncTerrain7.attbak").write_bytes(b"attbak-junk")
            (root / "Data" / "Item" / "tmp.bak").write_bytes(b"bak-junk")
            (root / "shaders" / "basic.vert").write_bytes(b"void main() {}")
            (root / "fonts").mkdir(parents=True)
            (root / "fonts" / "DejaVuSans.ttf").write_bytes(b"TTF-DATA" * 8)
            (root / "fonts" / "NotoSansJP-Regular.otf").write_bytes(b"OTF-DATA" * 8)
            # Font licence/notice files must stay out of the packs (they ship under licenses/).
            (root / "fonts" / "DejaVuSans-LICENSE").write_bytes(b"license-text")
            (root / "fonts" / "Cousine-LICENSE.txt").write_bytes(b"license-text")
            (root / "fonts" / "MuMapName-NOTICE").write_bytes(b"notice-text")
            (root / "fonts" / "OFL.txt").write_bytes(b"ofl-text")

            data_dir = root / "Data"
            res = mod.pack(root, data_dir)
            self.assertEqual(sum(line["entryCount"] for line in res["packs"]), 8)
            self.assertLess((data_dir / mod.MANIFEST_NAME).stat().st_size, 2048)
            mod.verify_packs(data_dir)
            # Packing again into the same folder does not pack the packs.
            self.assertEqual(mod.pack(root, data_dir), res)

            # Identical bytes at two paths of one pack are stored once.
            offsets = read_entries(data_dir, res)
            self.assertEqual(
                offsets[(1, "data/item/wing/wing.bmd")],
                offsets[(1, "data/item/wing/wing-again.bmd")],
            )
            self.assertIn((0, "fonts/dejavusans.ttf"), offsets)
            self.assertIn((0, "fonts/notosansjp-regular.otf"), offsets)
            self.assertFalse(any(p.endswith((".psd", ".attbak", ".bak")) for _, p in offsets))
            self.assertFalse(any("license" in p or "notice" in p or p.endswith("ofl.txt") for _, p in offsets))

            # Negative control: one changed byte inside a pack fails.
            pak = data_dir / "hnmo-character.pak"
            data = bytearray(pak.read_bytes())
            data[30] ^= 0xFF
            pak.write_bytes(data)
            with self.assertRaises(ValueError):
                mod.verify_packs(data_dir)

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

            res = mod.pack(root, root / "Data")
            mod.verify_packs(root / "Data")
            entries = read_entries(root / "Data", res)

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

            data_dir = root / "Data"
            with self.assertRaises(ValueError):
                mod.pack(root, data_dir, require_s9_interface=True)

            mod.pack(root, data_dir, require_s9_interface=False)
            with self.assertRaises(ValueError):
                mod.verify_packs(data_dir, require_s9_interface=True)

            (root / "Data_S9" / "Interface" / "GFx" / "MainFrame.ozg").write_bytes(b"ozg-bytes")
            mod.pack(root, data_dir, require_s9_interface=True)
            mod.verify_packs(data_dir, require_s9_interface=True)

    def test_loose_files_stay_out_of_the_packs(self) -> None:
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

    def test_the_integrity_list_requires_every_pack(self) -> None:
        signing = SourceFileLoader("package_signing", str(MODULE_PATH.parents[1] / "package-signing.py")).load_module()
        self.assertEqual(
            signing.CLIENT_PAK_FILES,
            (*(f"Data/{name}" for name in mod.PACKS), f"Data/{mod.MANIFEST_NAME}", f"Data/{mod.MANIFEST_NAME}.sig"),
        )

    def test_the_delivered_package_has_its_data_in_the_packs_only(self) -> None:
        """Both package scripts pack always: no switch goes back to loose files, and what was packed is deleted."""
        for name in ("package-client.ps1", "package-client-macos.sh"):
            script = MODULE_PATH.with_name(name).read_text(encoding="utf-8-sig")
            self.assertRegex(script, r"pack-client-data\.py", name)
            self.assertIn("--require-s9-interface", script, name)
        windows = MODULE_PATH.with_name("package-client.ps1").read_text(encoding="utf-8-sig")
        self.assertIn("foreach ($d in @('Data_S9', 'shaders', 'fonts'))", windows)


if __name__ == "__main__":
    unittest.main()
