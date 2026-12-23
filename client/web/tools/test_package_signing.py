#!/usr/bin/env python3
"""Tests of package-signing.py (integrity manifest, signed update manifest, Windows file names) and of the official
release rules of build-metadata.py. Every key is a disposable Ed25519 key made here; none is kept.

    python3 client/web/tools/test_package_signing.py
"""
from __future__ import annotations

import base64
import hashlib
import hmac
import importlib.util
import io
import json
import os
import shutil
import subprocess
import sys
import tempfile
import threading
import unittest
from contextlib import redirect_stderr, redirect_stdout
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path

HERE = Path(__file__).resolve().parent


def _load(name: str, file: str):
    spec = importlib.util.spec_from_file_location(name, HERE / file)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


ps = _load('package_signing', 'package-signing.py')
writer = _load('write_update_manifest', 'write-update-manifest.py')
bm = _load('build_metadata', 'build-metadata.py')

STAMP = 'HNMO-1abdb72e-f72e-457c-93d5-3141ad991109-20261205'
SHA = '0123456789abcdef0123456789abcdef01234567'
HAS_OPENSSL = shutil.which('openssl') is not None
HAS_GIT = shutil.which('git') is not None

PROGRAMS = {
    'win-x64': ['server/HNMO.Startup.exe', 'web/HNMO.exe'],
    'linux-x64': ['server/HNMO.Startup', 'web/HNMO'],
    'osx-arm64': ['server/HNMO.Startup', 'web/HNMO'],
    'portable': ['server/HNMO.Startup.dll', 'web/HNMO.dll', 'server/HNMO.Startup.runtimeconfig.json'],
    'macos': ['server/HNMO.Startup.dll', 'web/HNMO.dll', 'server/HNMO.Startup.runtimeconfig.json'],
}


def quiet(fn, *args, **kwargs):
    with redirect_stdout(io.StringIO()), redirect_stderr(io.StringIO()):
        return fn(*args, **kwargs)


def make_key(folder: Path, name: str) -> tuple[Path, Path]:
    key, pub = folder / f'{name}.pem', folder / f'{name}.pub.pem'
    subprocess.run(['openssl', 'genpkey', '-algorithm', 'ed25519', '-out', str(key)], check=True, capture_output=True)
    subprocess.run(['openssl', 'pkey', '-in', str(key), '-pubout', '-out', str(pub)], check=True, capture_output=True)
    return key, pub


def make_package(root: Path, target: str, metadata: bool = True) -> Path:
    folder = root / f'HNMO-{target}'
    loose_server = ['server/HNMO.GameLogic.dll', 'server/Microsoft.Extensions.Logging.dll'] if target in ('portable', 'macos') else []
    files = PROGRAMS[target] + loose_server + [
        'web/wwwroot/js/main.min.js', 'web/wwwroot/index.html', 'Data/packs/a.hpk',
        'start-hnmo.sh', 'Start HNMO.bat', 'launcher/start-hidden.vbs', 'launcher/hnmo-tray.ps1',
        'server/appsettings.json', 'save/hnmo-settings.json',
    ]
    for rel in files:
        (folder / rel).parent.mkdir(parents=True, exist_ok=True)
        (folder / rel).write_bytes(f'bytes of {rel}'.encode())
        if rel in ('start-hnmo.sh', 'server/HNMO.Startup', 'web/HNMO'):
            os.chmod(folder / rel, 0o755)
    meta = None
    if metadata:
        system, arch = bm.platform_of(target)
        meta = {'schemaVersion': 1, 'buildId': f'20261205T010203Z-{SHA[:12]}-1a2b3c4d', 'commitSha': SHA,
                'shortSha': SHA[:12], 'builtAtUtc': '2026-12-05T01:02:03Z', 'dirty': False, 'revisionState': 'clean',
                'source': 'local', 'packageTarget': target, 'platform': system, 'architecture': arch,
                'ciRunId': None, 'ciRunAttempt': None}
    writer.write_outputs(str(folder), '1.0.3', STAMP, meta)
    return folder


@unittest.skipUnless(HAS_OPENSSL, 'openssl is needed')
class SigningTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.root = Path(self.tmp.name)
        self.key, self.pub = make_key(self.root, 'test')
        self.env = {'HNMO_SIGNING_KEY_FILE': str(self.key)}

    def tearDown(self):
        self.tmp.cleanup()

    def sign(self, folder: Path, target: str, **kwargs):
        return quiet(ps.sign_folder, str(folder), target, kwargs.pop('env', self.env), kwargs.pop('official', False),
                     kwargs.pop('trusted', str(self.pub)))

    def verify(self, folder: Path, target: str, keys=None, revoked=None):
        keys = keys or [self.pub.read_bytes()]
        return ps.verify_folder(str(folder), target, keys, revoked)

    # S01, W01 (shape), U02: a signed package verifies; the update manifest lists the integrity files, not itself.
    def test_a_signed_package_verifies(self):
        folder = make_package(self.root, 'win-x64')
        result = self.sign(folder, 'win-x64')
        self.assertEqual(self.verify(folder, 'win-x64')['manifestCount'], result['manifestCount'])
        manifest = json.loads((folder / 'manifest.json').read_text())
        paths = [f['path'] for f in manifest['files']]
        self.assertIn('server/HNMO.integrity.json', paths)
        self.assertIn('server/HNMO.integrity.sig', paths)
        self.assertNotIn('manifest.json', paths)
        self.assertNotIn('manifest.json.sig', paths)
        self.assertEqual(manifest['channel'], 'development')
        self.assertEqual(manifest['buildMetadata']['packageTarget'], 'win-x64')
        sig = json.loads((folder / 'manifest.json.sig').read_text())
        self.assertEqual(sig['keyId'], ps.key_id(self.pub.read_bytes()))
        self.assertEqual(len(base64.b64decode(sig['signature'])), 64)

    # W02/W03: only names that exist in the directory are listed (no extensionless alias on Windows), exact spelling.
    def test_windows_lists_the_real_exe_names_and_no_alias(self):
        folder = make_package(self.root, 'win-x64')
        files = ps.integrity_files(str(folder), 'win-x64')
        self.assertIn('server/HNMO.Startup.exe', files)
        self.assertIn('web/HNMO.exe', files)
        self.assertNotIn('server/HNMO.Startup', files)
        self.assertNotIn('server/HNMO.Startup.dll', files)
        self.assertNotIn('web/HNMO', files)
        self.assertIn('version.json', files)
        self.assertIn('launcher/start-hidden.vbs', files)
        self.assertNotIn('server/Microsoft.Extensions.Logging.dll', files, 'third-party files are covered by manifest.json')
        self.assertNotIn('server/appsettings.json', files, 'host-editable settings are not in the integrity manifest')
        for rel in files:
            self.assertTrue((folder / rel).is_file(), rel)

    def test_unix_targets_list_the_extensionless_programs(self):
        for target in ('linux-x64', 'osx-arm64'):
            folder = make_package(self.root, target)
            files = ps.integrity_files(str(folder), target)
            self.assertIn('server/HNMO.Startup', files)
            self.assertIn('web/HNMO', files)
            self.assertNotIn('server/HNMO.Startup.exe', files)
            self.assertNotIn('server/HNMO.Startup.dll', files)

    # W06: the portable folder has no app hosts; its .dll files and start-up files are listed.
    def test_portable_package_file_set(self):
        folder = make_package(self.root, 'portable')
        files = ps.integrity_files(str(folder), 'portable')
        self.assertIn('server/HNMO.Startup.dll', files)
        self.assertIn('web/HNMO.dll', files)
        self.assertIn('server/HNMO.Startup.runtimeconfig.json', files)
        self.assertFalse(any(f.endswith(('.exe', '/HNMO', '/HNMO.Startup')) for f in files))
        self.sign(folder, 'portable')
        self.verify(folder, 'portable')

    # I7: the macOS package (target "macos", both macOS runtimes) is laid out like the portable one and signs as macos.
    def test_macos_package_file_set(self):
        folder = make_package(self.root, 'macos')
        files = ps.integrity_files(str(folder), 'macos')
        self.assertIn('server/HNMO.Startup.dll', files)
        self.assertIn('web/HNMO.dll', files)
        self.sign(folder, 'macos')
        self.verify(folder, 'macos')
        with self.assertRaises(ps.VerifyError):
            self.verify(folder, 'portable')

    # W05: a missing required program stops signing (no empty or partial manifest).
    def test_a_missing_required_executable_is_refused(self):
        folder = make_package(self.root, 'win-x64')
        (folder / 'web/HNMO.exe').unlink()
        writer.write_outputs(str(folder), '1.0.3', STAMP, json.loads((folder / 'version.json').read_text())['buildMetadata'])
        with self.assertRaises(ps.VerifyError) as e:
            self.sign(folder, 'win-x64')
        self.assertIn('web/HNMO.exe', str(e.exception))
        self.assertFalse((folder / 'server/HNMO.integrity.json').exists())

    def test_single_file_targets_reject_loose_dlls_and_startup_configs(self):
        bad_cases = (
            'server/HNMO.GameLogic.dll',
            'server/Microsoft.Extensions.Logging.dll',
            'server/vi/HNMO.Startup.resources.dll',
            'server/runtimes/win-x64/native/HNMO.Security.Native.dll',
            'server/HNMO.Startup.deps.json',
            'server/HNMO.Startup.runtimeconfig.json',
        )
        for target in ('win-x64', 'linux-x64', 'osx-arm64'):
            for rel in bad_cases:
                with self.subTest(target=target, rel=rel):
                    folder = make_package(self.root / f'{target}_{rel.replace("/", "_")}', target)
                    bad = folder / rel
                    bad.parent.mkdir(parents=True, exist_ok=True)
                    bad.write_bytes(b'loose')
                    with self.assertRaises(ps.VerifyError) as ctx:
                        ps.integrity_files(str(folder), target)
                    self.assertIn(rel, str(ctx.exception))
                    with self.assertRaises(ps.VerifyError):
                        self.sign(folder, target)
                    self.assertFalse((folder / 'server/HNMO.integrity.json').exists())

            # Sign clean folder, then drop loose file post-sign: verify_folder must also fail closed.
            clean = make_package(self.root / f'{target}_verify_post', target)
            self.sign(clean, target)
            (clean / 'server/HNMO.Startup.deps.json').write_bytes(b'{}')
            with self.assertRaises(ps.VerifyError) as ctx:
                self.verify(clean, target)
            self.assertIn('HNMO.Startup.deps.json', str(ctx.exception))

        # Native security library: allowed only at server/HNMO.Security.Native.dll on win-*.
        win = make_package(self.root / 'win_native_ok', 'win-x64')
        (win / 'server/HNMO.Security.Native.dll').write_bytes(b'native-pe')
        self.assertIn('server/HNMO.Security.Native.dll', ps.integrity_files(str(win), 'win-x64'))
        self.sign(win, 'win-x64')
        self.verify(win, 'win-x64')

        for non_win in ('linux-x64', 'osx-arm64'):
            folder = make_package(self.root / f'{non_win}_win_native_bad', non_win)
            (folder / 'server/HNMO.Security.Native.dll').write_bytes(b'native-pe')
            with self.assertRaises(ps.VerifyError) as ctx:
                ps.integrity_files(str(folder), non_win)
            self.assertIn('server/HNMO.Security.Native.dll', str(ctx.exception))

        # Framework-dependent targets still allow loose managed DLLs, satellites, and startup configs.
        for multi in ('portable', 'macos'):
            folder = make_package(self.root / f'{multi}_loose_ok', multi)
            for rel in ('server/vi/HNMO.Startup.resources.dll', 'server/HNMO.Startup.deps.json', 'server/HNMO.Startup.runtimeconfig.json'):
                p = folder / rel
                p.parent.mkdir(parents=True, exist_ok=True)
                p.write_bytes(b'ok')
            files = ps.integrity_files(str(folder), multi)
            self.assertIn('server/HNMO.GameLogic.dll', files)
            self.assertIn('server/vi/HNMO.Startup.resources.dll', files)
            self.assertIn('server/HNMO.Startup.deps.json', files)
            self.assertIn('server/HNMO.Startup.runtimeconfig.json', files)

    # W04: duplicates and case-folding collisions.
    def test_duplicate_and_case_colliding_paths_are_refused(self):
        self.assertEqual(ps.check_unique(['a/b', 'a/b']), ['a/b'])
        with self.assertRaises(ps.VerifyError):
            ps.check_unique(['server/HNMO.Startup.dll', 'server/hnmo.startup.dll'])

    # S02/S03: an official build needs a key, and the authorized one.
    def test_official_without_key_or_with_a_foreign_key_is_refused(self):
        folder = make_package(self.root, 'win-x64')
        with self.assertRaises(ps.PolicyError):
            self.sign(folder, 'win-x64', env={}, official=True, trusted=None)
        with self.assertRaises(ps.PolicyError) as e:
            self.sign(folder, 'win-x64', official=True, trusted=None)  # a disposable key is not the embedded one
        self.assertIn('not the authorized key', str(e.exception))
        with self.assertRaises(ps.PolicyError):
            self.sign(folder, 'win-x64', official=True)  # no test key override for an official build
        self.assertFalse((folder / 'manifest.json.sig').exists())

    def test_a_key_that_is_not_the_named_trusted_key_is_refused(self):
        _, other_pub = make_key(self.root, 'other')
        folder = make_package(self.root, 'win-x64')
        with self.assertRaises(ps.PolicyError):
            self.sign(folder, 'win-x64', trusted=str(other_pub))

    def test_wrong_key_does_not_verify(self):
        _, other_pub = make_key(self.root, 'other')
        folder = make_package(self.root, 'win-x64')
        self.sign(folder, 'win-x64')
        with self.assertRaises(ps.VerifyError):
            self.verify(folder, 'win-x64', keys=[other_pub.read_bytes()])

    # S04 / S08: a changed manifest (a file entry or the build metadata) fails its signature.
    def test_a_modified_manifest_is_refused(self):
        folder = make_package(self.root, 'win-x64')
        self.sign(folder, 'win-x64')
        original = (folder / 'manifest.json').read_bytes()
        for change in (lambda d: d['files'].pop(), lambda d: d['buildMetadata'].update(commitSha='f' * 40),
                       lambda d: d.update(version='1.0.4')):
            doc = json.loads(original)
            change(doc)
            (folder / 'manifest.json').write_bytes(json.dumps(doc, separators=(',', ':')).encode())
            with self.assertRaises(ps.VerifyError):
                self.verify(folder, 'win-x64')
        (folder / 'manifest.json').write_bytes(original + b' ')
        with self.assertRaises(ps.VerifyError):
            self.verify(folder, 'win-x64')

    # S05: a missing signature.
    def test_a_missing_signature_is_refused(self):
        folder = make_package(self.root, 'win-x64')
        self.sign(folder, 'win-x64')
        (folder / 'manifest.json.sig').unlink()
        with self.assertRaises(ps.VerifyError):
            self.verify(folder, 'win-x64')

    # S06 / S07: a changed version.json or program is detected (integrity manifest and update manifest).
    def test_changed_version_json_or_executable_is_detected(self):
        for rel in ('version.json', 'server/HNMO.Startup.exe', 'web/wwwroot/js/main.min.js'):
            folder = make_package(self.root / rel.replace('/', '_'), 'win-x64')
            self.sign(folder, 'win-x64')
            (folder / rel).write_bytes(b'tampered')
            with self.assertRaises(ps.VerifyError) as e:
                self.verify(folder, 'win-x64')
            self.assertIn(rel, str(e.exception))

    # S12: a changed integrity signature.
    def test_a_modified_integrity_signature_is_refused(self):
        folder = make_package(self.root, 'win-x64')
        self.sign(folder, 'win-x64')
        sig = bytearray(base64.b64decode((folder / 'server/HNMO.integrity.sig').read_bytes()))
        sig[0] ^= 1
        (folder / 'server/HNMO.integrity.sig').write_bytes(base64.b64encode(bytes(sig)))
        with self.assertRaises(ps.VerifyError):
            self.verify(folder, 'win-x64')

    # An added file the manifest does not list (the complete authorized file set).
    def test_an_unlisted_file_is_refused(self):
        folder = make_package(self.root, 'win-x64')
        self.sign(folder, 'win-x64')
        (folder / 'web/extra.js').write_text('x')
        with self.assertRaises(ps.VerifyError) as e:
            self.verify(folder, 'win-x64')
        self.assertIn('web/extra.js', str(e.exception))

    # A target mismatch (a Windows manifest checked as Linux).
    def test_a_platform_mismatch_is_refused(self):
        folder = make_package(self.root, 'win-x64')
        self.sign(folder, 'win-x64')
        with self.assertRaises(ps.VerifyError):
            self.verify(folder, 'linux-x64')

    # S11: rotation: any trusted key verifies, an untrusted or revoked one does not.
    def test_rotation_accepts_authorized_keys_only(self):
        new_key, new_pub = make_key(self.root, 'next')
        folder = make_package(self.root, 'win-x64')
        quiet(ps.sign_folder, str(folder), 'win-x64', {'HNMO_SIGNING_KEY_FILE': str(new_key)}, False, str(new_pub))
        both = [self.pub.read_bytes(), new_pub.read_bytes()]
        self.assertEqual(self.verify(folder, 'win-x64', keys=both)['keyId'], ps.key_id(new_pub.read_bytes()))
        with self.assertRaises(ps.VerifyError):
            self.verify(folder, 'win-x64', keys=[self.pub.read_bytes()])
        with self.assertRaises(ps.VerifyError):
            self.verify(folder, 'win-x64', keys=both, revoked={ps.key_id(new_pub.read_bytes())})

    # S10: the key never reaches the folder or stdout, and its temporary copy is gone afterwards.
    def test_no_key_material_is_left_or_printed(self):
        folder = make_package(self.root, 'win-x64')
        pem = self.key.read_text()
        body = ''.join(l for l in pem.splitlines() if not l.startswith('-----'))
        before = set(os.listdir(tempfile.gettempdir()))
        env = dict(os.environ, HNMO_SIGNING_KEY=pem)
        env.pop('HNMO_SIGNING_KEY_FILE', None)
        proc = subprocess.run([sys.executable, str(HERE / 'package-signing.py'), 'sign', '--folder', str(folder),
                               '--target', 'win-x64', '--trusted-public-key', str(self.pub)], env=env,
                              capture_output=True, text=True)
        self.assertEqual(proc.returncode, 0, proc.stderr)
        self.assertNotIn(body, proc.stdout + proc.stderr)
        for path in folder.rglob('*'):
            if path.is_file():
                data = path.read_bytes()
                self.assertNotIn(body.encode(), data, path)
                self.assertNotIn(b'PRIVATE KEY', data, path)
        leftovers = [n for n in set(os.listdir(tempfile.gettempdir())) - before if n.startswith(('hnmo-sign-', 'hnmo-verify-'))]
        self.assertEqual(leftovers, [])

    def test_signing_never_rewrites_version_json(self):
        folder = make_package(self.root, 'win-x64')
        before = (folder / 'version.json').read_bytes()
        self.sign(folder, 'win-x64')
        self.assertEqual((folder / 'version.json').read_bytes(), before)
        integrity = json.loads((folder / 'server/HNMO.integrity.json').read_text())
        self.assertIn('version.json', [f['path'] for f in integrity['files']])

    def test_the_command_line_exit_codes(self):
        folder = make_package(self.root, 'win-x64')
        env = dict(os.environ)
        env.pop('HNMO_SIGNING_KEY', None)
        env.pop('HNMO_SIGNING_KEY_FILE', None)
        run = lambda *a, e=env: subprocess.run([sys.executable, str(HERE / 'package-signing.py'), *a], env=e,
                                                capture_output=True, text=True).returncode
        self.assertEqual(run('sign', '--folder', str(folder), '--target', 'win-x64', '--official'), 3)
        self.assertEqual(run('sign', '--folder', str(folder), '--target', 'win-x64', '--trusted-public-key', str(self.pub),
                             e=dict(env, HNMO_SIGNING_KEY_FILE=str(self.key))), 0)
        self.assertEqual(run('verify', '--folder', str(folder), '--target', 'win-x64', '--public-key', str(self.pub)), 0)
        (folder / 'version.json').write_text('{}')
        self.assertEqual(run('verify', '--folder', str(folder), '--target', 'win-x64', '--public-key', str(self.pub)), 4)


class FakeHub(BaseHTTPRequestHandler):
    """POST /api/release-sign as the developer hub answers it (HMAC check, manifest rules, Ed25519 with its own key).

    server.mode: 'ok' signs with server.key; 'foreign' signs with server.other_key and names its id; 'foreign-same-id'
    signs with server.other_key but names the trusted id; '503' answers {error: busy}. server.calls records the requests.
    """

    def log_message(self, *args):
        pass

    def answer(self, status: int, doc: dict):
        body = json.dumps(doc).encode()
        self.send_response(status)
        self.send_header('Content-Type', 'application/json')
        self.send_header('Content-Length', str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def do_POST(self):
        hub = self.server
        raw = self.rfile.read(int(self.headers.get('Content-Length', '0')))
        if self.path != '/api/release-sign':
            return self.answer(404, {'error': 'not_found'})
        if len(raw) > 8 * 1024 * 1024:
            return self.answer(413, {'error': 'too_large'})
        try:
            req = json.loads(raw)
            payload = base64.b64decode(req['payload'], validate=True)
            tag, kind, stamp, mac = req['tag'], req['kind'], req['timestamp'], req['signature']
        except (ValueError, KeyError, TypeError):
            return self.answer(400, {'error': 'bad_request'})
        hub.calls.append({'kind': kind, 'tag': tag, 'payload': payload})
        message = f'release-sign\n{tag}\n{kind}\n{hashlib.sha256(payload).hexdigest()}\n{stamp}'
        expected = hmac.new(hub.hmac_key, message.encode(), hashlib.sha256).hexdigest()
        if not isinstance(stamp, str) or not hmac.compare_digest(expected, str(mac)):
            return self.answer(401, {'error': 'bad_signature'})
        if kind not in ('integrity', 'manifest', 'pak-manifest'):
            return self.answer(400, {'error': 'bad_kind'})
        if kind == 'pak-manifest' and not payload.startswith(ps.PAK_SIGN_DOMAIN):
            return self.answer(400, {'error': 'no-pak-domain'})
        if kind == 'manifest':
            doc = json.loads(payload)
            if doc.get('version') != tag or doc.get('channel') != 'official':
                return self.answer(400, {'error': 'manifest_not_official'})
        if hub.mode == '503':
            return self.answer(503, {'error': 'signing_unavailable'})
        key, pub = (hub.key, hub.pub) if hub.mode == 'ok' else (hub.other_key, hub.other_pub)
        if hub.mode == 'foreign-same-id':
            pub = hub.pub
        work = Path(hub.work)
        (work / 'msg.bin').write_bytes(payload)
        subprocess.run(['openssl', 'pkeyutl', '-sign', '-inkey', str(key), '-rawin', '-in', str(work / 'msg.bin'),
                        '-out', str(work / 'sig.bin')], check=True, capture_output=True)
        self.answer(200, {'signature': base64.b64encode((work / 'sig.bin').read_bytes()).decode(),
                          'keyId': ps.key_id(pub.read_bytes())})


@unittest.skipUnless(HAS_OPENSSL, 'openssl is needed')
class RemoteSignerTests(unittest.TestCase):
    """--remote-signer against a fake hub on 127.0.0.1 holding a disposable key; the embedded key is pointed at its
    public half for the test (an official build trusts only the embedded key)."""

    HMAC_KEY = 'test-only-publish-key'

    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.root = Path(self.tmp.name)
        self.key, self.pub = make_key(self.root, 'hub')
        self.other_key, self.other_pub = make_key(self.root, 'other')
        self.server = ThreadingHTTPServer(('127.0.0.1', 0), FakeHub)
        self.server.hmac_key = self.HMAC_KEY.encode()
        self.server.key, self.server.pub = self.key, self.pub
        self.server.other_key, self.server.other_pub = self.other_key, self.other_pub
        self.server.mode, self.server.calls, self.server.work = 'ok', [], str(self.root)
        threading.Thread(target=self.server.serve_forever, daemon=True).start()
        self.hub_url = f'http://127.0.0.1:{self.server.server_address[1]}'
        self.saved = ps.EMBEDDED_PUBLIC_KEY, ps.REMOTE_RETRY_WAIT
        ps.EMBEDDED_PUBLIC_KEY, ps.REMOTE_RETRY_WAIT = str(self.pub), 0

    def tearDown(self):
        ps.EMBEDDED_PUBLIC_KEY, ps.REMOTE_RETRY_WAIT = self.saved
        self.stop_hub()
        self.tmp.cleanup()

    def stop_hub(self):
        if self.server is not None:
            self.server.shutdown()
            self.server.server_close()
            self.server = None

    def env(self, **extra):
        return {'HUB_URL': self.hub_url, 'RELEASE_PUBLISH_KEY': self.HMAC_KEY, **extra}

    def sign(self, folder: Path, env=None, official=True, trusted=None, tag=None):
        return quiet(ps.sign_folder, str(folder), 'win-x64', env or self.env(), official, trusted, True, tag)

    def test_remote_sign_and_verify_pass(self):
        folder = make_package(self.root, 'win-x64')
        result = self.sign(folder)
        self.assertEqual(result['keyId'], ps.key_id(self.pub.read_bytes()))
        self.assertEqual(result['channel'], 'official')
        self.assertEqual(ps.verify_folder(str(folder), 'win-x64', [self.pub.read_bytes()])['version'], '1.0.3')
        # Integrity first, then the final manifest.json: the exact bytes now in the folder, with the tag of version.json.
        self.assertEqual([c['kind'] for c in self.server.calls], ['integrity', 'manifest'])
        self.assertEqual({c['tag'] for c in self.server.calls}, {'1.0.3'})
        self.assertEqual(self.server.calls[0]['payload'], (folder / 'server/HNMO.integrity.json').read_bytes())
        self.assertEqual(self.server.calls[1]['payload'], (folder / 'manifest.json').read_bytes())
        self.assertFalse(any(b'PRIVATE KEY' in p.read_bytes() for p in folder.rglob('*') if p.is_file()))

    def test_remote_sign_pak_manifest_pass(self):
        manifest = self.root / 'hnmo.pak.manifest.json'
        manifest.write_bytes(b'{"schemaVersion":1,"format":"HNMOPAK1","entryCount":1,"indexOffset":24,'
                             b'"indexSha256":"' + b'a' * 64 + b'","pakSize":64,"entries":[]}')
        sig = self.root / 'hnmo.pak.manifest.json.sig'
        res = ps.sign_pak(str(manifest), str(sig), self.env(), official=True,
                          trusted=None, remote=True, tag='1.0.7')
        self.assertEqual(res['keyId'], ps.key_id(self.pub.read_bytes()))
        self.assertEqual([c['kind'] for c in self.server.calls], ['pak-manifest'])
        self.assertEqual(self.server.calls[0]['payload'], ps.PAK_SIGN_DOMAIN + manifest.read_bytes())

    def test_the_environment_switch_uses_the_hub_and_trusts_only_the_embedded_key(self):
        folder = make_package(self.root, 'win-x64')
        env = dict(os.environ, **self.env(HNMO_REMOTE_SIGNER='1'))
        env.pop('HNMO_SIGNING_KEY', None)
        env.pop('HNMO_SIGNING_KEY_FILE', None)
        # The script's own embedded key is not the fake hub's key: the signature is refused (exit 3) after one request.
        proc = subprocess.run([sys.executable, str(HERE / 'package-signing.py'), 'sign', '--folder', str(folder),
                               '--target', 'win-x64', '--official', '--tag', '1.0.3'], env=env, capture_output=True,
                              text=True)
        self.assertEqual(proc.returncode, 3, proc.stderr)
        self.assertIn('not the trusted key', proc.stderr)
        self.assertEqual(len(self.server.calls), 1)
        self.assertNotIn(self.HMAC_KEY, proc.stdout + proc.stderr)
        self.assertFalse((folder / 'manifest.json.sig').exists())

    def test_a_bad_hmac_fails(self):
        folder = make_package(self.root, 'win-x64')
        with self.assertRaises(ps.HubError) as e:
            self.sign(folder, env=self.env(RELEASE_PUBLISH_KEY='a-wrong-key'))
        self.assertIn('401', str(e.exception))
        self.assertIn('bad_signature', str(e.exception))
        self.assertEqual(len(self.server.calls), 1, 'a refused request is not retried')
        self.assertFalse((folder / 'manifest.json.sig').exists())
        # The command line prints the hub's error field (exit 5) and never the key.
        env = dict(os.environ, **self.env(RELEASE_PUBLISH_KEY='a-wrong-key'))
        proc = subprocess.run([sys.executable, str(HERE / 'package-signing.py'), 'sign', '--folder', str(folder),
                               '--target', 'win-x64', '--official', '--remote-signer'], env=env, capture_output=True,
                              text=True)
        self.assertEqual(proc.returncode, 5, proc.stderr)
        self.assertIn('bad_signature', proc.stderr)
        self.assertNotIn('a-wrong-key', proc.stdout + proc.stderr)

    def test_a_signature_from_a_different_key_fails(self):
        folder = make_package(self.root, 'win-x64')
        self.server.mode = 'foreign'
        with self.assertRaises(ps.PolicyError) as e:
            self.sign(folder)
        self.assertIn(ps.key_id(self.other_pub.read_bytes()), str(e.exception))
        self.assertFalse((folder / 'manifest.json.sig').exists())
        self.server.mode = 'foreign-same-id'  # the right key id, but the signature is another key's
        with self.assertRaises(ps.VerifyError):
            self.sign(folder)
        self.assertFalse((folder / 'manifest.json.sig').exists())

    def test_a_hub_that_answers_503_fails(self):
        folder = make_package(self.root, 'win-x64')
        self.server.mode = '503'
        with self.assertRaises(ps.HubError) as e:
            self.sign(folder)
        self.assertIn('503', str(e.exception))
        self.assertIn('signing_unavailable', str(e.exception))
        self.assertFalse((folder / 'manifest.json.sig').exists())

    def test_a_network_error_is_retried_twice_then_fails(self):
        folder = make_package(self.root, 'win-x64')
        self.stop_hub()
        with self.assertRaises(ps.HubError) as e:
            self.sign(folder)
        self.assertIn('3 attempts', str(e.exception))

    def test_policy_official_only_matching_tag_and_configuration(self):
        folder = make_package(self.root, 'win-x64')
        with self.assertRaises(ps.PolicyError):
            self.sign(folder, official=False)
        with self.assertRaises(ps.PolicyError):
            self.sign(folder, trusted=str(self.pub))
        with self.assertRaises(ps.PolicyError):
            self.sign(folder, tag='1.0.4')
        with self.assertRaises(ps.PolicyError):
            self.sign(folder, env={'HUB_URL': self.hub_url})
        with self.assertRaises(ps.PolicyError):
            self.sign(folder, env=self.env(HUB_URL='http://hub.example.invalid'))
        self.assertEqual(self.server.calls, [])


@unittest.skipUnless(HAS_GIT, 'git is needed')
class OfficialReleasePolicyTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.repo = Path(self.tmp.name) / 'repo'
        self.repo.mkdir()
        git = lambda *a: subprocess.run(['git', '-C', str(self.repo), *a], check=True, capture_output=True)
        git('init', '-q')
        git('config', 'user.email', 'test@example.invalid')
        git('config', 'user.name', 'test')
        (self.repo / 'VERSION').write_text('1.0.3\n')
        (self.repo / 'client/src/bin/Data').mkdir(parents=True)
        (self.repo / 'client/src/bin/Data/a.txt').write_text('a')
        (self.repo / '.gitignore').write_text('client/src/bin/Data/*.local\nclient/web/public/js/\n')
        git('add', '-A')
        git('commit', '-q', '-m', 'init')
        self.git = git

    def tearDown(self):
        self.tmp.cleanup()

    def precheck(self, **env):
        return quiet(bm.precheck, str(self.repo), 'win-x64', [], env)

    # D01: a clean official checkout passes.
    def test_a_clean_official_checkout_passes(self):
        self.assertTrue(self.precheck(HNMO_OFFICIAL_RELEASE='1')['release'])

    # D02 / D04-like: the dirty override never applies to an official release.
    def test_dirty_official_build_fails_even_with_the_override(self):
        (self.repo / 'VERSION').write_text('1.0.4\n')
        with self.assertRaises(bm.PolicyError):
            self.precheck(HNMO_OFFICIAL_RELEASE='1', HNMO_ALLOW_DIRTY_BUILD='1')
        self.assertTrue(self.precheck(HNMO_ALLOW_DIRTY_BUILD='1')['pre_dirty'], 'a local build may opt in')

    # D03: an untracked build input stops an official build.
    def test_an_untracked_input_stops_an_official_build(self):
        (self.repo / 'client/new.cs').write_text('x')
        with self.assertRaises(bm.PolicyError):
            self.precheck(HNMO_OFFICIAL_RELEASE='1')

    # D03: a git-ignored file in a folder the package copies stops a release build; a local build lists it.
    def test_an_ignored_file_in_a_copied_folder_stops_a_release_build(self):
        (self.repo / 'client/src/bin/Data/extra.local').write_text('x')
        with self.assertRaises(bm.PolicyError) as e:
            self.precheck(HNMO_OFFICIAL_RELEASE='1')
        self.assertIn('extra.local', str(e.exception))
        with self.assertRaises(bm.PolicyError):
            self.precheck(GITHUB_ACTIONS='true', GITHUB_RUN_ID='1', GITHUB_RUN_ATTEMPT='1')
        self.assertFalse(self.precheck()['pre_dirty'], 'a local build is not dirty because of it')

    # D09: the rebuilt web client output and CI downloads at the root do not count.
    def test_rebuilt_output_and_root_downloads_do_not_count(self):
        (self.repo / 'client/web/public/js').mkdir(parents=True)
        (self.repo / 'client/web/public/js/main.js').write_text('built')
        (self.repo / 'pg.zip').write_text('download')
        self.assertFalse(self.precheck(HNMO_OFFICIAL_RELEASE='1')['pre_dirty'])

    # D07: no git: an official build fails.
    def test_official_build_without_git_fails(self):
        plain = Path(self.tmp.name) / 'plain'
        plain.mkdir()
        with self.assertRaises(bm.PolicyError):
            quiet(bm.precheck, str(plain), 'win-x64', [], {'HNMO_OFFICIAL_RELEASE': '1'})


class NativeLibraryManifestTests(unittest.TestCase):
    def test_linux_macos_and_portable_include_native_libraries_in_integrity_files(self):
        import importlib.util
        spec = importlib.util.spec_from_file_location('pkg_signing_mod', os.path.join(os.path.dirname(__file__), 'package-signing.py'))
        ps = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(ps)

        cases = [
            ('linux-x64', ['server/libHNMO.Security.Native.so']),
            ('osx-arm64', ['server/libHNMO.Security.Native.dylib']),
            ('portable', [
                'server/runtimes/win-x64/native/HNMO.Security.Native.dll',
                'server/runtimes/linux-x64/native/libHNMO.Security.Native.so',
                'server/runtimes/osx-arm64/native/libHNMO.Security.Native.dylib',
            ]),
            ('macos', [
                'server/runtimes/osx-x64/native/libHNMO.Security.Native.dylib',
                'server/runtimes/osx-arm64/native/libHNMO.Security.Native.dylib',
            ]),
        ]
        for target, expected_native in cases:
            with self.subTest(target=target), tempfile.TemporaryDirectory() as tmp:
                for rel in ps.required_files(target) + ['web/wwwroot/js/main.min.js', 'version.json'] + expected_native:
                    full = os.path.join(tmp, rel)
                    os.makedirs(os.path.dirname(full), exist_ok=True)
                    with open(full, 'wb') as f:
                        f.write(b'{"version":"1.0.8","build":"HNMO-x-20261217"}' if rel == 'version.json' else b'stub-' + rel.encode('ascii'))
                files = ps.integrity_files(tmp, target)
                for rel in expected_native:
                    self.assertIn(rel, files, f'{target} integrity manifest must include {rel}')


class HubLayoutTests(unittest.TestCase):
    """hub-check: a package whose file lists the hub would refuse to sign fails while it is built, not in the release."""

    PORTABLE = ['server/HNMO.Startup.dll', 'server/HNMO.GameLogic.dll', 'server/HNMO.Integrity.dll', 'server/HNMO.GameServer.dll',
                'server/HNMO.Persistence.dll', 'web/HNMO.dll']
    LAYOUTS = {
        'portable': PORTABLE,
        'macos': PORTABLE,
        'win-x64': ['server/HNMO.Startup.exe', 'server/HNMO.Security.Native.dll', 'web/HNMO.exe'],
        'linux-x64': ['server/HNMO.Startup', 'server/libHNMO.Security.Native.so', 'web/HNMO'],
        'linux-arm64': ['server/HNMO.Startup', 'server/libHNMO.Security.Native.so', 'web/HNMO'],
    }

    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.addCleanup(self.tmp.cleanup)

    def check(self, target: str, files: list[str]) -> tuple[int, str]:
        folder = Path(self.tmp.name) / 'HNMO'
        shutil.rmtree(folder, ignore_errors=True)
        for rel in [*files, 'version.json', 'web/wwwroot/js/main.min.js']:
            path = folder / rel
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_text(rel)
        writer.write_outputs(str(folder), '1.0.9', STAMP, None)
        err = io.StringIO()
        with redirect_stdout(io.StringIO()), redirect_stderr(err):
            code = ps.main(['hub-check', '--folder', str(folder), '--target', target])
        return code, err.getvalue()

    def test_every_released_package_is_accepted(self):
        for target, files in self.LAYOUTS.items():
            with self.subTest(target):
                self.assertEqual((0, ''), self.check(target, files))

    def test_a_missing_file_of_the_layout_is_refused_by_name(self):
        for target, files in self.LAYOUTS.items():
            for left in files:
                with self.subTest(target=target, left=left):
                    code, err = self.check(target, [f for f in files if f != left])
                    self.assertEqual(4, code)
                    self.assertIn(left, err)

    def test_a_path_the_hub_refuses_fails(self):
        code, err = self.check('linux-x64', [*self.LAYOUTS['linux-x64'], 'web/wwwroot/a:b.js'])
        self.assertEqual(4, code)
        self.assertIn('a:b.js', err)
        code, _ = self.check('linux-x64', [*self.LAYOUTS['linux-x64'], 'web/wwwroot/A.js', 'web/wwwroot/a.js'])
        self.assertEqual(4, code)


@unittest.skipUnless(HAS_OPENSSL, 'openssl is needed')
class CreditAllowlistTests(unittest.TestCase):
    PUBLIC_CREDIT_HTML = (
        'home.html', 'index.html', 'account.html', 'topup.html', 'information.html',
        'guide.html', 'calculator.html', 'tracker.html', 'jewel-history.html', 'pvp-history.html',
    )

    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.root = Path(self.tmp.name)
        self.key, self.pub = make_key(self.root, 'credit')

    def tearDown(self):
        self.tmp.cleanup()

    def _build_full_package(self, target: str) -> Path:
        folder = make_package(self.root / f'pkg_{target}', target)
        loose_server_files = [
            'server/HNMO.Web.AdminPanel.dll',
            'server/HNMO.Network.dll',
            'server/HNMO.Startup.runtimeconfig.json',
            'server/vi/HNMO.Web.AdminPanel.resources.dll',
            'server/de/HNMO.Startup.resources.dll',
            'server/zh-CN/HNMO.GameLogic.resources.dll',
        ] if target in ('portable', 'macos') else []
        native_server_files = (
            ['server/HNMO.Security.Native.dll'] if target.startswith('win-')
            else ['server/libHNMO.Security.Native.so'] if target.startswith('linux-')
            else []
        )
        extra_files = loose_server_files + native_server_files + [
            'server/wwwroot/_content/HNMO.Web.AdminPanel/HNMO.Web.AdminPanel.styles.css',
            'server/wwwroot/HNMO.Startup.styles.css',
            'server/wwwroot/_content/HNMO.Web.ItemEditor/img/items.zip',
            'launcher/Start HNMO.exe',
            'launcher/Start HNMO.dll',
            'launcher/vi/Start HNMO.resources.dll',
            'launcher/pt-BR/Start HNMO.resources.dll',
            'web/wwwroot/website-shell.css',
            'web/wwwroot/website-themes.css',
            'web/wwwroot/home.css',
            'web/wwwroot/account-profile-preview.html',
            'web/wwwroot/images/custom-banner.png',
            'web/wwwroot/js/websiteThemeEntry.min.js',
            'web/wwwroot/js/calculator.min.js',
            'web/wwwroot/js/chunk-ABCD1234.js',
            'web/appsettings.json',
            'server/ConnectionSettings.xml',
            'logs/server.log',
            'save/custom-theme.css',
            'save/brand.json',
            'save/custom-page.html',
        ]
        for html in self.PUBLIC_CREDIT_HTML:
            extra_files.append(f'web/wwwroot/{html}')
        for rel in extra_files:
            path = folder / rel
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_bytes(f'content:{rel}'.encode('utf-8'))
        meta = json.loads((folder / 'version.json').read_text(encoding='utf-8'))['buildMetadata']
        writer.write_outputs(str(folder), '1.0.8', STAMP, meta)
        return folder

    def test_exact_credit_allowlist_tags_credit_and_excludes_host_content(self):
        for target, web_bin, credit_extra, non_credit_extra in (
            ('portable', 'web/HNMO.dll', (
                'server/HNMO.Web.AdminPanel.dll',
                'server/vi/HNMO.Web.AdminPanel.resources.dll',
                'server/de/HNMO.Startup.resources.dll',
                'server/zh-CN/HNMO.GameLogic.resources.dll',
            ), (
                'server/HNMO.Startup.dll',
                'server/HNMO.GameLogic.dll',
                'server/HNMO.Network.dll',
                'server/HNMO.Startup.runtimeconfig.json',
            )),
            ('win-x64', 'web/HNMO.exe', ('server/HNMO.Startup.exe',), ('server/HNMO.Security.Native.dll',)),
            ('linux-x64', 'web/HNMO', ('server/HNMO.Startup',), ('server/libHNMO.Security.Native.so',)),
        ):
            with self.subTest(target=target):
                folder = self._build_full_package(target)
                quiet(ps.sign_folder, str(folder), target,
                      {'HNMO_SIGNING_KEY_FILE': str(self.key)},
                      official=False, trusted=str(self.pub))
                doc = json.loads((folder / 'server/HNMO.integrity.json').read_text(encoding='utf-8'))
                by_path = {entry['path']: entry for entry in doc['files']}

                expected_credit = {
                    'server/wwwroot/_content/HNMO.Web.AdminPanel/HNMO.Web.AdminPanel.styles.css',
                    'server/wwwroot/HNMO.Startup.styles.css',
                    web_bin,
                    'launcher/Start HNMO.exe',
                    'launcher/Start HNMO.dll',
                    'launcher/vi/Start HNMO.resources.dll',
                    'launcher/pt-BR/Start HNMO.resources.dll',
                    'web/wwwroot/website-shell.css',
                    'web/wwwroot/website-themes.css',
                    'web/wwwroot/js/main.min.js',
                    'web/wwwroot/js/websiteThemeEntry.min.js',
                    'web/wwwroot/js/calculator.min.js',
                    'web/wwwroot/js/chunk-ABCD1234.js',
                    *(f'web/wwwroot/{h}' for h in self.PUBLIC_CREDIT_HTML),
                    *credit_extra,
                }
                for rel in sorted(expected_credit):
                    self.assertIn(rel, by_path, f'missing credit entry {rel}')
                    self.assertEqual(by_path[rel].get('role'), 'credit', f'expected role=credit for {rel}')

                expected_non_credit = {
                    'launcher/hnmo-tray.ps1',
                    'launcher/start-hidden.vbs',
                    'start-hnmo.sh',
                    'Start HNMO.bat',
                    'version.json',
                    *non_credit_extra,
                }
                for rel in sorted(expected_non_credit):
                    self.assertIn(rel, by_path, f'missing security entry {rel}')
                    self.assertNotIn('role', by_path[rel], f'non-credit file {rel} must not have credit role')

                if target != 'portable':
                    for forbidden in (
                        'server/HNMO.Startup.dll',
                        'server/HNMO.GameLogic.dll',
                        'server/HNMO.Web.AdminPanel.dll',
                        'server/HNMO.Network.dll',
                        'server/HNMO.Startup.runtimeconfig.json',
                    ):
                        self.assertNotIn(forbidden, by_path)

                excluded = (
                    'save/hnmo-settings.json',
                    'save/custom-theme.css',
                    'save/brand.json',
                    'save/custom-page.html',
                    'logs/server.log',
                    'server/appsettings.json',
                    'web/appsettings.json',
                    'server/ConnectionSettings.xml',
                    'web/wwwroot/account-profile-preview.html',
                    'web/wwwroot/images/custom-banner.png',
                    'web/wwwroot/home.css',
                    'server/wwwroot/_content/HNMO.Web.ItemEditor/img/items.zip',
                    'server/Microsoft.Extensions.Logging.dll',
                )
                for rel in excluded:
                    self.assertNotIn(rel, by_path, f'excluded path {rel} must not be in HNMO.integrity.json')

    def test_save_host_theme_edits_pass_while_website_themes_css_or_chunks_fail(self):
        folder = self._build_full_package('portable')
        quiet(ps.sign_folder, str(folder), 'portable',
              {'HNMO_SIGNING_KEY_FILE': str(self.key)},
              official=False, trusted=str(self.pub))

        # Host custom theme/colors/news/custom CSS in save/ stay unsigned and verify cleanly.
        (folder / 'save/hnmo-settings.json').write_text('{"WebsiteTheme":"obsidian","Brand":"#123456"}', encoding='utf-8')
        (folder / 'save/custom-theme.css').write_text(':root { --host-accent: gold; }', encoding='utf-8')
        (folder / 'save/host-news.json').write_text('{"items":["Event"]}', encoding='utf-8')
        res = ps.verify_folder(str(folder), 'portable', [self.pub.read_bytes()])
        self.assertEqual(res['version'], '1.0.8')

        for tampered in (
            'web/wwwroot/website-themes.css',
            'web/wwwroot/js/chunk-ABCD1234.js',
            'server/vi/HNMO.Web.AdminPanel.resources.dll',
            'server/wwwroot/_content/HNMO.Web.AdminPanel/HNMO.Web.AdminPanel.styles.css',
        ):
            target_file = folder / tampered
            original = target_file.read_bytes()
            target_file.write_bytes(original + b'\n/* tampered */')
            try:
                with self.assertRaises(ps.VerifyError) as ctx:
                    ps.verify_folder(str(folder), 'portable', [self.pub.read_bytes()])
                self.assertIn(tampered, str(ctx.exception))
                self.assertIn('does not match HNMO.integrity.json', str(ctx.exception))
            finally:
                target_file.write_bytes(original)

    def test_stamped_index_html_and_split_chunks_are_signed_together(self):
        folder = self._build_full_package('portable')
        index = folder / 'web/wwwroot/index.html'
        index.write_bytes(index.read_bytes() + b'\n<!-- HNMO-STAMP -->\n')
        quiet(ps.sign_folder, str(folder), 'portable',
              {'HNMO_SIGNING_KEY_FILE': str(self.key)},
              official=False, trusted=str(self.pub))
        res = ps.verify_folder(str(folder), 'portable', [self.pub.read_bytes()])
        self.assertEqual(res['version'], '1.0.8')
        index.write_bytes(index.read_bytes() + b'<!-- post-sign tamper -->')
        with self.assertRaises(ps.VerifyError) as ctx:
            ps.verify_folder(str(folder), 'portable', [self.pub.read_bytes()])
        self.assertIn('web/wwwroot/index.html', str(ctx.exception))
        self.assertIn('does not match HNMO.integrity.json', str(ctx.exception))

    def test_legacy_integrity_manifest_without_role_still_verifies(self):
        folder = make_package(self.root / 'legacy_roleless', 'portable')
        files = ['server/HNMO.Startup.dll', 'web/HNMO.dll', 'web/wwwroot/js/main.min.js', 'version.json']
        entries = [{'path': rel, 'sha256': ps.sha256_file(str(folder / rel))} for rel in sorted(files)]
        payload = json.dumps({
            'projectId': 'test',
            'buildStamp': STAMP,
            'created': '2026-12-17T00:00:00Z',
            'algorithm': 'SHA-256',
            'files': entries,
        }, indent=2).encode('utf-8')
        (folder / ps.INTEGRITY_JSON).write_bytes(payload)
        sig = ps.SigningKey({'HNMO_SIGNING_KEY_FILE': str(self.key)}).__enter__().sign(payload)
        (folder / ps.INTEGRITY_SIG).write_bytes(base64.b64encode(sig))
        meta = json.loads((folder / 'version.json').read_text(encoding='utf-8'))['buildMetadata']
        writer.write_outputs(str(folder), '1.0.3', STAMP, meta, channel='development')
        manifest_sig = ps.signature_file_bytes(
            ps.SigningKey({'HNMO_SIGNING_KEY_FILE': str(self.key)}).__enter__().sign((folder / ps.MANIFEST).read_bytes()),
            self.pub.read_bytes(),
        )
        (folder / ps.MANIFEST_SIG).write_bytes(manifest_sig)
        res = ps.verify_folder(str(folder), 'portable', [self.pub.read_bytes()])
        self.assertEqual(res['version'], '1.0.3')


if __name__ == '__main__':
    unittest.main(verbosity=1)
