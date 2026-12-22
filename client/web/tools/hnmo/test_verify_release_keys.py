#!/usr/bin/env python3
"""Failing-first tests for verify-release-keys.py (production key verification guard on built binaries)."""
from __future__ import annotations

import hashlib
import importlib.util
import json
import os
import shutil
import struct
import subprocess
import tempfile
import threading
import unittest
import zlib
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from urllib.parse import urlunsplit

HERE = Path(__file__).resolve().parent
REPO_ROOT = HERE.parents[3]
VERIFY_PY = HERE / 'verify-release-keys.py'
SIGNING_PY = HERE.parent / 'package-signing.py'


def _load(name: str, path: Path):
    spec = importlib.util.spec_from_file_location(name, path)
    mod = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(mod)
    return mod


ps = _load('package_signing', SIGNING_PY)


def build_minimal_pe_with_clr_resources(resources: dict[str, bytes], metadata_kv: tuple[str, str] = ('HNMO.PackagedBuild', 'true')) -> bytes:
    """Builds a minimal valid PE32+ (.NET assembly layout) containing CLR ManifestResource entries and UTF-16 AssemblyMetadata."""
    # Place everything inside one .text section at VA 0x2000, file offset 0x200.
    sec_rva = 0x2000
    sec_raw = 0x200

    names_blob = bytearray()
    res_data_blob = bytearray()
    entries: list[tuple[int, int]] = []  # (offset_in_res_blob, name_str_offset)
    strings_heap = bytearray(b'\x00')
    blob_heap = bytearray(b'\x00')

    def add_str(s: str) -> int:
        off = len(strings_heap)
        strings_heap.extend(s.encode('utf-8') + b'\x00')
        return off

    def add_blob(b: bytes) -> int:
        off = len(blob_heap)
        length = len(b)
        if length < 0x80:
            blob_heap.append(length)
        elif length < 0x4000:
            blob_heap.extend(struct.pack('>H', length | 0x8000))
        else:
            blob_heap.extend(struct.pack('>I', length | 0xC0000000))
        blob_heap.extend(b)
        return off

    # CustomAttribute blob encoding for AssemblyMetadataAttribute(key, value): 0x0001 + SerString(key) + SerString(value) + 0x0000
    k, v = metadata_kv
    ca_bytes = bytearray(b'\x01\x00')
    for part in (k.encode('utf-8'), v.encode('utf-8')):
        assert len(part) < 0x80
        ca_bytes.append(len(part))
        ca_bytes.extend(part)
    ca_bytes.extend(b'\x00\x00')
    add_blob(bytes(ca_bytes))

    mr_rows = bytearray()
    for name, content in resources.items():
        res_off = len(res_data_blob)
        res_data_blob.extend(struct.pack('<I', len(content)))
        res_data_blob.extend(content)
        name_off = add_str(name)
        entries.append((res_off, name_off))

    # Build #~ stream containing ONLY ManifestResource (table 0x28): ECMA-335 24-byte header + row count.
    valid_mask = 1 << 0x28
    mr_header = struct.pack('<IBBBBQQ', 0, 2, 0, 0, 1, valid_mask, 0) + struct.pack('<I', len(entries))
    # Table 0x28 row: Offset(4), Flags(4), Name(2), Implementation(2 -> coded index size 2 when rows < 16384)
    for res_off, name_off in entries:
        mr_rows.extend(struct.pack('<IIHH', res_off, 1, name_off, 0))
    tilde_stream = mr_header + mr_rows
    while len(tilde_stream) % 4 != 0:
        tilde_stream += b'\x00'
    while len(strings_heap) % 4 != 0:
        strings_heap.append(0)
    while len(blob_heap) % 4 != 0:
        blob_heap.append(0)

    # BSJB metadata header
    ver = b'v4.0.30319\x00\x00'
    bsjb_prefix = struct.pack('<IHHI', 0x424A5342, 1, 1, 0) + struct.pack('<I', len(ver)) + ver + struct.pack('<HH', 0, 3)
    stream_defs: list[tuple[bytes, bytes]] = [(b'#~', tilde_stream), (b'#Strings', bytes(strings_heap)), (b'#Blob', bytes(blob_heap))]
    # Compute header size to know stream offsets relative to BSJB start.
    sh_size = 0
    for sname, _ in stream_defs:
        padded = sname + b'\x00'
        while len(padded) % 4 != 0:
            padded += b'\x00'
        sh_size += 8 + len(padded)
    cur_stream_off = len(bsjb_prefix) + sh_size
    stream_headers = bytearray()
    stream_bodies = bytearray()
    for sname, sbody in stream_defs:
        padded = sname + b'\x00'
        while len(padded) % 4 != 0:
            padded += b'\x00'
        stream_headers.extend(struct.pack('<II', cur_stream_off, len(sbody)) + padded)
        stream_bodies.extend(sbody)
        cur_stream_off += len(sbody)
    metadata = bsjb_prefix + stream_headers + stream_bodies

    # Layout inside .text section: [CLI header (72 bytes)] [metadata] [res_data_blob]
    cli_header_off = 0
    meta_rel = 72
    res_rel = meta_rel + len(metadata)
    cli_header = struct.pack(
        '<IHHIIIIII',
        72, 2, 5,
        sec_rva + meta_rel, len(metadata),
        1, 0,
        sec_rva + res_rel, len(res_data_blob),
    ) + b'\x00' * (72 - 32)
    sec_bytes = cli_header + metadata + res_data_blob
    sec_raw_size = ((len(sec_bytes) + 0x1FF) // 0x200) * 0x200
    sec_bytes = sec_bytes.ljust(sec_raw_size, b'\x00')

    # Build DOS stub + PE32+ header
    dos = bytearray(0x80)
    dos[0:2] = b'MZ'
    struct.pack_into('<I', dos, 0x3C, 0x80)
    coff = b'PE\x00\x00' + struct.pack('<HHIIIHH', 0x8664, 1, 0, 0, 0, 240, 0x2022)
    opt = bytearray(240)
    struct.pack_into('<H', opt, 0, 0x020B)  # PE32+
    struct.pack_into('<I', opt, 108, 16)    # NumberOfRvaAndSizes
    struct.pack_into('<II', opt, 112 + 14 * 8, sec_rva + cli_header_off, 72)
    sec_hdr = struct.pack('<8sIIIIIIHHI', b'.text\x00\x00\x00', len(sec_bytes), sec_rva, sec_raw_size, sec_raw, 0, 0, 0, 0, 0x60000020)
    headers = (dos + coff + opt + sec_hdr).ljust(sec_raw, b'\x00')
    return bytes(headers + sec_bytes)


def wrap_single_file_bundle(entries: dict[str, tuple[bytes, bool]], host_prefix: bytes | None = None) -> bytes:
    """Packs files into a minimal .NET SingleFileHost bundle with optional zlib compression and trailer."""
    sig_magic = bytes.fromhex('8b1202b96a612038727b930214d7d984')
    buf = bytearray(host_prefix if host_prefix is not None else (b'MZ' + b'\x00' * 126))
    manifest_records: list[tuple[int, int, int, int, str]] = []
    for rel, (raw, compress) in entries.items():
        offset = len(buf)
        if compress:
            comp = zlib.compress(raw)
            buf.extend(comp)
            manifest_records.append((offset, len(raw), len(comp), 1, rel))
        else:
            buf.extend(raw)
            manifest_records.append((offset, len(raw), 0, 1, rel))

    header_offset = len(buf)
    # .NET SingleFile bundle header (major=6, minor=0, fileCount, bundleID, depsJson, runtimeconfig, flags)
    buf.extend(struct.pack('<III', 6, 0, len(manifest_records)))
    for s in ('hnmo-test-bundle', '', ''):
        sb = s.encode('utf-8')
        buf.append(len(sb))
        buf.extend(sb)
    buf.extend(struct.pack('<Q', 0))  # flags
    for off, size, csize, ftype, rel in manifest_records:
        buf.extend(struct.pack('<QQQB', off, size, csize, ftype))
        rb = rel.encode('utf-8')
        buf.append(len(rb))
        buf.extend(rb)

    # 8-byte headerOffset + 32-byte signature (note .NET trailer places int64 offset immediately before 32-byte magic)
    buf.extend(struct.pack('<q', header_offset))
    buf.extend(sig_magic + b'\x00' * 16)
    return bytes(buf)


class VerifyReleaseKeysTests(unittest.TestCase):
    def setUp(self) -> None:
        self.tmp = Path(tempfile.mkdtemp(prefix='hnmo-relguard-'))
        self.prod_pem = (REPO_ROOT / 'client/web/tools/hnmo/integrity-pub.pem').read_bytes()
        subprocess.run([ps.openssl(), 'genpkey', '-algorithm', 'Ed25519', '-out', str(self.tmp / 'test.pem')], check=True)
        subprocess.run([ps.openssl(), 'pkey', '-in', str(self.tmp / 'test.pem'), '-pubout', '-out', str(self.tmp / 'test.pub.pem')], check=True)
        self.test_pem = (self.tmp / 'test.pub.pem').read_bytes()

    def tearDown(self) -> None:
        shutil.rmtree(self.tmp, ignore_errors=True)

    def _make_release_tree(
        self,
        integrity_pem: bytes,
        launcher_pem: bytes,
        game_pem: bytes,
        compressed_bundle: bool = True,
        server_mode: str = 'loose',
    ) -> tuple[Path, Path]:
        server_dir = self.tmp / 'tested' / 'HNMO' / 'server'
        if server_dir.exists():
            shutil.rmtree(server_dir)
        server_dir.mkdir(parents=True, exist_ok=True)
        integrity_dll = build_minimal_pe_with_clr_resources({'HNMO.Integrity.integrity-pub.pem': integrity_pem})
        if server_mode == 'loose':
            (server_dir / 'HNMO.Integrity.dll').write_bytes(integrity_dll)
        elif server_mode == 'win-bundle':
            (server_dir / 'HNMO.Startup.exe').write_bytes(
                wrap_single_file_bundle({'HNMO.Integrity.dll': (integrity_dll, compressed_bundle)})
            )
        elif server_mode == 'linux-bundle':
            (server_dir / 'HNMO.Startup').write_bytes(
                wrap_single_file_bundle(
                    {'HNMO.Integrity.dll': (integrity_dll, compressed_bundle)},
                    host_prefix=b'\x7fELF' + b'\x00' * 124,
                )
            )
        else:
            raise ValueError(f'Unknown server_mode: {server_mode!r}')
        client_dir = self.tmp / 'HNMO-client'
        (client_dir / 'game').mkdir(parents=True, exist_ok=True)
        launcher_dll = build_minimal_pe_with_clr_resources({'HNMO.ClientLauncher.integrity-pub.pem': launcher_pem})
        (client_dir / 'HNMO.exe').write_bytes(wrap_single_file_bundle({'HNMO.dll': (launcher_dll, compressed_bundle)}))
        (client_dir / 'game' / 'HNMO-game.exe').write_bytes(
            b'PE\x00\x00rdata-padding-' + game_pem + b'-tail'
        )
        return server_dir.parent, client_dir

    def test_release_guard_passes_with_production_key_and_matching_hub_key(self) -> None:
        mod = _load('verify_release_keys', VERIFY_PY)
        folder, client_dir = self._make_release_tree(self.prod_pem, self.prod_pem, self.prod_pem)
        prod_text = self.prod_pem.decode('utf-8')
        prod_kid = ps.key_id(self.prod_pem)

        class HubHandler(BaseHTTPRequestHandler):
            def log_message(self, *a):
                pass

            def do_GET(self):
                body = json.dumps({'publicPem': prod_text, 'keyId': prod_kid}).encode('utf-8')
                self.send_response(200)
                self.send_header('Content-Type', 'application/json')
                self.send_header('Content-Length', str(len(body)))
                self.end_headers()
                self.wfile.write(body)

        srv = ThreadingHTTPServer(('127.0.0.1', 0), HubHandler)
        t = threading.Thread(target=srv.serve_forever, daemon=True)
        t.start()
        try:
            hub_url = urlunsplit(('http', f'127.0.0.1:{srv.server_address[1]}', '', '', ''))
            res = mod.verify_release_keys(
                expected_pub_path=REPO_ROOT / 'client/web/tools/hnmo/integrity-pub.pem',
                server_folders=[folder],
                client_dir=client_dir,
                env_client_pub=prod_text,
                hub_url=hub_url,
            )
            self.assertEqual(res['keyId'], prod_kid)
        finally:
            srv.shutdown()
            srv.server_close()

    def test_release_guard_fails_when_any_binary_embeds_test_key(self) -> None:
        mod = _load('verify_release_keys', VERIFY_PY)
        for label, keys in (
            ('integrity-dll', (self.test_pem, self.prod_pem, self.prod_pem)),
            ('launcher-exe', (self.prod_pem, self.test_pem, self.prod_pem)),
            ('game-exe', (self.prod_pem, self.prod_pem, self.test_pem)),
        ):
            with self.subTest(target=label):
                folder, client_dir = self._make_release_tree(*keys)
                with self.assertRaises(mod.ReleaseKeyError):
                    mod.verify_release_keys(
                        expected_pub_path=REPO_ROOT / 'client/web/tools/hnmo/integrity-pub.pem',
                        server_folders=[folder],
                        client_dir=client_dir,
                    )

    def test_release_guard_fails_when_env_client_key_or_hub_key_differs(self) -> None:
        mod = _load('verify_release_keys', VERIFY_PY)
        folder, client_dir = self._make_release_tree(self.prod_pem, self.prod_pem, self.prod_pem)
        with self.assertRaises(mod.ReleaseKeyError):
            mod.verify_release_keys(
                expected_pub_path=REPO_ROOT / 'client/web/tools/hnmo/integrity-pub.pem',
                server_folders=[folder],
                client_dir=client_dir,
                env_client_pub=self.test_pem.decode('utf-8'),
            )

    def test_release_guard_reads_dotnet10_tail_singlefile_with_raw_deflate(self) -> None:
        mod = _load('verify_release_keys', VERIFY_PY)
        prod_pe = build_minimal_pe_with_clr_resources({'HNMO.ClientLauncher.integrity-pub.pem': self.prod_pem})
        comp = zlib.compressobj(level=6, wbits=-zlib.MAX_WBITS)
        raw_deflate = comp.compress(prod_pe) + comp.flush()

        buf = bytearray(b'MZ' + b'\x00' * 510)
        offset = len(buf)
        buf.extend(raw_deflate)
        name = b'HNMO.dll'
        buf.extend(struct.pack('<QQQB', offset, len(prod_pe), len(raw_deflate), 1))
        buf.append(len(name))
        buf.extend(name)

        extracted = mod.extract_single_file_entry(bytes(buf), 'HNMO.dll')
        self.assertEqual(extracted, prod_pe)

    def test_release_guard_verifies_bundled_server_startup_modes(self) -> None:
        mod = _load('verify_release_keys', VERIFY_PY)
        prod_kid = ps.key_id(self.prod_pem)
        for server_mode in ('win-bundle', 'linux-bundle'):
            for compressed in (True, False):
                with self.subTest(server_mode=server_mode, compressed=compressed):
                    folder, client_dir = self._make_release_tree(
                        self.prod_pem, self.prod_pem, self.prod_pem,
                        compressed_bundle=compressed, server_mode=server_mode,
                    )
                    res = mod.verify_release_keys(
                        expected_pub_path=REPO_ROOT / 'client/web/tools/hnmo/integrity-pub.pem',
                        server_folders=[folder],
                        client_dir=client_dir,
                    )
                    self.assertEqual(res['keyId'], prod_kid)
                    host = 'HNMO.Startup.exe' if server_mode == 'win-bundle' else 'HNMO.Startup'
                    self.assertTrue(any(c.endswith(f'{host}:HNMO.Integrity.dll') for c in res['checked']))

    def test_release_guard_fails_on_test_key_inside_bundled_server(self) -> None:
        mod = _load('verify_release_keys', VERIFY_PY)
        for server_mode in ('win-bundle', 'linux-bundle'):
            with self.subTest(server_mode=server_mode):
                folder, client_dir = self._make_release_tree(
                    self.test_pem, self.prod_pem, self.prod_pem,
                    compressed_bundle=True, server_mode=server_mode,
                )
                with self.assertRaises(mod.ReleaseKeyError):
                    mod.verify_release_keys(
                        expected_pub_path=REPO_ROOT / 'client/web/tools/hnmo/integrity-pub.pem',
                        server_folders=[folder],
                        client_dir=client_dir,
                    )

    def test_release_guard_fails_when_bundle_is_missing_integrity_dll(self) -> None:
        mod = _load('verify_release_keys', VERIFY_PY)
        folder, client_dir = self._make_release_tree(self.prod_pem, self.prod_pem, self.prod_pem, server_mode='win-bundle')
        other_dll = build_minimal_pe_with_clr_resources({'HNMO.Startup.other': b'x'})
        (folder / 'server' / 'HNMO.Startup.exe').write_bytes(
            wrap_single_file_bundle({'HNMO.Startup.dll': (other_dll, True)})
        )
        with self.assertRaises(mod.ReleaseKeyError):
            mod.verify_release_keys(
                expected_pub_path=REPO_ROOT / 'client/web/tools/hnmo/integrity-pub.pem',
                server_folders=[folder],
                client_dir=client_dir,
            )

    def test_release_guard_verifies_both_loose_and_bundled_integrity_copies(self) -> None:
        mod = _load('verify_release_keys', VERIFY_PY)
        folder, client_dir = self._make_release_tree(self.test_pem, self.prod_pem, self.prod_pem, server_mode='win-bundle')
        (folder / 'server' / 'HNMO.Integrity.dll').write_bytes(
            build_minimal_pe_with_clr_resources({'HNMO.Integrity.integrity-pub.pem': self.prod_pem})
        )
        with self.assertRaises(mod.ReleaseKeyError):
            mod.verify_release_keys(
                expected_pub_path=REPO_ROOT / 'client/web/tools/hnmo/integrity-pub.pem',
                server_folders=[folder],
                client_dir=client_dir,
            )

    def test_release_guard_reads_dotnet10_tail_integrity_dll_from_win_and_linux_hosts(self) -> None:
        mod = _load('verify_release_keys', VERIFY_PY)
        integrity_pe = build_minimal_pe_with_clr_resources({'HNMO.Integrity.integrity-pub.pem': self.prod_pem})
        comp = zlib.compressobj(level=6, wbits=-zlib.MAX_WBITS)
        raw_deflate = comp.compress(integrity_pe) + comp.flush()
        name = b'HNMO.Integrity.dll'
        for host_name, prefix in (
            ('HNMO.Startup.exe', b'MZ' + b'\x00' * 510),
            ('HNMO.Startup', b'\x7fELF' + b'\x00' * 508),
        ):
            with self.subTest(host_name=host_name):
                buf = bytearray(prefix)
                offset = len(buf)
                buf.extend(raw_deflate)
                buf.extend(struct.pack('<QQQB', offset, len(integrity_pe), len(raw_deflate), 1))
                buf.append(len(name))
                buf.extend(name)

                extracted = mod.extract_single_file_entry(bytes(buf), 'HNMO.Integrity.dll')
                self.assertEqual(extracted, integrity_pe)

                folder, client_dir = self._make_release_tree(self.prod_pem, self.prod_pem, self.prod_pem, server_mode='loose')
                (folder / 'server' / 'HNMO.Integrity.dll').unlink()
                (folder / 'server' / host_name).write_bytes(bytes(buf))
                res = mod.verify_release_keys(
                    expected_pub_path=REPO_ROOT / 'client/web/tools/hnmo/integrity-pub.pem',
                    server_folders=[folder],
                    client_dir=client_dir,
                )
                self.assertEqual(res['keyId'], ps.key_id(self.prod_pem))


if __name__ == '__main__':
    unittest.main(verbosity=2)
