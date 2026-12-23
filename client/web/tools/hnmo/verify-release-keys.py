#!/usr/bin/env python3
"""Release guard: verifies embedded public keys across built release binaries match the production key.

Checks:
  1. Server assembly `<folder>/server/HNMO.Integrity.dll` (loose and/or bundled inside SingleFileHost
     `<folder>/server/HNMO.Startup.exe` or `<folder>/server/HNMO.Startup`) embedded resource
     `HNMO.Integrity.integrity-pub.pem`.
  2. Desktop launcher `<client-dir>/HNMO.exe` (both SingleFileHost bundle and loose `HNMO.dll`) embedded resource
     `HNMO.ClientLauncher.integrity-pub.pem`.
  3. Desktop game `<client-dir>/game/HNMO-game.exe` embedded SPKI PEM public key block.
  4. Optional `HNMO_CLIENT_PUBLIC_KEY` environment value and Hub `GET {HUB_URL}/api/release-key`.
"""
from __future__ import annotations

import argparse
import base64
import hashlib
import json
import os
import re
import struct
import sys
import urllib.request
import zlib
from pathlib import Path

SINGLE_FILE_SIG = bytes.fromhex('8b1202b96a612038727b930214d7d984')
PEM_BLOCK_RE = re.compile(rb'-----BEGIN PUBLIC KEY-----[\r\nA-Za-z0-9+/=]+-----END PUBLIC KEY-----')


class ReleaseKeyError(Exception):
    """Raised when any release artifact embeds a missing, unexpected, or non-production public key."""


def normalize_pem(pem_bytes: bytes) -> tuple[bytes, str]:
    body = b''.join(line.strip() for line in pem_bytes.splitlines() if line.strip() and not line.startswith(b'-----'))
    try:
        der = base64.b64decode(body, validate=True)
    except ValueError as e:
        raise ReleaseKeyError(f'Invalid PEM public key encoding: {e}') from e
    if len(der) != 44:
        raise ReleaseKeyError(f'Unexpected SPKI Ed25519 DER length {len(der)} (expected 44 bytes)')
    kid = hashlib.sha256(der).hexdigest()[:16]
    return der, kid


def _rva_to_offset(sections: list[tuple[int, int, int, int]], rva: int) -> int:
    for vsz, va, rsz, rptr in sections:
        span = max(vsz, rsz)
        if va <= rva < va + span:
            return rptr + (rva - va)
    raise ReleaseKeyError(f'RVA 0x{rva:x} does not fall inside any PE section')


def _read_compressed_int(buf: bytes, pos: int) -> tuple[int, int]:
    b0 = buf[pos]
    if (b0 & 0x80) == 0:
        return b0, pos + 1
    if (b0 & 0xC0) == 0x80:
        return ((b0 & 0x3F) << 8) | buf[pos + 1], pos + 2
    return ((b0 & 0x1F) << 24) | (buf[pos + 1] << 16) | (buf[pos + 2] << 8) | buf[pos + 3], pos + 4


def _read_cstring(heap: bytes, off: int) -> str:
    if off >= len(heap):
        return ''
    end = heap.find(b'\x00', off)
    if end < 0:
        end = len(heap)
    return heap[off:end].decode('utf-8', errors='replace')


def extract_clr_manifest_resources(pe_bytes: bytes) -> dict[str, bytes]:
    """Parses PE32/PE32+ CLI metadata table 0x28 (ManifestResource) and extracts embedded resource payloads."""
    if len(pe_bytes) < 0x40 or pe_bytes[:2] != b'MZ':
        raise ReleaseKeyError('Not a PE binary (missing MZ header)')
    pe_off = struct.unpack_from('<I', pe_bytes, 0x3C)[0]
    if pe_off + 24 > len(pe_bytes) or pe_bytes[pe_off:pe_off + 4] != b'PE\x00\x00':
        raise ReleaseKeyError('Invalid PE signature')
    num_sec = struct.unpack_from('<H', pe_bytes, pe_off + 6)[0]
    opt_size = struct.unpack_from('<H', pe_bytes, pe_off + 20)[0]
    opt_off = pe_off + 24
    magic = struct.unpack_from('<H', pe_bytes, opt_off)[0]
    if magic == 0x020B:  # PE32+
        dd_off = opt_off + 112
    elif magic == 0x010B:  # PE32
        dd_off = opt_off + 96
    else:
        raise ReleaseKeyError(f'Unsupported PE optional header magic 0x{magic:04x}')
    cli_rva, cli_sz = struct.unpack_from('<II', pe_bytes, dd_off + 14 * 8)
    if cli_rva == 0 or cli_sz < 40:
        raise ReleaseKeyError('PE assembly has no CLR CLI header')

    sec_off = opt_off + opt_size
    sections: list[tuple[int, int, int, int]] = []
    for i in range(num_sec):
        s = sec_off + i * 40
        vsz, va, rsz, rptr = struct.unpack_from('<IIII', pe_bytes, s + 8)
        sections.append((vsz, va, rsz, rptr))

    cli_off = _rva_to_offset(sections, cli_rva)
    meta_rva, meta_sz, _flags, _ep, res_rva, res_sz = struct.unpack_from('<IIIIII', pe_bytes, cli_off + 8)
    if meta_rva == 0 or res_rva == 0 or res_sz == 0:
        raise ReleaseKeyError('CLR assembly is missing metadata or embedded resources')

    meta_off = _rva_to_offset(sections, meta_rva)
    res_base = _rva_to_offset(sections, res_rva)
    if pe_bytes[meta_off:meta_off + 4] != b'BSJB':
        raise ReleaseKeyError('Invalid CLR metadata signature (expected BSJB)')
    ver_len = struct.unpack_from('<I', pe_bytes, meta_off + 12)[0]
    pos = meta_off + 16 + ver_len
    pos += 2  # flags
    num_streams = struct.unpack_from('<H', pe_bytes, pos)[0]
    pos += 2
    streams: dict[str, bytes] = {}
    for _ in range(num_streams):
        soff, ssz = struct.unpack_from('<II', pe_bytes, pos)
        pos += 8
        end = pe_bytes.find(b'\x00', pos)
        sname = pe_bytes[pos:end].decode('ascii', errors='replace')
        pos = ((end + 1 + 3) // 4) * 4
        streams[sname] = pe_bytes[meta_off + soff:meta_off + soff + ssz]

    tilde = streams.get('#~') or streams.get('#-')
    strings_heap = streams.get('#Strings', b'')
    if not tilde or len(tilde) < 24:
        raise ReleaseKeyError('Missing CLR #~ metadata stream')

    heap_sizes = tilde[6]
    str_sz = 4 if (heap_sizes & 0x01) else 2
    guid_sz = 4 if (heap_sizes & 0x02) else 2
    blob_sz = 4 if (heap_sizes & 0x04) else 2
    valid_mask = struct.unpack_from('<Q', tilde, 8)[0]

    # Count rows per present table
    tpos = 24
    row_counts: dict[int, int] = {}
    for tid in range(64):
        if (valid_mask >> tid) & 1:
            row_counts[tid] = struct.unpack_from('<I', tilde, tpos)[0]
            tpos += 4

    def tbl_idx(tid: int) -> int:
        return 4 if row_counts.get(tid, 0) >= 65536 else 2

    def coded_idx(tables: tuple[int, ...], bits: int) -> int:
        threshold = 1 << (16 - bits)
        return 4 if any(row_counts.get(t, 0) >= threshold for t in tables) else 2

    # ECMA-335 row byte sizes for tables 0x00 .. 0x28 so we can jump cleanly to table 0x28 (ManifestResource).
    type_def_or_ref = coded_idx((0x02, 0x01, 0x1B), 2)
    has_constant = coded_idx((0x04, 0x08, 0x17), 2)
    has_custom_attr = coded_idx((0x06, 0x04, 0x01, 0x02, 0x08, 0x09, 0x0A, 0x00, 0x0E, 0x17, 0x14, 0x11, 0x1A, 0x1B, 0x20, 0x23, 0x26, 0x27, 0x28), 5)
    has_field_marshal = coded_idx((0x04, 0x08), 1)
    has_decl_security = coded_idx((0x02, 0x06, 0x20), 2)
    member_ref_parent = coded_idx((0x02, 0x01, 0x1A, 0x06, 0x1B), 3)
    has_semantics = coded_idx((0x14, 0x17), 1)
    method_def_or_ref = coded_idx((0x06, 0x0A), 1)
    member_forwarded = coded_idx((0x04, 0x06), 1)
    implementation = coded_idx((0x26, 0x23, 0x27), 2)
    custom_attr_type = coded_idx((0x06, 0x0A), 3)
    resolution_scope = coded_idx((0x00, 0x1A, 0x23, 0x01), 2)
    row_sizes = {
        0x00: 2 + str_sz + guid_sz * 3,
        0x01: resolution_scope + str_sz * 2,
        0x02: 4 + str_sz * 2 + type_def_or_ref + tbl_idx(0x04) + tbl_idx(0x06),
        0x03: tbl_idx(0x04),
        0x04: 2 + str_sz + blob_sz,
        0x05: tbl_idx(0x06),
        0x06: 4 + 2 + 2 + str_sz + blob_sz + tbl_idx(0x08),
        0x07: tbl_idx(0x08),
        0x08: 2 + 2 + str_sz,
        0x09: tbl_idx(0x02) + type_def_or_ref,
        0x0A: member_ref_parent + str_sz + blob_sz,
        0x0B: 2 + has_constant + blob_sz,
        0x0C: has_custom_attr + custom_attr_type + blob_sz,
        0x0D: has_field_marshal + blob_sz,
        0x0E: 2 + has_decl_security + blob_sz,
        0x0F: 2 + 4 + tbl_idx(0x02),
        0x10: 4 + tbl_idx(0x04),
        0x11: blob_sz,
        0x12: tbl_idx(0x02) + tbl_idx(0x14),
        0x13: tbl_idx(0x14),
        0x14: 2 + str_sz + type_def_or_ref,
        0x15: tbl_idx(0x02) + tbl_idx(0x17),
        0x16: tbl_idx(0x17),
        0x17: 2 + str_sz + blob_sz,
        0x18: 2 + tbl_idx(0x06) + has_semantics,
        0x19: tbl_idx(0x02) + method_def_or_ref * 2,
        0x1A: str_sz,
        0x1B: blob_sz,
        0x1C: 2 + member_forwarded + str_sz + tbl_idx(0x1A),
        0x1D: 4 + tbl_idx(0x04),
        0x20: 4 + 8 + 4 + blob_sz + str_sz * 2,
        0x21: 4,
        0x22: 4 * 3,
        0x23: 8 + 4 + blob_sz + str_sz * 2 + blob_sz,
        0x24: 4 + tbl_idx(0x23),
        0x25: 4 * 3 + tbl_idx(0x23),
        0x26: 4 + str_sz + blob_sz,
        0x27: 4 + 4 + str_sz * 2 + implementation,
        0x28: 4 + 4 + str_sz + implementation,
    }

    for tid in range(0x28):
        if tid in row_counts:
            if tid not in row_sizes:
                raise ReleaseKeyError(f'Unsupported CLR metadata table 0x{tid:02x}')
            tpos += row_counts[tid] * row_sizes[tid]

    mr_count = row_counts.get(0x28, 0)
    if mr_count == 0:
        return {}
    out: dict[str, bytes] = {}
    mr_fmt = '<II' + ('I' if str_sz == 4 else 'H') + ('I' if implementation == 4 else 'H')
    mr_stride = struct.calcsize(mr_fmt)
    for i in range(mr_count):
        res_off, _rflags, name_idx, impl = struct.unpack_from(mr_fmt, tilde, tpos + i * mr_stride)
        if impl != 0:
            continue
        name = _read_cstring(strings_heap, name_idx)
        data_pos = res_base + res_off
        if data_pos + 4 <= len(pe_bytes):
            rlen = struct.unpack_from('<I', pe_bytes, data_pos)[0]
            if data_pos + 4 + rlen <= len(pe_bytes):
                out[name] = pe_bytes[data_pos + 4:data_pos + 4 + rlen]
    return out


def _decompress_entry(raw: bytes, expected_size: int) -> bytes:
    for wbits in (-zlib.MAX_WBITS, zlib.MAX_WBITS):
        try:
            out = zlib.decompress(raw, wbits)
            if len(out) == expected_size:
                return out
        except zlib.error:
            continue
    raise ReleaseKeyError('Failed to decompress SingleFileHost bundle entry')


def extract_single_file_entry(exe_bytes: bytes, target_name: str) -> bytes | None:
    """Extracts a named entry (for example `HNMO.dll`) from a .NET SingleFileHost executable."""
    # 1. Real .NET 6-10 SingleFileHost appends bundle directory records at the end of the file:
    #    [offset:u64][size:u64][compressedSize:u64][type:u8][pathLen:7bit][pathBytes]
    name_bytes = target_name.encode('utf-8')
    if len(name_bytes) < 0x80:
        needle = bytes([1, len(name_bytes)]) + name_bytes
        search_pos = len(exe_bytes)
        while True:
            pos = exe_bytes.rfind(needle, 0, search_pos)
            if pos < 24:
                break
            offset, size, comp_size, ftype = struct.unpack_from('<QQQB', exe_bytes, pos - 24)
            payload_len = comp_size if comp_size > 0 else size
            if (
                ftype == 1
                and 0 < size < 128 * 1024 * 1024
                and comp_size <= size
                and 0 < offset
                and offset + payload_len <= pos - 24
            ):
                raw = exe_bytes[offset:offset + payload_len]
                candidate = _decompress_entry(raw, size) if comp_size > 0 else raw
                if candidate[:2] == b'MZ':
                    return candidate
            search_pos = pos

    # 2. Fallback: explicit BundleHeader signature trailer.
    sig_pos = exe_bytes.rfind(SINGLE_FILE_SIG)
    if sig_pos < 8:
        return None
    header_offset = struct.unpack_from('<q', exe_bytes, sig_pos - 8)[0]
    if header_offset <= 0 or header_offset >= sig_pos:
        return None

    pos = header_offset
    _major, _minor, file_count = struct.unpack_from('<III', exe_bytes, pos)
    pos += 12

    def read_7bit_str() -> str:
        nonlocal pos
        slen, pos = _read_compressed_int(exe_bytes, pos)
        val = exe_bytes[pos:pos + slen].decode('utf-8', errors='replace')
        pos += slen
        return val

    _bundle_id = read_7bit_str()
    saved_pos = pos
    for has_v2_strings in (True, False):
        pos = saved_pos
        try:
            if has_v2_strings:
                _deps = read_7bit_str()
                _rt = read_7bit_str()
            _flags = struct.unpack_from('<Q', exe_bytes, pos)[0]
            pos += 8
            for _ in range(file_count):
                offset, size, comp_size, _ftype = struct.unpack_from('<QQQB', exe_bytes, pos)
                pos += 25
                rel = read_7bit_str()
                if offset + (comp_size or size) > sig_pos:
                    raise ValueError('entry out of bounds')
                if rel.replace('\\', '/').casefold() == target_name.casefold():
                    raw = exe_bytes[offset:offset + (comp_size if comp_size > 0 else size)]
                    return _decompress_entry(raw, size) if comp_size > 0 else raw
        except Exception:
            continue
    return None


def verify_clr_binary_key(pe_bytes: bytes, label: str, resource_name: str, expected_der: bytes, expected_kid: str) -> None:
    resources = extract_clr_manifest_resources(pe_bytes)
    if resource_name not in resources:
        raise ReleaseKeyError(f'{label} is missing embedded public key resource {resource_name!r}')
    der, kid = normalize_pem(resources[resource_name])
    if der != expected_der or kid != expected_kid:
        raise ReleaseKeyError(f'{label} embeds public key {kid} instead of production key {expected_kid}')


def verify_native_game_exe(exe_bytes: bytes, label: str, expected_der: bytes, expected_kid: str) -> None:
    blocks = PEM_BLOCK_RE.findall(exe_bytes)
    if not blocks:
        raise ReleaseKeyError(f'{label} does not contain any embedded Ed25519 SPKI public key block')
    seen_kids: set[str] = set()
    for blk in blocks:
        try:
            der, kid = normalize_pem(blk)
            seen_kids.add(kid)
        except ReleaseKeyError:
            continue
    if expected_kid not in seen_kids:
        raise ReleaseKeyError(f'{label} does not embed production key {expected_kid} (found: {sorted(seen_kids)})')
    other_ed25519_kids = seen_kids - {expected_kid}
    if other_ed25519_kids:
        raise ReleaseKeyError(f'{label} contains unexpected Ed25519 public key(s): {sorted(other_ed25519_kids)}')


def fetch_hub_release_key(hub_url: str) -> tuple[bytes, str]:
    endpoint = hub_url.rstrip('/') + '/api/release-key'
    req = urllib.request.Request(endpoint, headers={'Accept': 'application/json'})
    with urllib.request.urlopen(req, timeout=20) as resp:
        doc = json.loads(resp.read().decode('utf-8'))
    pem = doc.get('publicPem')
    kid = doc.get('keyId')
    if not isinstance(pem, str) or not isinstance(kid, str):
        raise ReleaseKeyError(f'Hub {endpoint} returned invalid release-key payload')
    der, actual_kid = normalize_pem(pem.encode('utf-8'))
    if actual_kid != kid.lower():
        raise ReleaseKeyError(f'Hub {endpoint} keyId {kid} does not match PEM keyId {actual_kid}')
    return der, actual_kid


def verify_release_keys(
    expected_pub_path: Path,
    server_folders: list[Path],
    client_dir: Path,
    env_client_pub: str | None = None,
    hub_url: str | None = None,
) -> dict[str, object]:
    if not expected_pub_path.is_file():
        raise ReleaseKeyError(f'Missing production key file: {expected_pub_path}')
    expected_der, expected_kid = normalize_pem(expected_pub_path.read_bytes())

    if env_client_pub and env_client_pub.strip():
        env_der, env_kid = normalize_pem(env_client_pub.encode('utf-8'))
        if env_der != expected_der:
            raise ReleaseKeyError(f'HNMO_CLIENT_PUBLIC_KEY ({env_kid}) does not match production key ({expected_kid})')

    if hub_url and hub_url.strip():
        hub_der, hub_kid = fetch_hub_release_key(hub_url.strip())
        if hub_der != expected_der:
            raise ReleaseKeyError(f'Hub /api/release-key ({hub_kid}) does not match production key ({expected_kid})')

    checked: list[str] = []
    for folder in server_folders:
        server_dir = folder / 'server'
        integrity_dll = server_dir / 'HNMO.Integrity.dll'
        found_server_integrity = False
        if integrity_dll.is_file():
            verify_clr_binary_key(
                integrity_dll.read_bytes(),
                str(integrity_dll),
                'HNMO.Integrity.integrity-pub.pem',
                expected_der,
                expected_kid,
            )
            checked.append(str(integrity_dll))
            found_server_integrity = True
        for host_name in ('HNMO.Startup.exe', 'HNMO.Startup'):
            host_path = server_dir / host_name
            if not host_path.is_file():
                continue
            bundled_integrity = extract_single_file_entry(host_path.read_bytes(), 'HNMO.Integrity.dll')
            if bundled_integrity is not None:
                verify_clr_binary_key(
                    bundled_integrity,
                    f'{host_path}:HNMO.Integrity.dll',
                    'HNMO.Integrity.integrity-pub.pem',
                    expected_der,
                    expected_kid,
                )
                checked.append(f'{host_path}:HNMO.Integrity.dll')
                found_server_integrity = True
        if not found_server_integrity:
            raise ReleaseKeyError(
                f'Missing server integrity assembly in {server_dir} '
                f'(checked HNMO.Integrity.dll and SingleFileHost bundles HNMO.Startup.exe / HNMO.Startup)'
            )

    launcher_exe = client_dir / 'HNMO.exe'
    launcher_dll = client_dir / 'HNMO.dll'
    if launcher_exe.is_file():
        exe_bytes = launcher_exe.read_bytes()
        bundled_dll = extract_single_file_entry(exe_bytes, 'HNMO.dll')
        if bundled_dll is not None:
            verify_clr_binary_key(bundled_dll, f'{launcher_exe}:HNMO.dll', 'HNMO.ClientLauncher.integrity-pub.pem', expected_der, expected_kid)
        elif launcher_dll.is_file():
            verify_clr_binary_key(launcher_dll.read_bytes(), str(launcher_dll), 'HNMO.ClientLauncher.integrity-pub.pem', expected_der, expected_kid)
        else:
            verify_clr_binary_key(exe_bytes, str(launcher_exe), 'HNMO.ClientLauncher.integrity-pub.pem', expected_der, expected_kid)
        checked.append(str(launcher_exe))
    elif launcher_dll.is_file():
        verify_clr_binary_key(launcher_dll.read_bytes(), str(launcher_dll), 'HNMO.ClientLauncher.integrity-pub.pem', expected_der, expected_kid)
        checked.append(str(launcher_dll))
    else:
        raise ReleaseKeyError(f'Missing desktop launcher binary in {client_dir}')

    game_exe = client_dir / 'game' / 'HNMO-game.exe'
    if not game_exe.is_file():
        raise ReleaseKeyError(f'Missing desktop game binary: {game_exe}')
    verify_native_game_exe(game_exe.read_bytes(), str(game_exe), expected_der, expected_kid)
    checked.append(str(game_exe))

    return {'keyId': expected_kid, 'checked': checked}


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument('--expected-pub', required=True, type=Path)
    parser.add_argument('--server-folder', action='append', default=[], type=Path)
    parser.add_argument('--client-dir', required=True, type=Path)
    parser.add_argument('--env-client-pub', default=os.environ.get('HNMO_CLIENT_PUBLIC_KEY', ''))
    parser.add_argument('--hub-url', default=os.environ.get('HUB_URL', ''))
    args = parser.parse_args(argv)
    try:
        res = verify_release_keys(
            expected_pub_path=args.expected_pub,
            server_folders=args.server_folder,
            client_dir=args.client_dir,
            env_client_pub=args.env_client_pub,
            hub_url=args.hub_url,
        )
        print(f"Verified production public key {res['keyId']} across {len(res['checked'])} artifact(s).")
        return 0
    except Exception as ex:
        print(f'::error::Release key verification failed: {ex}', file=sys.stderr)
        return 6


if __name__ == '__main__':
    sys.exit(main())
