#!/usr/bin/env python3
"""C3 packer: packs Data/, Data_S9/, shaders/, and fonts/ into a single Data/hnmo.pak with S9 overlay + SHA-256 index."""
from __future__ import annotations

import argparse
import hashlib
import json
import struct
import zlib
from pathlib import Path

MAGIC = b"HNMOPAK1"
VERSION = 1
FLAG_COMPRESSED = 1
S9_REQUIRED_ENTRY = (1, "data/interface/gfx/mainframe.ozg")
EXCLUDED_FILENAMES = frozenset({"thumbs.db", "desktop.ini", "descript.ion", ".ds_store"})
EXCLUDED_EXTENSIONS = (".psd", ".attbak", ".bak", ".tmp", ".xcf", ".pdn", ".orig")

# What stays beside hnmo.pak as a loose file, with the reason; paths below the client folder, a folder ends in "/".
# Every other loose file below Data, Data_S9, shaders and fonts is a leftover of an older installation, and the game
# does not read it (IsHiddenByPak in client/src/source/Data/SeasonData/SeasonDataRoot.cpp, which has the same list).
LOOSE_FILES = {
    "data/hnmo.pak": "the pak itself",
    "data/hnmo.pak.manifest.json": "the signed description of the pak, read before the pak is trusted",
    "data/hnmo.pak.manifest.json.sig": "the signature of that description",
    "data/hnmo.client.integrity.json": "the signed list of the installed files with the hash of the pak; made after it",
    "data/hnmo.client.integrity.json.sig": "the signature of that list",
    "data/macro.txt": "written by the game at run time (the player's chat macros)",
    "data/texturepacks/": "folders the player adds; the game lists them on disk",
    "data/ingameshopscript/": "the shipped scripts are in the pak; the game downloads newer versions here at run time",
    "data/ingameshopbanner/": "the shipped banners are in the pak; the game downloads newer versions here at run time",
}
# Of LOOSE_FILES, the folders whose shipped files go into the pak all the same.
PACKED_AND_LOOSE = ("data/ingameshopscript/", "data/ingameshopbanner/")

# Header: magic(8s), version(I), entry_count(I), index_offset(Q)
HEADER_STRUCT = struct.Struct("<8sIIQ")
# Index entry fixed prefix: layer(B), flags(B), path_len(H), offset(Q), comp_size(Q), raw_size(Q), sha256(32s)
ENTRY_STRUCT = struct.Struct("<BBHQQQ32s")


def is_excluded_editor_file(rel: str) -> bool:
    lower = rel.replace("\\", "/").lower()
    name = lower.rsplit("/", 1)[-1]
    return name in EXCLUDED_FILENAMES or name.endswith(EXCLUDED_EXTENSIONS)


def stays_loose(rel: str) -> bool:
    """True when the file (its path below the client folder) is delivered or kept as a loose file, not in the pak."""
    lower = rel.replace("\\", "/").lower()
    # Season 9's folder has no loose files: what the game writes, it writes below Data.
    if lower.startswith("data_s9/"):
        return lower == "data_s9/macro.txt"
    return any(
        lower.startswith(loose) if loose.endswith("/") else lower == loose
        for loose in LOOSE_FILES
        if loose not in PACKED_AND_LOOSE
    )


def is_font_license_file(rel: str) -> bool:
    lower = rel.replace("\\", "/").lower()
    name = lower.rsplit("/", 1)[-1]
    return (
        name == "ofl.txt"
        or name.startswith(("license", "notice"))
        or name.endswith(("-license", "-license.txt", "-notice", "-notice.txt"))
    )


def collect_entries(client_dir: Path) -> list[tuple[int, str, Path]]:
    entries: list[tuple[int, str, Path]] = []
    for folder_name, layer, prefix in (
        ("Data", 0, "data"),
        ("shaders", 0, "shaders"),
        ("fonts", 0, "fonts"),
        ("Data_S9", 1, "data"),
    ):
        root = client_dir / folder_name
        if not root.is_dir():
            continue
        for file_path in sorted(root.rglob("*")):
            if not file_path.is_file():
                continue
            rel = file_path.relative_to(root).as_posix().lower()
            if stays_loose(f"{folder_name}/{rel}"):
                continue
            if is_excluded_editor_file(rel):
                continue
            if folder_name == "fonts" and is_font_license_file(rel):
                continue
            entries.append((layer, f"{prefix}/{rel}", file_path))
    entries.sort(key=lambda item: (item[0], item[1]))
    return entries


def pack(client_dir: Path, out_pak: Path, out_manifest: Path, *, require_s9_interface: bool = False) -> dict:
    entries = collect_entries(client_dir)
    if require_s9_interface and not any((layer, norm_path) == S9_REQUIRED_ENTRY for layer, norm_path, _ in entries):
        raise ValueError("Missing required Season 9 interface asset in hnmo.pak: data/interface/gfx/mainframe.ozg")
    out_pak.parent.mkdir(parents=True, exist_ok=True)

    index_records: list[tuple[int, int, bytes, int, int, int, bytes]] = []
    seen_blobs: dict[bytes, tuple[int, int, int, int]] = {}

    with open(out_pak, "wb") as f:
        f.write(b"\x00" * HEADER_STRUCT.size)
        for layer, norm_path, src in entries:
            raw = src.read_bytes()
            raw_sha = hashlib.sha256(raw).digest()
            cached = seen_blobs.get(raw_sha)
            if cached is not None:
                offset, comp_size, raw_size, flags = cached
            else:
                comp = zlib.compress(raw, level=6)
                if len(comp) < len(raw):
                    payload = comp
                    flags = FLAG_COMPRESSED
                else:
                    payload = raw
                    flags = 0
                offset = f.tell()
                f.write(payload)
                comp_size = len(payload)
                raw_size = len(raw)
                seen_blobs[raw_sha] = (offset, comp_size, raw_size, flags)
            path_bytes = norm_path.encode("utf-8")
            index_records.append((layer, flags, path_bytes, offset, comp_size, raw_size, raw_sha))

        index_offset = f.tell()
        index_buf = bytearray()
        for layer, flags, path_bytes, offset, comp_size, raw_size, raw_sha in index_records:
            index_buf.extend(ENTRY_STRUCT.pack(layer, flags, len(path_bytes), offset, comp_size, raw_size, raw_sha))
            index_buf.extend(path_bytes)
        f.write(index_buf)
        index_sha = hashlib.sha256(index_buf).hexdigest()

        f.seek(0)
        f.write(HEADER_STRUCT.pack(MAGIC, VERSION, len(index_records), index_offset))

    manifest = {
        "schemaVersion": 1,
        "format": "HNMOPAK1",
        "entryCount": len(index_records),
        "indexOffset": index_offset,
        "indexSha256": index_sha,
        "pakSize": out_pak.stat().st_size,
    }
    out_manifest.write_text(json.dumps(manifest, separators=(",", ":"), sort_keys=True), encoding="utf-8")
    return manifest


def verify_pak(pak_path: Path, manifest_path: Path, *, require_s9_interface: bool = False) -> None:
    manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
    if manifest.get("format") != "HNMOPAK1" or manifest.get("schemaVersion") != 1:
        raise ValueError("Invalid hnmo.pak manifest format.")
    pak_size = pak_path.stat().st_size
    if pak_size != manifest["pakSize"]:
        raise ValueError("hnmo.pak size does not match manifest.")
    with open(pak_path, "rb") as f:
        header = f.read(HEADER_STRUCT.size)
        if len(header) != HEADER_STRUCT.size:
            raise ValueError("Truncated hnmo.pak header.")
        magic, version, count, index_offset = HEADER_STRUCT.unpack(header)
        if magic != MAGIC or version != VERSION:
            raise ValueError("Invalid hnmo.pak header.")
        if count != manifest["entryCount"] or index_offset != manifest["indexOffset"]:
            raise ValueError("hnmo.pak header does not match manifest.")
        if index_offset < HEADER_STRUCT.size or index_offset > pak_size:
            raise ValueError("Invalid hnmo.pak index offset.")
        f.seek(index_offset)
        index_bytes = f.read()
        if hashlib.sha256(index_bytes).hexdigest() != manifest["indexSha256"]:
            raise ValueError("hnmo.pak index hash mismatch.")

        pos = 0
        seen_s9_required = False
        for _ in range(count):
            if pos + ENTRY_STRUCT.size > len(index_bytes):
                raise ValueError("Truncated hnmo.pak index record.")
            _layer, flags, path_len, offset, comp_size, raw_size, raw_sha = ENTRY_STRUCT.unpack_from(index_bytes, pos)
            pos += ENTRY_STRUCT.size
            if pos + path_len > len(index_bytes):
                raise ValueError("Truncated hnmo.pak index path.")
            entry_path = index_bytes[pos : pos + path_len].decode("utf-8", errors="replace")
            pos += path_len
            if (_layer, entry_path) == S9_REQUIRED_ENTRY:
                seen_s9_required = True
            f.seek(offset)
            payload = f.read(comp_size)
            if len(payload) != comp_size:
                raise ValueError(f"Truncated entry payload: {entry_path}")
            try:
                raw = zlib.decompress(payload) if (flags & FLAG_COMPRESSED) else payload
            except zlib.error as exc:
                raise ValueError(f"Entry corrupt: {entry_path}") from exc
            if len(raw) != raw_size or hashlib.sha256(raw).digest() != raw_sha:
                raise ValueError(f"Entry hash mismatch: {entry_path}")
        if pos != len(index_bytes):
            raise ValueError("Trailing bytes in hnmo.pak index.")
        if require_s9_interface and not seen_s9_required:
            raise ValueError("Missing required Season 9 interface asset in hnmo.pak: data/interface/gfx/mainframe.ozg")


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    sub = parser.add_subparsers(dest="cmd", required=True)

    p_pack = sub.add_parser("pack")
    p_pack.add_argument("--client-dir", type=Path, required=True)
    p_pack.add_argument("--out-pak", type=Path, required=True)
    p_pack.add_argument("--out-manifest", type=Path, required=True)
    p_pack.add_argument("--require-s9-interface", action="store_true")

    p_ver = sub.add_parser("verify")
    p_ver.add_argument("--pak", type=Path, required=True)
    p_ver.add_argument("--manifest", type=Path, required=True)
    p_ver.add_argument("--require-s9-interface", action="store_true")

    args = parser.parse_args(argv)
    if args.cmd == "pack":
        m = pack(args.client_dir, args.out_pak, args.out_manifest, require_s9_interface=args.require_s9_interface)
        print(f"Packed {m['entryCount']} entries into {args.out_pak} ({m['pakSize']} bytes).")
        return 0
    verify_pak(args.pak, args.manifest, require_s9_interface=args.require_s9_interface)
    print(f"Verified {args.pak} successfully.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
