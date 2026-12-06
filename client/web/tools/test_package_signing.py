#!/usr/bin/env python3
"""Tests of package-signing.py (integrity manifest, signed update manifest, Windows file names) and of the official
release rules of build-metadata.py. Every key is a disposable Ed25519 key made here; none is kept.

    python3 client/web/tools/test_package_signing.py
"""
from __future__ import annotations

import base64
import importlib.util
import io
import json
import os
import shutil
import subprocess
import sys
import tempfile
import unittest
from contextlib import redirect_stderr, redirect_stdout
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
    'win-x64': ['server/HNMO.Startup.exe', 'server/HNMO.Startup.dll', 'web/HNMO.exe'],
    'linux-x64': ['server/HNMO.Startup', 'server/HNMO.Startup.dll', 'web/HNMO'],
    'osx-arm64': ['server/HNMO.Startup', 'server/HNMO.Startup.dll', 'web/HNMO'],
    'portable': ['server/HNMO.Startup.dll', 'web/HNMO.dll', 'server/HNMO.Startup.runtimeconfig.json'],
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
    files = PROGRAMS[target] + ['server/HNMO.GameLogic.dll', 'server/Microsoft.Extensions.Logging.dll',
                                'web/wwwroot/js/main.min.js', 'web/wwwroot/index.html', 'Data/packs/a.hpk',
                                'start-hnmo.sh', 'Start HNMO.bat', 'launcher/start-hidden.vbs', 'launcher/hnmo-tray.ps1',
                                'server/appsettings.json', 'save/hnmo-settings.json']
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

    # W05: a missing required program stops signing (no empty or partial manifest).
    def test_a_missing_required_executable_is_refused(self):
        folder = make_package(self.root, 'win-x64')
        (folder / 'web/HNMO.exe').unlink()
        writer.write_outputs(str(folder), '1.0.3', STAMP, json.loads((folder / 'version.json').read_text())['buildMetadata'])
        with self.assertRaises(ps.VerifyError) as e:
            self.sign(folder, 'win-x64')
        self.assertIn('web/HNMO.exe', str(e.exception))
        self.assertFalse((folder / 'server/HNMO.integrity.json').exists())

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


if __name__ == '__main__':
    unittest.main(verbosity=1)
