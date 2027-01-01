#!/usr/bin/env python3
"""Tests of check-s9-leak.py on tiny synthetic folders, zips, nested zips and HPK1 packs built in a temp dir.

No game art is used: every fixture is a few made-up bytes.

    python3 client/web/tools/hnmo/test_check_s9_leak.py
"""

from __future__ import annotations

import hashlib
import importlib.util
import io
import struct
import sys
import tempfile
import unittest
import zipfile
from contextlib import redirect_stderr, redirect_stdout
from pathlib import Path

HERE = Path(__file__).resolve().parent
_spec = importlib.util.spec_from_file_location("check_s9_leak", HERE / "check-s9-leak.py")
guard = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(guard)

LEAK = "Interface/S9Only/mainframe_i1.ozd"
CLEAN = ["World1/EncTerrain1.ozj", "Interface/RmlUi/themes/modern/base.rcss", "Monster/Monster01.bmd"]


def hpk_bytes(paths: list[str], magic: bytes = b"HPK1", version: int = 1) -> bytes:
    """An HPK1 pack laid out like client/web/bridge/DataPack.cs WriteSinglePack."""
    payloads = [f"payload of {p}".encode() for p in paths]
    index_size = sum(2 + len(p.lower().encode()) + 2 + len(p.encode()) + 17 for p in paths)
    offset = 48 + index_size
    index = bytearray()
    for path, payload in zip(paths, payloads):
        lower, orig = path.lower().encode(), path.encode()
        index += struct.pack("<H", len(lower)) + lower + struct.pack("<H", len(orig)) + orig
        index += struct.pack("<qqB", offset, len(payload), 0)
        offset += len(payload)
    body = bytes(index) + b"".join(payloads)
    header = magic + struct.pack("<III", version, len(paths), 0) + hashlib.sha256(body).digest()
    return header + body


def hpk2_bytes(
    paths: list[str],
    magic: bytes = b"HPK2",
    version: int = 2,
    external_indices: set[int] | None = None,
    comp_method: int = 1,
    blob_flags_override: int | None = None,
) -> bytes:
    """A synthetic HPK2 pack with blob table + entry index matching DataPack.cs."""
    external = external_indices or set()
    blobs_raw = [f"payload of {p}".encode() for p in paths]
    blob_table_size = 60 * len(paths)
    index_size = sum(2 + len(p.lower().encode()) + 2 + len(p.encode()) + 5 for p in paths)
    payload_start = 48 + blob_table_size + index_size

    blob_table = bytearray()
    payload_buf = bytearray()
    offset = payload_start
    for i, raw in enumerate(blobs_raw):
        sha = hashlib.sha256(raw).digest()
        is_ext = i in external
        flags = blob_flags_override if blob_flags_override is not None else (1 if is_ext else 0)
        blob_comp = 0 if (is_ext and comp_method == 0) else comp_method
        stored = b"" if is_ext else (raw if blob_comp == 0 else (b"\x28\xb5\x2f\xfd" + raw))  # synthetic non-empty payload for index validation
        blob_offset = -1 if is_ext else offset
        blob_table += struct.pack("<32sqqqBBH", sha, blob_offset, len(stored), len(raw), blob_comp, flags, 0)
        if not is_ext:
            payload_buf += stored
            offset += len(stored)

    index = bytearray()
    for i, path in enumerate(paths):
        lower, orig = path.lower().encode(), path.encode()
        index += struct.pack("<H", len(lower)) + lower + struct.pack("<H", len(orig)) + orig
        index += struct.pack("<IB", i, 0)

    body = bytes(blob_table) + bytes(index) + bytes(payload_buf)
    header = magic + struct.pack("<III", version, len(paths), len(paths)) + hashlib.sha256(body).digest()
    return header + body


def hpk_bytes_with_payloads(entries: list[tuple[str, bytes]], magic: bytes = b"HPK1", version: int = 1) -> bytes:
    """An HPK1 pack with explicit payloads per entry."""
    index_size = sum(2 + len(p.lower().encode()) + 2 + len(p.encode()) + 17 for p, _ in entries)
    offset = 48 + index_size
    index = bytearray()
    payloads = []
    for path, payload in entries:
        lower, orig = path.lower().encode(), path.encode()
        index += struct.pack("<H", len(lower)) + lower + struct.pack("<H", len(orig)) + orig
        index += struct.pack("<qqB", offset, len(payload), 0)
        offset += len(payload)
        payloads.append(payload)
    body = bytes(index) + b"".join(payloads)
    header = magic + struct.pack("<III", version, len(entries), 0) + hashlib.sha256(body).digest()
    return header + body


def hpk2_bytes_with_payloads(entries: list[tuple[str, bytes]], comp_method: int = 0) -> bytes:
    """An HPK2 pack with explicit uncompressed payloads and matching blob SHA-256."""
    blob_table_size = 60 * len(entries)
    index_size = sum(2 + len(p.lower().encode()) + 2 + len(p.encode()) + 5 for p, _ in entries)
    payload_start = 48 + blob_table_size + index_size
    blob_table = bytearray()
    payload_buf = bytearray()
    offset = payload_start
    for raw_path, raw in entries:
        sha = hashlib.sha256(raw).digest()
        stored = raw if comp_method == 0 else (b"\x28\xb5\x2f\xfd" + raw)
        blob_table += struct.pack("<32sqqqBBH", sha, offset, len(stored), len(raw), comp_method, 0, 0)
        payload_buf += stored
        offset += len(stored)
    index = bytearray()
    for i, (path, _) in enumerate(entries):
        lower, orig = path.lower().encode(), path.encode()
        index += struct.pack("<H", len(lower)) + lower + struct.pack("<H", len(orig)) + orig
        index += struct.pack("<IB", i, 0)
    body = bytes(blob_table) + bytes(index) + bytes(payload_buf)
    header = b"HPK2" + struct.pack("<III", 2, len(entries), len(entries)) + hashlib.sha256(body).digest()
    return header + body


def zip_bytes(entries: dict[str, bytes]) -> bytes:
    buf = io.BytesIO()
    with zipfile.ZipFile(buf, "w", zipfile.ZIP_DEFLATED) as zf:
        for name, data in entries.items():
            zf.writestr(name, data)
    return buf.getvalue()


class GuardTests(unittest.TestCase):
    def setUp(self):
        self._tmp = tempfile.TemporaryDirectory()
        self.root = Path(self._tmp.name)

    def tearDown(self):
        self._tmp.cleanup()

    def write(self, rel: str, data: bytes = b"x") -> Path:
        path = self.root / rel
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_bytes(data)
        return path

    def run_guard(self, *targets: Path, extra_args: tuple[str, ...] = ()) -> int:
        with redirect_stdout(io.StringIO()), redirect_stderr(io.StringIO()):
            return guard.main(["check-s9-leak.py", *extra_args, *map(str, targets)])

    def clean_package(self) -> Path:
        pkg = self.root / "HNMO"
        for rel in ("Data/packs/world1.hpk", "Data/packs/interface.hpk"):
            p = pkg / rel
            p.parent.mkdir(parents=True, exist_ok=True)
        (pkg / "Data/packs/world1.hpk").write_bytes(hpk_bytes(CLEAN[:1]))
        (pkg / "Data/packs/interface.hpk").write_bytes(
            hpk_bytes(["Interface/RmlUi/themes/s9/theme.ini", "Interface/RmlUi/themes/s9/tokens.ini", CLEAN[1]]))
        (pkg / "web/wwwroot/index.html").parent.mkdir(parents=True)
        (pkg / "web/wwwroot/index.html").write_text("<html></html>")
        (pkg / "server/wwwroot/items.zip").parent.mkdir(parents=True)
        (pkg / "server/wwwroot/items.zip").write_bytes(zip_bytes({"1.png": b"png"}))
        return pkg

    # --- rules ---------------------------------------------------------------------------------------------
    def test_rules(self):
        self.assertTrue(guard.is_forbidden_relpath("Data/Interface/x.OZD"))
        self.assertTrue(guard.is_forbidden_relpath("a/b.gfx"))
        # Season 9 files belong in Data/packs/s9 (or Data/s9 for custom loose files): never a leak there.
        self.assertFalse(guard.is_forbidden_relpath("Data/packs/s9/world92.hpk"))
        self.assertFalse(guard.is_forbidden_relpath("HNMO/Data/packs/s9/Interface/GFx/MainFrame.gfx"))
        self.assertFalse(guard.is_forbidden_relpath("HNMO/data/s9/Interface/x.OZD"))
        # Forbidden segments (s9_cache/, derived themes/s9/ assets) are still forbidden inside Data/packs/s9 and Data/s9.
        self.assertTrue(guard.is_forbidden_relpath("HNMO/data/s9/Interface/RmlUi/themes/s9/mainframe.png"))
        self.assertTrue(guard.is_forbidden_relpath("HNMO/data/packs/s9/s9_cache/abc/x.png"))
        self.assertTrue(guard.is_forbidden_relpath("HNMO/data/s9/s9_cache/abc/manifest.json"))
        self.assertFalse(guard.is_forbidden_relpath("HNMO/data/s9/Interface/RmlUi/themes/s9/theme.ini"))
        # Legacy Data_S9 and look-alike folder names are not exempted.
        self.assertTrue(guard.is_forbidden_relpath("Data_S9/Interface/x.OZD"))
        self.assertTrue(guard.is_forbidden_relpath("HNMO/data_s9/Interface/RmlUi/themes/s9/mainframe.png"))
        self.assertTrue(guard.is_forbidden_relpath("Data/packs/s9x/a.ozd"))
        self.assertTrue(guard.is_forbidden_relpath("Data/s9x/a.ozd"))
        self.assertTrue(guard.is_forbidden_relpath("Data/Data_S9x/a.ozd"))
        self.assertTrue(guard.is_forbidden_relpath("HNMO/save/s9_cache/abc/manifest.json"))
        self.assertTrue(guard.is_forbidden_relpath("s9_cache/abc/x.png"))
        self.assertTrue(guard.is_forbidden_relpath("Data/Interface/RmlUi/themes/s9/mainframe.png"))
        # .hpk entries are relative to Data: the theme rule must still match there.
        self.assertTrue(guard.is_forbidden_relpath("interface/rmlui/themes/s9/layout.json"))
        # The repo-authored s9 theme sources are not leaks.
        self.assertFalse(guard.is_forbidden_relpath("Data/Interface/RmlUi/themes/s9/theme.ini"))
        self.assertFalse(guard.is_forbidden_relpath("interface/rmlui/themes/s9/tokens.ini"))
        self.assertFalse(guard.is_forbidden_relpath("Data/Interface/RmlUi/themes/s9/main_hud.rcss"))
        for rel in CLEAN:
            self.assertFalse(guard.is_forbidden_relpath(rel), rel)
        self.assertFalse(guard.is_forbidden_relpath("Data/my_s9_cache_notes/x.txt"))

    # --- folders -------------------------------------------------------------------------------------------
    def test_clean_package_passes(self):
        self.assertEqual(self.run_guard(self.clean_package()), 0)

    def test_folder_with_leak_fails(self):
        pkg = self.clean_package()
        self.write(f"HNMO/Data/{LEAK}")
        self.assertEqual(self.run_guard(pkg), 1)

    def test_app_bundle_folder_is_walked(self):
        self.write("HNMO.app/Contents/Resources/HNMO/Data/Interface/a.dds")
        self.assertEqual(self.run_guard(self.root / "HNMO.app"), 1)

    def test_season9_data_folder_passes(self):
        pkg = self.clean_package()
        (pkg / "Data/packs/s9/interface.hpk").parent.mkdir(parents=True, exist_ok=True)
        (pkg / "Data/packs/s9/interface.hpk").write_bytes(hpk2_bytes([LEAK, "Interface/GFx/MainFrame.gfx"]))
        self.write(f"HNMO/Data/s9/{LEAK}")
        self.assertEqual(self.run_guard(pkg), 0)
        zipped = self.write(
            "HNMO.zip",
            zip_bytes({
                "HNMO/Data/packs/s9/interface.hpk": hpk2_bytes([LEAK, "Interface/GFx/MainFrame.gfx"]),
                f"HNMO/Data/s9/{LEAK}": b"x",
                f"HNMO/Data/{CLEAN[0]}": b"x",
            }),
        )
        self.assertEqual(self.run_guard(zipped), 0)
        # The Data/packs, Data/packs/s9, Data/s9 folders and direct single-.hpk inside Data/packs/s9 pass too.
        self.assertEqual(self.run_guard(pkg / "Data/packs"), 0)
        self.assertEqual(self.run_guard(pkg / "Data/packs/s9"), 0)
        self.assertEqual(self.run_guard(pkg / "Data/s9"), 0)
        self.assertEqual(self.run_guard(pkg / "Data/packs/s9/interface.hpk"), 0)
        # Forbidden segments (s9_cache/, derived themes/s9/) must still fail inside Data/packs/s9 and Data/s9 (loose, zip, HPK1/HPK2, direct .hpk).
        for bad_entry in ("s9_cache/abc/x.png", "Interface/RmlUi/themes/s9/mainframe.png"):
            with self.subTest(bad_entry=bad_entry):
                (pkg / "Data/packs/s9/bad.hpk").write_bytes(hpk2_bytes([bad_entry]))
                self.assertEqual(self.run_guard(pkg / "Data/packs/s9/bad.hpk"), 1)
                self.assertEqual(self.run_guard(pkg / "Data/packs/s9"), 1)
                (pkg / "Data/packs/s9/bad.hpk").write_bytes(hpk_bytes([bad_entry]))
                self.assertEqual(self.run_guard(pkg / "Data/packs/s9/bad.hpk"), 1)
                (pkg / "Data/packs/s9/bad.hpk").unlink()
                bad_zip = self.write("bad-s9-seg.zip", zip_bytes({"HNMO/Data/packs/s9/interface.hpk": hpk2_bytes([bad_entry])}))
                self.assertEqual(self.run_guard(bad_zip), 1)
                loose_bad = self.write(f"HNMO/Data/s9/{bad_entry}")
                self.assertEqual(self.run_guard(pkg / "Data/s9"), 1)
                loose_bad.unlink()
        # Legacy Data_S9 and S9-only assets in base Data/packs/ are still rejected as leaks.
        legacy_zip = self.write("legacy.zip", zip_bytes({f"HNMO/Data_S9/{LEAK}": b"x"}))
        self.assertEqual(self.run_guard(legacy_zip), 1)
        (pkg / "Data/packs/leak.hpk").write_bytes(hpk2_bytes(CLEAN + [LEAK]))
        self.assertEqual(self.run_guard(pkg), 1)
        self.assertEqual(self.run_guard(pkg / "Data/packs"), 1)
        (pkg / "Data/packs/leak.hpk").unlink()
        self.write(f"HNMO/Data/{LEAK}")
        self.assertEqual(self.run_guard(pkg), 1)
        self.assertEqual(self.run_guard(pkg / "Data"), 1)

    # --- zips ----------------------------------------------------------------------------------------------
    def test_zip_with_and_without_leak(self):
        clean = self.write("clean.zip", zip_bytes({f"HNMO/Data/{p}": b"x" for p in CLEAN}))
        leaky = self.write("leaky.zip", zip_bytes({f"HNMO/Data/{LEAK}": b"x"}))
        self.assertEqual(self.run_guard(clean), 0)
        self.assertEqual(self.run_guard(leaky), 1)

    def test_nested_zip_leak_fails(self):
        inner = zip_bytes({f"HNMO/Data/{LEAK}": b"x"})
        app = zip_bytes({"HNMO.app/Contents/Resources/HNMO.zip": inner})
        outer = self.write("HNMO-macos.zip", zip_bytes({"README.txt": b"hi", "HNMO.app.zip": app}))
        self.assertEqual(self.run_guard(outer), 1)

    def test_hpk_inside_zip(self):
        clean = self.write("HNMO.zip", zip_bytes({"HNMO/Data/packs/world1.hpk": hpk_bytes(CLEAN)}))
        leaky = self.write("HNMO2.zip", zip_bytes({"HNMO/Data/packs/interface.hpk": hpk_bytes(CLEAN + [LEAK])}))
        self.assertEqual(self.run_guard(clean), 0)
        self.assertEqual(self.run_guard(leaky), 1)

    def test_whole_package_zipped_with_hpk_leak_fails(self):
        pkg = self.clean_package()
        (pkg / "Data/packs/world1.hpk").write_bytes(hpk_bytes(CLEAN + ["Interface/RmlUi/themes/s9/frame.png"]))
        archive = self.root / "HNMO.zip"
        with zipfile.ZipFile(archive, "w") as zf:
            for f in pkg.rglob("*"):
                if f.is_file():
                    zf.write(f, f.relative_to(self.root).as_posix())
        self.assertEqual(self.run_guard(archive), 1)

    # --- hpk -----------------------------------------------------------------------------------------------
    def test_hpk_in_folder(self):
        pkg = self.clean_package()
        self.assertEqual(self.run_guard(pkg), 0)
        (pkg / "Data/packs/world9.hpk").write_bytes(hpk_bytes(CLEAN + [LEAK]))
        self.assertEqual(self.run_guard(pkg), 1)
        self.assertEqual(self.run_guard(pkg / "Data/packs/world9.hpk"), 1)

    def test_hpk2_clean_and_leaky_and_external_cas(self):
        pkg = self.clean_package()
        (pkg / "Data/packs/world1.hpk").write_bytes(hpk2_bytes(CLEAN, external_indices={1}, comp_method=0))
        (pkg / "Data/packs/world2.hpk").write_bytes(hpk2_bytes(CLEAN, external_indices={1}, comp_method=1))
        (pkg / "Data/packs/cas.hpk").write_bytes(hpk2_bytes([], comp_method=0))
        self.assertEqual(self.run_guard(pkg), 0)
        zipped_clean = self.write("hpk2-clean.zip", zip_bytes({"HNMO/Data/packs/world1.hpk": hpk2_bytes(CLEAN)}))
        self.assertEqual(self.run_guard(zipped_clean), 0)
        (pkg / "Data/packs/world9.hpk").write_bytes(hpk2_bytes(CLEAN + [LEAK]))
        self.assertEqual(self.run_guard(pkg), 1)
        zipped_leaky = self.write("hpk2-leaky.zip", zip_bytes({"HNMO/Data/packs/world9.hpk": hpk2_bytes(CLEAN + [LEAK])}))
        self.assertEqual(self.run_guard(zipped_leaky), 1)

    def test_reject_editor_files_flag_catches_psd_and_attbak(self):
        pkg = self.clean_package()
        (pkg / "Data/packs/s9/world7.hpk").parent.mkdir(parents=True, exist_ok=True)
        (pkg / "Data/packs/s9/world7.hpk").write_bytes(hpk2_bytes(["World7/EncTerrain7.attbak"]))
        # Default S9-only check ignores Data/packs/s9 editor files; --reject-editor-files catches them.
        self.assertEqual(self.run_guard(pkg), 0)
        self.assertEqual(self.run_guard(pkg, extra_args=("--reject-editor-files",)), 1)
        (pkg / "Data/packs/s9/world7.hpk").write_bytes(hpk2_bytes(["World7/EncTerrain7.map"]))
        self.write("HNMO/Data/s9/Object7/au_02.psd")
        self.assertEqual(self.run_guard(pkg, extra_args=("--reject-editor-files",)), 1)

    # --- fail closed ---------------------------------------------------------------------------------------
    def test_corrupt_archives_are_errors(self):
        good = hpk_bytes(CLEAN)
        good2 = hpk2_bytes(CLEAN)
        cases = {
            "bad-magic.hpk": hpk_bytes(CLEAN, magic=b"HPKX"),
            "bad-version.hpk": hpk_bytes(CLEAN, version=2),
            "bad-hpk2-version.hpk": hpk2_bytes(CLEAN, version=9),
            "bad-hpk2-comp.hpk": hpk2_bytes(CLEAN, comp_method=99),
            "bad-hpk2-flags.hpk": hpk2_bytes(CLEAN, blob_flags_override=4),
            "truncated.hpk": good[:60],
            "truncated-hpk2.hpk": good2[:80],
            "empty.hpk": b"",
            "corrupt.zip": b"PK\x03\x04 not really a zip",
        }
        for name, data in cases.items():
            with self.subTest(name=name):
                self.assertEqual(self.run_guard(self.write(name, data)), 2)
        # The same corrupt pack inside an otherwise clean folder or zip fails the whole run.
        pkg = self.clean_package()
        (pkg / "Data/packs/broken.hpk").write_bytes(good[:60])
        self.assertEqual(self.run_guard(pkg), 2)
        self.assertEqual(self.run_guard(self.write("z.zip", zip_bytes({"Data/packs/x.hpk": b"HPK1"}))), 2)
        self.assertEqual(self.run_guard(self.write("n.zip", zip_bytes({"inner.zip": b"garbage"}))), 2)

    def test_hpk_entry_pointing_past_the_end_is_an_error(self):
        data = bytearray(hpk_bytes(CLEAN[:1]))
        # Entry 0's length field sits right after the two names and the offset.
        name_len = len(CLEAN[0].encode())
        length_at = 48 + 2 + name_len + 2 + name_len + 8
        data[length_at:length_at + 8] = struct.pack("<q", 10 ** 9)
        self.assertEqual(self.run_guard(self.write("past-end.hpk", bytes(data))), 2)

    def test_missing_and_unsupported_targets_are_errors(self):
        self.assertEqual(self.run_guard(self.root / "nope"), 2)
        self.assertEqual(self.run_guard(self.write("x.tar", b"x")), 2)
        self.assertEqual(guard.main(["check-s9-leak.py"]), 2)

    def test_leak_wins_over_error(self):
        pkg = self.clean_package()
        (pkg / "Data/packs/broken.hpk").write_bytes(b"junk")
        self.write(f"HNMO/Data/{LEAK}")
        self.assertEqual(self.run_guard(pkg), 1)

    def test_allowed_s9_theme_art_requires_exact_name_and_sha256(self):
        art_dir = HERE.parents[2] / "src/bin/Data/Interface/RmlUi/themes/s9/art"
        art_files = sorted(art_dir.glob("*.png"))
        self.assertEqual(len(art_files), 11)
        entries = [(f"Interface/RmlUi/themes/s9/art/{f.name}", f.read_bytes()) for f in art_files]

        # 1. All 11 exact files pass as folder, zip, HPK1, and HPK2 (both uncompressed and zstd blob SHA-256).
        pkg = self.clean_package()
        for rel, data in entries:
            self.write(f"HNMO/Data/{rel}", data)
        self.assertEqual(self.run_guard(pkg), 0)

        zip_entries = {f"HNMO/Data/{rel}": data for rel, data in entries}
        self.assertEqual(self.run_guard(self.write("s9-art.zip", zip_bytes(zip_entries))), 0)
        self.assertEqual(self.run_guard(self.write("s9-art-hpk1.hpk", hpk_bytes_with_payloads(entries))), 0)
        self.assertEqual(self.run_guard(self.write("s9-art-hpk2.hpk", hpk2_bytes_with_payloads(entries, comp_method=0))), 0)
        self.assertEqual(self.run_guard(self.write("s9-art-hpk2-zstd.hpk", hpk2_bytes_with_payloads(entries, comp_method=1))), 0)

        # 2. A single changed byte in an allowlisted name must fail in folder, zip, HPK1, and HPK2.
        rel0, data0 = entries[0]
        tampered = data0[:-1] + bytes([data0[-1] ^ 0x01])
        self.write(f"HNMO-bad/Data/{rel0}", tampered)
        self.assertEqual(self.run_guard(self.root / "HNMO-bad"), 1)
        self.assertEqual(self.run_guard(self.write("bad-byte.zip", zip_bytes({f"HNMO/Data/{rel0}": tampered}))), 1)
        self.assertEqual(self.run_guard(self.write("bad-byte-hpk1.hpk", hpk_bytes_with_payloads([(rel0, tampered)]))), 1)
        self.assertEqual(self.run_guard(self.write("bad-byte-hpk2.hpk", hpk2_bytes_with_payloads([(rel0, tampered)], comp_method=0))), 1)

        # 3. Unknown name in themes/s9/art/ and old mainframe.png must still fail.
        self.assertEqual(self.run_guard(self.write("unknown.zip", zip_bytes({"HNMO/Data/Interface/RmlUi/themes/s9/art/unknown_s9.png": data0}))), 1)
        self.assertEqual(self.run_guard(self.write("mainframe.zip", zip_bytes({"HNMO/Data/Interface/RmlUi/themes/s9/mainframe.png": data0}))), 1)
        self.assertEqual(self.run_guard(self.write("mainframe.hpk", hpk_bytes_with_payloads([("Interface/RmlUi/themes/s9/mainframe.png", data0)]))), 1)


if __name__ == "__main__":
    unittest.main()
