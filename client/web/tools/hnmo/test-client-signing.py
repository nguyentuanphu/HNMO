#!/usr/bin/env python3
"""T01-T12 crypto tests for HNMO-client.zip Ed25519 signing (ephemeral test key only)."""
from __future__ import annotations

import hashlib
import hmac
import importlib.util
import json
import os
import shutil
import subprocess
import sys
import tempfile
import threading
import time
import unittest
import urllib.parse
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

HERE = os.path.dirname(os.path.abspath(__file__))
TOOLS = os.path.dirname(HERE)
SIGNING_PY = os.path.join(TOOLS, 'package-signing.py')

spec = importlib.util.spec_from_file_location('package_signing', SIGNING_PY)
ps = importlib.util.module_from_spec(spec)
spec.loader.exec_module(ps)


def gen_keypair(work: str, name: str = 'k1') -> tuple[str, str, bytes]:
    priv = os.path.join(work, f'{name}.pem')
    pub = os.path.join(work, f'{name}.pub.pem')
    subprocess.run([ps.openssl(), 'genpkey', '-algorithm', 'Ed25519', '-out', priv], check=True)
    subprocess.run([ps.openssl(), 'pkey', '-in', priv, '-pubout', '-out', pub], check=True)
    with open(pub, 'rb') as f:
        return priv, pub, f.read()


class ClientSigningTests(unittest.TestCase):
    def setUp(self) -> None:
        self.tmp = tempfile.mkdtemp(prefix='hnmo-j8-t-')
        self.priv1, self.pub1_path, self.pub1 = gen_keypair(self.tmp, 'k1')
        self.priv2, self.pub2_path, self.pub2 = gen_keypair(self.tmp, 'k2')
        self.zip_path = os.path.join(self.tmp, 'HNMO-client.zip')
        with open(self.zip_path, 'wb') as f:
            f.write(b'PK\x03\x04fake-client-zip-payload-1.0.6')
        self.manifest = os.path.join(self.tmp, 'HNMO-client.manifest.json')
        self.sig = os.path.join(self.tmp, 'HNMO-client.manifest.json.sig')
        self.env1 = {'HNMO_SIGNING_KEY_FILE': self.priv1}

    def tearDown(self) -> None:
        shutil.rmtree(self.tmp, ignore_errors=True)

    def _sign(self, version: str = '1.0.6', commit: str = 'abc1234') -> dict:
        return ps.sign_client(
            self.zip_path, version, commit, self.manifest, self.sig,
            self.env1, official=False, trusted=self.pub1_path,
        )

    def test_t01_sign_client_writes_expected_manifest_schema(self) -> None:
        res = self._sign()
        doc = json.loads(open(self.manifest, encoding='utf-8').read())
        self.assertEqual(doc['artifactType'], 'hnmo-desktop-client')
        self.assertEqual(doc['file'], 'HNMO-client.zip')
        self.assertEqual(doc['platform'], 'windows')
        self.assertEqual(doc['arch'], 'x64')
        self.assertEqual(doc['version'], '1.0.6')
        self.assertEqual(doc['commit'], 'abc1234')
        self.assertEqual(doc['size'], os.path.getsize(self.zip_path))
        self.assertEqual(doc['sha256'], ps.sha256_file(self.zip_path))
        self.assertEqual(doc['keyId'], ps.key_id(self.pub1))
        self.assertEqual(res['keyId'], doc['keyId'])

    def test_t02_verify_client_succeeds_with_matching_public_key(self) -> None:
        self._sign()
        res = ps.verify_client(self.zip_path, self.manifest, self.sig, [self.pub1], expected_version='1.0.6')
        self.assertEqual(res['version'], '1.0.6')

    def test_t03_tampered_zip_fails_verify(self) -> None:
        self._sign()
        with open(self.zip_path, 'ab') as f:
            f.write(b'X')
        with self.assertRaises(ps.VerifyError):
            ps.verify_client(self.zip_path, self.manifest, self.sig, [self.pub1])

    def test_t04_tampered_manifest_fails_verify(self) -> None:
        self._sign()
        with open(self.manifest, 'rb') as f:
            raw = f.read().replace(b'1.0.6', b'1.0.7')
        with open(self.manifest, 'wb') as f:
            f.write(raw)
        with self.assertRaises(ps.VerifyError):
            ps.verify_client(self.zip_path, self.manifest, self.sig, [self.pub1])

    def test_t05_tampered_sig_fails_verify(self) -> None:
        self._sign()
        with open(self.sig, encoding='utf-8') as f:
            sig_doc = json.load(f)
        sig_doc['signature'] = 'A' * 86 + '=='
        with open(self.sig, 'w', encoding='utf-8') as f:
            json.dump(sig_doc, f)
        with self.assertRaises(ps.VerifyError):
            ps.verify_client(self.zip_path, self.manifest, self.sig, [self.pub1])

    def test_t06_wrong_public_key_fails_verify(self) -> None:
        self._sign()
        with self.assertRaises(ps.VerifyError):
            ps.verify_client(self.zip_path, self.manifest, self.sig, [self.pub2])

    def test_t07_revoked_key_id_fails_verify(self) -> None:
        self._sign()
        kid = ps.key_id(self.pub1)
        with self.assertRaises(ps.VerifyError):
            ps.verify_client(self.zip_path, self.manifest, self.sig, [self.pub1], revoked={kid})

    def test_t08_server_update_manifest_signature_does_not_verify_as_client_manifest(self) -> None:
        # Even if a server-update manifest is spoofed with client fields and signed WITHOUT CLIENT_SIGN_DOMAIN,
        # verify_client must reject it (cryptographic domain separation + artifactType).
        fake_raw = ps.build_client_manifest(self.zip_path, '1.0.6', 'abc1234', ps.key_id(self.pub1))
        with ps.SigningKey(self.env1) as k:
            raw_sig = k.sign(fake_raw)  # signed as plain manifest without HNMO-CLIENT-MANIFEST-V1\n
        with open(self.manifest, 'wb') as f:
            f.write(fake_raw)
        with open(self.sig, 'wb') as f:
            f.write(ps.signature_file_bytes(raw_sig, self.pub1))
        with self.assertRaises(ps.VerifyError):
            ps.verify_client(self.zip_path, self.manifest, self.sig, [self.pub1])

    def test_t09_client_manifest_signature_does_not_verify_as_raw_manifest(self) -> None:
        self._sign()
        with open(self.manifest, 'rb') as f:
            manifest_bytes = f.read()
        with open(self.sig, 'rb') as f:
            _, raw_sig = ps.parse_signature_file(f.read())
        self.assertFalse(ps.verify_signature(manifest_bytes, raw_sig, self.pub1))

    def test_t10_manifest_key_id_mismatch_rejected(self) -> None:
        manifest_bytes = ps.build_client_manifest(self.zip_path, '1.0.6', 'abc1234', ps.key_id(self.pub2))
        with ps.SigningKey(self.env1) as k:
            raw_sig = k.sign(ps.CLIENT_SIGN_DOMAIN + manifest_bytes)
        with open(self.manifest, 'wb') as f:
            f.write(manifest_bytes)
        with open(self.sig, 'wb') as f:
            f.write(ps.signature_file_bytes(raw_sig, self.pub1))
        with self.assertRaises(ps.VerifyError):
            ps.verify_client(self.zip_path, self.manifest, self.sig, [self.pub1])

    def test_t11_official_without_authorized_key_fails_policy(self) -> None:
        rc = ps.main(['sign-client', '--zip', self.zip_path, '--version', '1.0.6', '--official'])
        self.assertEqual(rc, 3)

    def test_t12_remote_signer_sends_client_manifest_kind_and_domain_payload(self) -> None:
        seen: list[dict] = []
        hmac_key = 'test-hmac-key'
        priv1 = self.priv1
        pub1 = self.pub1

        class H(BaseHTTPRequestHandler):
            def log_message(self, *a):
                pass

            def do_POST(self):
                req = json.loads(self.rfile.read(int(self.headers['Content-Length'])))
                seen.append(req)
                msg = '\n'.join(('release-sign', req['tag'], req['kind'],
                                 hashlib.sha256(ps.base64.b64decode(req['payload'])).hexdigest(), req['timestamp']))
                want = hmac.new(hmac_key.encode(), msg.encode(), hashlib.sha256).hexdigest()
                if not hmac.compare_digest(want, req['signature']):
                    self.send_response(403)
                    self.end_headers()
                    return
                with ps.SigningKey({'HNMO_SIGNING_KEY_FILE': priv1}) as k:
                    sig = k.sign(ps.base64.b64decode(req['payload']))
                body = json.dumps({'keyId': ps.key_id(pub1), 'signature': ps.base64.b64encode(sig).decode()}).encode()
                self.send_response(200)
                self.send_header('Content-Type', 'application/json')
                self.send_header('Content-Length', str(len(body)))
                self.end_headers()
                self.wfile.write(body)

        srv = ThreadingHTTPServer(('127.0.0.1', 0), H)
        t = threading.Thread(target=srv.serve_forever, daemon=True)
        t.start()
        try:
            signer = ps.RemoteSigner({'HUB_URL': f'http://127.0.0.1:{srv.server_address[1]}',
                                      'RELEASE_PUBLISH_KEY': hmac_key}, '1.0.6', pub1)
            mbytes = ps.build_client_manifest(self.zip_path, '1.0.6', 'abc1234', ps.key_id(pub1))
            raw_sig = signer.sign('client-manifest', ps.CLIENT_SIGN_DOMAIN + mbytes)
            with open(self.manifest, 'wb') as f:
                f.write(mbytes)
            with open(self.sig, 'wb') as f:
                f.write(ps.signature_file_bytes(raw_sig, pub1))
            ps.verify_client(self.zip_path, self.manifest, self.sig, [pub1], expected_version='1.0.6')
            self.assertEqual(seen[0]['kind'], 'client-manifest')
            self.assertTrue(ps.base64.b64decode(seen[0]['payload']).startswith(ps.CLIENT_SIGN_DOMAIN))
        finally:
            srv.shutdown()
            srv.server_close()


class ClientIntegrityManifestTests(unittest.TestCase):
    def setUp(self) -> None:
        self.tmp = tempfile.mkdtemp(prefix='hnmo-ci-t-')
        self.priv1, self.pub1_path, self.pub1 = gen_keypair(self.tmp, 'k1')
        self.priv2, self.pub2_path, self.pub2 = gen_keypair(self.tmp, 'k2')
        self.client_dir = os.path.join(self.tmp, 'HNMO-client')
        for rel, body in (
            ('HNMO.exe', b'launcher-exe-bytes'),
            ('game/HNMO-game.exe', b'game-exe-bytes'),
            *((path, b'HNMOPAK1' + path.encode()) for path in ps.CLIENT_PAK_FILES if path.endswith('.pak')),
            ('Data/hnmo.pak.manifest.json', b'{"schemaVersion":1,"format":"HNMOPAK1"}'),
            ('Data/hnmo.pak.manifest.json.sig', b'{"schemaVersion":1,"algorithm":"Ed25519","keyId":"0000000000000000","signature":"AAAA"}'),
            ('README.txt', b'HNMO readme'),
            ('version.txt', b'1.0.8\n'),
            ('licenses/DejaVuSans-LICENSE', b'license-bytes'),
            ('config.ini', b'[LOGIN]\nVersion=1.00.00\n'),
            ('hnmo-server.json', b'{"host":"example"}'),
        ):
            full = os.path.join(self.client_dir, rel)
            os.makedirs(os.path.dirname(full), exist_ok=True)
            with open(full, 'wb') as f:
                f.write(body)
        self.env1 = {'HNMO_SIGNING_KEY_FILE': self.priv1}

    def tearDown(self) -> None:
        shutil.rmtree(self.tmp, ignore_errors=True)

    def test_sign_and_verify_client_integrity_with_domain_prefix_and_credit_roles(self) -> None:
        res = ps.sign_client_integrity(
            self.client_dir, '1.0.8', 'abc1234', self.env1, official=False, trusted=self.pub1_path,
        )
        self.assertEqual(res['keyId'], ps.key_id(self.pub1))
        manifest_path = os.path.join(self.client_dir, 'Data', 'hnmo.client.integrity.json')
        sig_path = manifest_path + '.sig'
        with open(manifest_path, encoding='utf-8') as f:
            doc = json.loads(f.read())
        self.assertEqual(doc['artifactType'], 'hnmo-desktop-client-integrity')
        self.assertEqual(doc['version'], '1.0.8')
        by_path = {e['path']: e for e in doc['files']}
        for credit_path in (
            'HNMO.exe',
            'game/HNMO-game.exe',
            *ps.CLIENT_PAK_FILES,
        ):
            self.assertIn(credit_path, by_path)
            self.assertEqual(by_path[credit_path].get('role'), 'credit')
        self.assertIn('README.txt', by_path)
        self.assertIn('licenses/DejaVuSans-LICENSE', by_path)
        self.assertNotIn('config.ini', by_path)
        self.assertNotIn('hnmo-server.json', by_path)

        # Config edits by user must still verify cleanly; exe/pak/README tamper must fail.
        with open(os.path.join(self.client_dir, 'config.ini'), 'wb') as f:
            f.write(b'[LOGIN]\nWindowMode=1\n')
        ps.verify_client_integrity(self.client_dir, [self.pub1], expected_version='1.0.8')

        # Raw signature without HNMO-CLIENT-INTEGRITY-V1\n domain prefix must fail.
        with open(manifest_path, 'rb') as f:
            raw_manifest = f.read()
        with open(sig_path, 'rb') as f:
            _, sig_bytes = ps.parse_signature_file(f.read())
        self.assertFalse(ps.verify_signature(raw_manifest, sig_bytes, self.pub1))
        self.assertTrue(ps.verify_signature(ps.CLIENT_INTEGRITY_SIGN_DOMAIN + raw_manifest, sig_bytes, self.pub1))

        # Tampering HNMO-game.exe fails verification.
        with open(os.path.join(self.client_dir, 'game', 'HNMO-game.exe'), 'wb') as f:
            f.write(b'tampered-game-exe')
        with self.assertRaises(ps.VerifyError):
            ps.verify_client_integrity(self.client_dir, [self.pub1], expected_version='1.0.8')

    def test_client_integrity_needs_every_pack(self) -> None:
        for rel in ps.CLIENT_PAK_FILES:
            full = os.path.join(self.client_dir, rel)
            os.rename(full, full + '.away')
            with self.assertRaises(ps.VerifyError, msg=rel):
                ps.sign_client_integrity(
                    self.client_dir, '1.0.8', 'abc1234', self.env1, official=False, trusted=self.pub1_path,
                )
            os.rename(full + '.away', full)

    def test_client_integrity_rejects_loose_fonts_and_icons(self) -> None:
        for rel in ('fonts/arial.ttf', 'HNMOIcon.png', 'HNMO.ico'):
            full = os.path.join(self.client_dir, rel)
            os.makedirs(os.path.dirname(full), exist_ok=True)
            with open(full, 'wb') as f:
                f.write(b'bad')
            with self.assertRaises(ps.VerifyError):
                ps.client_integrity_files(self.client_dir)
            os.remove(full)

    def test_macos_layout_names_the_game_bundle_and_not_the_windows_programs(self) -> None:
        resources = os.path.join(self.tmp, 'HNMO.app', 'Contents', 'Resources')
        shutil.copytree(os.path.join(self.client_dir, 'Data'), os.path.join(resources, 'Data'))
        game = os.path.join(resources, 'HNMO-game.app', 'Contents', 'MacOS', 'Main')
        # Without the game program there is nothing to sign.
        with self.assertRaises(ps.VerifyError):
            ps.sign_client_integrity(resources, '1.0.8', 'abc1234', self.env1, official=False,
                                     trusted=self.pub1_path, platform='macos')
        os.makedirs(os.path.dirname(game))
        with open(game, 'wb') as f:
            f.write(b'game-program')
        ps.sign_client_integrity(resources, '1.0.8', 'abc1234', self.env1, official=False,
                                 trusted=self.pub1_path, platform='macos')
        with open(os.path.join(resources, 'Data', 'hnmo.client.integrity.json'), encoding='utf-8') as f:
            by_path = {e['path']: e for e in json.load(f)['files']}
        self.assertEqual(by_path['HNMO-game.app/Contents/MacOS/Main'].get('role'), 'credit')
        self.assertFalse(any(path.endswith('.exe') for path in by_path))
        ps.verify_client_integrity(resources, [self.pub1], expected_version='1.0.8', platform='macos')
        # A macOS list is not a Windows list.
        with self.assertRaises(ps.VerifyError):
            ps.verify_client_integrity(resources, [self.pub1], expected_version='1.0.8')
        with open(game, 'wb') as f:
            f.write(b'changed-program')
        with self.assertRaises(ps.VerifyError):
            ps.verify_client_integrity(resources, [self.pub1], expected_version='1.0.8', platform='macos')

    def test_remote_signer_uses_client_integrity_kind_and_domain_prefix(self) -> None:
        from unittest.mock import patch
        seen: list[dict] = []
        hmac_key = 'test-hmac-key'
        priv1 = self.priv1
        pub1 = self.pub1

        class H(BaseHTTPRequestHandler):
            def log_message(self, *a):
                pass

            def do_POST(self):
                req = json.loads(self.rfile.read(int(self.headers['Content-Length'])))
                seen.append(req)
                msg = '\n'.join(('release-sign', req['tag'], req['kind'],
                                 hashlib.sha256(ps.base64.b64decode(req['payload'])).hexdigest(), req['timestamp']))
                want = hmac.new(hmac_key.encode(), msg.encode(), hashlib.sha256).hexdigest()
                if not hmac.compare_digest(want, req['signature']):
                    self.send_response(403)
                    self.end_headers()
                    return
                with ps.SigningKey({'HNMO_SIGNING_KEY_FILE': priv1}) as k:
                    sig = k.sign(ps.base64.b64decode(req['payload']))
                body = json.dumps({'keyId': ps.key_id(pub1), 'signature': ps.base64.b64encode(sig).decode()}).encode()
                self.send_response(200)
                self.send_header('Content-Type', 'application/json')
                self.send_header('Content-Length', str(len(body)))
                self.end_headers()
                self.wfile.write(body)

        srv = ThreadingHTTPServer(('127.0.0.1', 0), H)
        t = threading.Thread(target=srv.serve_forever, daemon=True)
        t.start()
        try:
            hub_url = urllib.parse.urlunsplit(('http', f'127.0.0.1:{srv.server_address[1]}', '', '', ''))
            env = {'HUB_URL': hub_url, 'RELEASE_PUBLISH_KEY': hmac_key}
            with patch.object(ps, 'EMBEDDED_PUBLIC_KEY', self.pub1_path):
                res = ps.sign_client_integrity(
                    self.client_dir, '1.0.8', 'abc1234', env, official=True, trusted=None,
                    remote=True, tag='1.0.8',
                )
            self.assertEqual(seen[0]['kind'], 'client-integrity')
            self.assertTrue(ps.base64.b64decode(seen[0]['payload']).startswith(ps.CLIENT_INTEGRITY_SIGN_DOMAIN))
            self.assertEqual(res['keyId'], ps.key_id(pub1))
        finally:
            srv.shutdown()
            srv.server_close()


if __name__ == '__main__':
    unittest.main(verbosity=2)
