#!/usr/bin/env python3
"""C3 packer: packs Data/, Data_S9/, shaders/, and fonts/ into the packs Data/hnmo*.pak and one manifest for all.

An update downloads only the packs whose bytes changed, so the same input must always give the same bytes: no times, no
machine names, entries sorted by path."""
from __future__ import annotations

import argparse
import fnmatch
import hashlib
import json
import struct
import zlib
from pathlib import Path

MAGIC = b"HNMOPAK1"
VERSION = 1
FLAG_COMPRESSED = 1
S9_REQUIRED_ENTRY = (1, "data/interface/gfx/mainframe.ozg")
MANIFEST_NAME = "hnmo.pak.manifest.json"
MANIFEST_FORMAT = "HNMOPAK1"
MANIFEST_SCHEMA = 1
COMPRESSION_LEVEL = 6

# The packs, in the order of the manifest. An entry belongs to the pack of its index layer and its first folder below Data;
# what no line names (shaders, fonts, interface, texts, new folders) is in the first pack. The game refuses an entry in
# another pack (PackNames and PackOfEntry in client/src/source/Data/SeasonData/HnmoPak.cpp, the same rule).
# The first pack has the name of the one pack of 1.0.9 and older: an update replaces that file in its transaction (kept as
# a backup until the new installation is verified) instead of leaving 900 MB behind, and everything that knows an installed
# game by Data/hnmo.pak still does.
PACKS: dict[str, tuple[int, tuple[str, ...]]] = {
    "hnmo.pak": (0, ()),
    "hnmo-monster.pak": (0, ("monster", "npc")),
    "hnmo-character.pak": (0, ("item", "player")),
    "hnmo-map.pak": (0, ("object*", "world*")),
    "hnmo-sound.pak": (0, ("music", "sound")),
    "hnmo-season9.pak": (1, ("*",)),
}

EXCLUDED_FILENAMES = frozenset({"thumbs.db", "desktop.ini", "descript.ion", ".ds_store"})
EXCLUDED_EXTENSIONS = (".psd", ".attbak", ".bak", ".tmp", ".xcf", ".pdn", ".orig")

# What stays beside the packs as a loose file, with the reason; paths below the client folder, a folder ends in "/".
# Every other loose file below Data, Data_S9, shaders and fonts is a leftover of an older installation, and the game
# does not read it (IsHiddenByPak in client/src/source/Data/SeasonData/SeasonDataRoot.cpp, which has the same list).
LOOSE_FILES = {
    **{f"data/{name}": "a pack itself" for name in PACKS},
    "data/hnmo.pak.manifest.json": "the signed description of all packs, read before a pack is trusted",
    "data/hnmo.pak.manifest.json.sig": "the signature of that description",
    "data/hnmo.client.integrity.json": "the signed list of the installed files with the hashes of the packs; made after them",
    "data/hnmo.client.integrity.json.sig": "the signature of that list",
    "data/macro.txt": "written by the game at run time (the player's chat macros)",
    "data/texturepacks/": "folders the player adds; the game lists them on disk",
    "data/ingameshopscript/": "the shipped scripts are in a pack; the game downloads newer versions here at run time",
    "data/ingameshopbanner/": "the shipped banners are in a pack; the game downloads newer versions here at run time",
}
# Of LOOSE_FILES, the folders whose shipped files go into a pack all the same.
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
    """True when the file (its path below the client folder) is delivered or kept as a loose file, not in a pack."""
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


def pack_of_entry(layer: int, path: str) -> str:
    """The name of the pack for an index entry: its layer and its path, as in the index (lower case, "/")."""
    parts = path.split("/")
    folder = parts[1] if len(parts) > 2 and parts[0] == "data" else ""
    for name, (pack_layer, folders) in PACKS.items():
        if layer == pack_layer and any(fnmatch.fnmatchcase(folder, pattern) for pattern in folders):
            return name
    if layer != 0:
        raise ValueError(f"No pack for layer {layer}: {path}")
    return next(iter(PACKS))


def write_pack(entries: list[tuple[int, str, Path]], out_pak: Path) -> dict:
    """Writes one pack and returns its line in the manifest."""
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
                comp = zlib.compress(raw, level=COMPRESSION_LEVEL)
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
            index_records.append((layer, flags, norm_path.encode("utf-8"), offset, comp_size, raw_size, raw_sha))

        index_offset = f.tell()
        index_buf = bytearray()
        for layer, flags, path_bytes, offset, comp_size, raw_size, raw_sha in index_records:
            index_buf.extend(ENTRY_STRUCT.pack(layer, flags, len(path_bytes), offset, comp_size, raw_size, raw_sha))
            index_buf.extend(path_bytes)
        f.write(index_buf)

        f.seek(0)
        f.write(HEADER_STRUCT.pack(MAGIC, VERSION, len(index_records), index_offset))

    return {
        "name": out_pak.name,
        "size": out_pak.stat().st_size,
        "sha256": sha256_of_file(out_pak),
        "entryCount": len(index_records),
        "indexOffset": index_offset,
        "indexSha256": hashlib.sha256(index_buf).hexdigest(),
    }


def sha256_of_file(path: Path) -> str:
    digest = hashlib.sha256()
    with open(path, "rb") as f:
        while block := f.read(1 << 20):
            digest.update(block)
    return digest.hexdigest()


def pack(client_dir: Path, out_data_dir: Path, *, require_s9_interface: bool = False) -> dict:
    entries = collect_entries(client_dir)
    if require_s9_interface and not any((layer, norm_path) == S9_REQUIRED_ENTRY for layer, norm_path, _ in entries):
        raise ValueError("Missing required Season 9 interface asset: data/interface/gfx/mainframe.ozg")
    groups: dict[str, list[tuple[int, str, Path]]] = {name: [] for name in PACKS}
    for entry in entries:
        groups[pack_of_entry(entry[0], entry[1])].append(entry)

    out_data_dir.mkdir(parents=True, exist_ok=True)
    packs = [write_pack(group, out_data_dir / name) for name, group in groups.items()]
    # The game and the launchers read "packs". The other fields describe the first pack in the words of 1.0.9, whose
    # launchers carry out the first update to these packs: they check hnmo.pak with them.
    manifest = {
        "schemaVersion": MANIFEST_SCHEMA,
        "format": MANIFEST_FORMAT,
        **first_pack_fields(packs[0]),
        "packs": packs,
    }
    # Avoid Path.write_text(newline=...), which requires Python 3.10+; macOS ships Python 3.9.6.
    with (out_data_dir / MANIFEST_NAME).open("w", encoding="utf-8", newline="\n") as fh:
        fh.write(json.dumps(manifest, separators=(",", ":"), sort_keys=True))
    return manifest


def first_pack_fields(line: dict) -> dict:
    return {
        "entryCount": line["entryCount"],
        "indexOffset": line["indexOffset"],
        "indexSha256": line["indexSha256"],
        "pakSize": line["size"],
    }


def verify_packs(data_dir: Path, *, require_s9_interface: bool = False) -> None:
    manifest = json.loads((data_dir / MANIFEST_NAME).read_text(encoding="utf-8"))
    if manifest.get("format") != MANIFEST_FORMAT or manifest.get("schemaVersion") != MANIFEST_SCHEMA:
        raise ValueError("Invalid pack manifest format.")
    if [line.get("name") for line in manifest.get("packs", [])] != list(PACKS):
        raise ValueError("The manifest does not name exactly the known packs.")
    if any(manifest.get(key) != value for key, value in first_pack_fields(manifest["packs"][0]).items()):
        raise ValueError("The manifest describes hnmo.pak in two ways.")
    keys: set[tuple[int, str]] = set()
    for line in manifest["packs"]:
        verify_pack(data_dir / line["name"], line, keys)
    if require_s9_interface and S9_REQUIRED_ENTRY not in keys:
        raise ValueError("Missing required Season 9 interface asset: data/interface/gfx/mainframe.ozg")


def verify_pack(pak_path: Path, line: dict, keys: set[tuple[int, str]]) -> None:
    """Checks one pack against its line in the manifest and adds its entries to keys."""
    name = pak_path.name
    pak_size = pak_path.stat().st_size
    if pak_size != line["size"]:
        raise ValueError(f"{name} size does not match manifest.")
    if sha256_of_file(pak_path) != line["sha256"]:
        raise ValueError(f"{name} hash does not match manifest.")
    with open(pak_path, "rb") as f:
        header = f.read(HEADER_STRUCT.size)
        if len(header) != HEADER_STRUCT.size:
            raise ValueError(f"Truncated {name} header.")
        magic, version, count, index_offset = HEADER_STRUCT.unpack(header)
        if magic != MAGIC or version != VERSION:
            raise ValueError(f"Invalid {name} header.")
        if count != line["entryCount"] or index_offset != line["indexOffset"]:
            raise ValueError(f"{name} header does not match manifest.")
        if index_offset < HEADER_STRUCT.size or index_offset > pak_size:
            raise ValueError(f"Invalid {name} index offset.")
        f.seek(index_offset)
        index_bytes = f.read()
        if hashlib.sha256(index_bytes).hexdigest() != line["indexSha256"]:
            raise ValueError(f"{name} index hash mismatch.")

        pos = 0
        for _ in range(count):
            if pos + ENTRY_STRUCT.size > len(index_bytes):
                raise ValueError(f"Truncated {name} index record.")
            layer, flags, path_len, offset, comp_size, raw_size, raw_sha = ENTRY_STRUCT.unpack_from(index_bytes, pos)
            pos += ENTRY_STRUCT.size
            if pos + path_len > len(index_bytes):
                raise ValueError(f"Truncated {name} index path.")
            entry_path = index_bytes[pos : pos + path_len].decode("utf-8", errors="replace")
            pos += path_len
            if pack_of_entry(layer, entry_path) != name:
                raise ValueError(f"Entry in the wrong pack {name}: {entry_path}")
            if (layer, entry_path) in keys:
                raise ValueError(f"Entry twice: {entry_path}")
            keys.add((layer, entry_path))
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
            raise ValueError(f"Trailing bytes in {name} index.")


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    sub = parser.add_subparsers(dest="cmd", required=True)

    p_pack = sub.add_parser("pack", help="write all packs and their manifest")
    p_pack.add_argument("--client-dir", type=Path, required=True)
    p_pack.add_argument("--out-data-dir", type=Path, required=True)
    p_pack.add_argument("--require-s9-interface", action="store_true")

    p_ver = sub.add_parser("verify", help="check all packs of a Data folder against their manifest")
    p_ver.add_argument("--data-dir", type=Path, required=True)
    p_ver.add_argument("--require-s9-interface", action="store_true")

    args = parser.parse_args(argv)
    if args.cmd == "pack":
        manifest = pack(args.client_dir, args.out_data_dir, require_s9_interface=args.require_s9_interface)
        for line in manifest["packs"]:
            print(f"{line['name']}: {line['entryCount']} entries, {line['size']} bytes, {line['sha256']}")
        # Another zlib gives other bytes for the same files, so that every player would download every pack again.
        print(f"Packed with zlib {zlib.ZLIB_RUNTIME_VERSION}.")
        return 0
    verify_packs(args.data_dir, require_s9_interface=args.require_s9_interface)
    print(f"Verified the packs in {args.data_dir} successfully.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
