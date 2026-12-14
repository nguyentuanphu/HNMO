#!/usr/bin/env python3
"""C3 packer: packs Data/, Data_S9/, and shaders/ into a single Data/hnmo.pak with S9 overlay + SHA-256 index."""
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

# Header: magic(8s), version(I), entry_count(I), index_offset(Q)
HEADER_STRUCT = struct.Struct("<8sIIQ")
# Index entry fixed prefix: layer(B), flags(B), path_len(H), offset(Q), comp_size(Q), raw_size(Q), sha256(32s)
ENTRY_STRUCT = struct.Struct("<BBHQQQ32s")


def collect_entries(client_dir: Path) -> list[tuple[int, str, Path]]:
    entries: list[tuple[int, str, Path]] = []
    for folder_name, layer, prefix in (("Data", 0, "data"), ("shaders", 0, "shaders"), ("Data_S9", 1, "data")):
        root = client_dir / folder_name
        if not root.is_dir():
            continue
        for file_path in sorted(root.rglob("*")):
            if not file_path.is_file():
                continue
            rel = file_path.relative_to(root).as_posix().lower()
            if rel in ("hnmo.pak", "hnmo.pak.manifest.json", "hnmo.pak.manifest.json.sig"):
                continue
            entries.append((layer, f"{prefix}/{rel}", file_path))
    entries.sort(key=lambda item: (item[0], item[1]))
    return entries


def pack(client_dir: Path, out_pak: Path, out_manifest: Path) -> dict:
    entries = collect_entries(client_dir)
    out_pak.parent.mkdir(parents=True, exist_ok=True)

    index_records: list[tuple[int, int, bytes, int, int, int, bytes]] = []
    manifest_entries: list[dict] = []

    with open(out_pak, "wb") as f:
        f.write(b"\x00" * HEADER_STRUCT.size)
        for layer, norm_path, src in entries:
            raw = src.read_bytes()
            raw_sha = hashlib.sha256(raw).digest()
            comp = zlib.compress(raw, level=6)
            if len(comp) < len(raw):
                payload = comp
                flags = FLAG_COMPRESSED
            else:
                payload = raw
                flags = 0
            offset = f.tell()
            f.write(payload)
            path_bytes = norm_path.encode("utf-8")
            index_records.append((layer, flags, path_bytes, offset, len(payload), len(raw), raw_sha))
            manifest_entries.append({
                "layer": layer,
                "path": norm_path,
                "offset": offset,
                "compressedSize": len(payload),
                "uncompressedSize": len(raw),
                "compressed": flags == FLAG_COMPRESSED,
                "sha256": raw_sha.hex(),
            })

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
        "entryCount": len(manifest_entries),
        "indexOffset": index_offset,
        "indexSha256": index_sha,
        "pakSize": out_pak.stat().st_size,
        "entries": manifest_entries,
    }
    out_manifest.write_text(json.dumps(manifest, separators=(",", ":"), sort_keys=True), encoding="utf-8")
    return manifest


def verify_pak(pak_path: Path, manifest_path: Path) -> None:
    manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
    with open(pak_path, "rb") as f:
        header = f.read(HEADER_STRUCT.size)
        magic, version, count, index_offset = HEADER_STRUCT.unpack(header)
        if magic != MAGIC or version != VERSION:
            raise ValueError("Invalid hnmo.pak header.")
        if count != manifest["entryCount"] or index_offset != manifest["indexOffset"]:
            raise ValueError("hnmo.pak header does not match manifest.")
        f.seek(index_offset)
        index_bytes = f.read()
        if hashlib.sha256(index_bytes).hexdigest() != manifest["indexSha256"]:
            raise ValueError("hnmo.pak index hash mismatch.")

        for entry in manifest["entries"]:
            f.seek(entry["offset"])
            payload = f.read(entry["compressedSize"])
            try:
                raw = zlib.decompress(payload) if entry["compressed"] else payload
            except zlib.error as exc:
                raise ValueError(f"Entry corrupt: {entry['path']}") from exc
            if len(raw) != entry["uncompressedSize"] or hashlib.sha256(raw).hexdigest() != entry["sha256"]:
                raise ValueError(f"Entry hash mismatch: {entry['path']}")


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    sub = parser.add_subparsers(dest="cmd", required=True)

    p_pack = sub.add_parser("pack")
    p_pack.add_argument("--client-dir", type=Path, required=True)
    p_pack.add_argument("--out-pak", type=Path, required=True)
    p_pack.add_argument("--out-manifest", type=Path, required=True)

    p_ver = sub.add_parser("verify")
    p_ver.add_argument("--pak", type=Path, required=True)
    p_ver.add_argument("--manifest", type=Path, required=True)

    args = parser.parse_args(argv)
    if args.cmd == "pack":
        m = pack(args.client_dir, args.out_pak, args.out_manifest)
        print(f"Packed {m['entryCount']} entries into {args.out_pak} ({m['pakSize']} bytes).")
        return 0
    verify_pak(args.pak, args.manifest)
    print(f"Verified {args.pak} successfully.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
