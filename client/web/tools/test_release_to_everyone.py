#!/usr/bin/env python3
"""Tests of hnmo/release-to-everyone.py (i366): after the owner's "Release to everyone" it checks the stored release and
only then writes latest.json and the mirror. Own keys, a fake hub, a fake `aws` and a fake `gh`; nothing leaves this
computer. Run: python3 tools/test_release_to_everyone.py
"""
from __future__ import annotations

import hashlib
import http.server
import json
import os
import shutil
import subprocess
import sys
import tempfile
import threading
import unittest
from pathlib import Path

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
import test_latest_file as tl  # noqa: E402
import test_package_signing as tp  # noqa: E402

SCRIPT = HERE / 'hnmo' / 'release-to-everyone.py'
OLD, NEW, NEWER = '1.0.2', '1.0.3', '1.0.4'  # make_package builds 1.0.3

FAKE_AWS = r'''#!/usr/bin/env python3
import json, os, shutil, sys
root = os.path.join(os.environ['FAKE_R2'])
args, meta, bucket, key, it = [], None, '', '', iter(sys.argv[1:])
for a in it:
    if a in ('--endpoint-url', '--content-type', '--cache-control'): next(it)
    elif a == '--metadata': meta = next(it)
    elif a == '--bucket': bucket = next(it)
    elif a == '--key': key = next(it)
    elif a != '--only-show-errors': args.append(a)
path = lambda u: os.path.join(root, u[5:])
missing = 'An error occurred (404) when calling the HeadObject operation: Not Found'
if os.environ.get('FAKE_R2_DOWN'): sys.exit('Could not connect to the endpoint URL')
if args[:2] == ['s3', 'cp']:
    src, dst = args[2:4]
    if src.startswith('s3://'):
        if not os.path.exists(path(src)): sys.exit(missing)
        shutil.copyfile(path(src), dst)
    else:
        if os.environ.get('FAKE_FAIL_PUT') and dst.split('/', 3)[3] == os.environ['FAKE_FAIL_PUT']: sys.exit('HTTP 503')
        os.makedirs(os.path.dirname(path(dst)), exist_ok=True); shutil.copyfile(src, path(dst))
        open(os.path.join(root, '_puts.log'), 'a').write(dst.split('/', 3)[3] + '\n')
elif args[:2] == ['s3api', 'head-object']:
    f = os.path.join(root, bucket, key)
    if not os.path.exists(f): sys.exit(missing)
    sha = open(f + '.sha256').read() if os.path.exists(f + '.sha256') else None
    print(json.dumps({'ContentLength': os.path.getsize(f), 'Metadata': {'sha256': sha} if sha else {}}))
else: sys.exit('fake aws: unsupported ' + ' '.join(args))
'''

FAKE_GH = r'''#!/usr/bin/env python3
import hashlib, json, os, sys
state_path = os.environ['FAKE_GH']
state = json.load(open(state_path))
a = sys.argv[1:]
def files(rest): return [x for x in rest if os.path.exists(x)]
def put(rest):
    for f in files(rest):
        state['assets'][os.path.basename(f)] = 'sha256:' + hashlib.sha256(open(f, 'rb').read()).hexdigest()
if a[0] == 'api' and '-X' not in a:
    if not state['exists']: sys.exit('gh: Not Found (HTTP 404)')
    print(json.dumps({'assets': [{'name': n, 'digest': d} for n, d in state['assets'].items()]}))
elif a[0] == 'api' and state.get('fail') == 'tag': sys.exit('HTTP 502')
elif a[0] == 'api': state['sha'] = next(x for x in a if x.startswith('sha='))[4:]
elif a[:2] == ['release', 'upload']:
    if state.get('fail') == 'upload': sys.exit('HTTP 502')
    if state.get('fail') == 'last': put(a[3:-2]); json.dump(state, open(state_path, 'w')); sys.exit('HTTP 502')
    put(a[3:])
elif a[:2] == ['release', 'create']: state['exists'] = True; state['sha'] = a[a.index('--target') + 1]; put(a[3:])
elif a[:2] == ['release', 'edit']: pass
else: sys.exit('fake gh: unsupported ' + ' '.join(a))
json.dump(state, open(state_path, 'w'))
'''


@unittest.skipUnless(tl.HAS_OPENSSL and tl.BASH and os.name != 'nt', 'openssl, bash and Unix file modes are needed')
class ReleaseToEveryoneTests(unittest.TestCase):
    def setUp(self):
        self.tmp = Path(tempfile.mkdtemp(prefix='hnmo-everyone-'))
        self.key, self.pub = tl.make_key(self.tmp, 'k1')
        for name, body in (('aws', FAKE_AWS), ('gh', FAKE_GH)):
            (self.tmp / name).write_text(body, encoding='utf-8')
            os.chmod(self.tmp / name, 0o755)
        self.bucket = self.tmp / 'r2' / 'bkt'
        self.bucket.mkdir(parents=True)
        self.gh = self.tmp / 'gh.json'
        self.hub: list[tuple[int, dict]] = [(200, {'tag_name': NEW})]
        outer = self

        class Hub(http.server.BaseHTTPRequestHandler):
            def log_message(self, *a): pass

            def do_GET(self):
                status, body = outer.hub.pop(0) if len(outer.hub) > 1 else outer.hub[0]
                data = json.dumps(body).encode()
                self.send_response(status if self.path == '/api/latest' else 404)
                self.send_header('Content-Length', str(len(data)))
                self.end_headers()
                self.wfile.write(data)

        self.server = http.server.ThreadingHTTPServer(('127.0.0.1', 0), Hub)
        threading.Thread(target=self.server.serve_forever, daemon=True).start()
        self.store_release()
        old = {name: f'old {name}'.encode() for name in ('HNMO.zip', 'HNMO-client.zip')}
        for name, data in old.items():
            self.store(name, data, OLD)
        old['HNMO-windows.zip'] = old['HNMO.zip']
        self.before = {'exists': True, 'sha': 'old', 'assets': {n: 'sha256:' + hashlib.sha256(d).hexdigest() for n, d in old.items()}}
        self.gh.write_text(json.dumps(self.before))
        self.put_latest(OLD, self.bucket)

    def tearDown(self):
        self.server.shutdown()
        self.server.server_close()
        shutil.rmtree(self.tmp, ignore_errors=True)

    # -- a stored release, as upload-release.sh and publish-latest-file.sh --store leave it
    def store(self, name: str, data: bytes, version: str = NEW):
        target = self.bucket / 'releases' / version / name
        target.parent.mkdir(parents=True, exist_ok=True)
        target.write_bytes(data)
        Path(f'{target}.sha256').write_text(hashlib.sha256(data).hexdigest())

    def package(self, target: str) -> Path:
        """A signed package's folder HNMO, its manifest pair stored as upload-release.sh does; returns the folder it is in."""
        folder = tp.make_package(self.tmp / target, target)
        tp.quiet(tp.ps.sign_folder, str(folder), target, {'HNMO_SIGNING_KEY_FILE': str(self.key)}, False, str(self.pub))
        shutil.rmtree(folder / 'save', ignore_errors=True)  # a release archive holds no save folder
        os.rename(folder, self.tmp / target / 'HNMO')
        for name in ('manifest.json', 'manifest.json.sig'):
            stored = name if target == 'portable' else name.replace('manifest', f'manifest-{target}')
            self.store(stored, (self.tmp / target / 'HNMO' / name).read_bytes())
        return self.tmp / target

    def pack(self, target: str, name: str) -> Path:
        out = self.tmp / name
        out.unlink(missing_ok=True)
        command = ['tar', '-czf', str(out), 'HNMO'] if name.endswith('.tar.gz') else ['zip', '-qr', str(out), 'HNMO']
        subprocess.run(command, cwd=self.tmp / target, check=True)
        return out

    def deb(self) -> bytes:
        root = self.tmp / 'deb'
        shutil.rmtree(root, ignore_errors=True)
        (root / 'DEBIAN').mkdir(parents=True)
        (root / 'usr/lib/hnmo').mkdir(parents=True)
        shutil.copy(self.pack('linux-x64', 'inner.zip'), root / 'usr/lib/hnmo/HNMO.zip')
        (root / 'DEBIAN/control').write_text('Package: hnmo\nVersion: 1.0.3\nArchitecture: amd64\nMaintainer: x\nDescription: x\n')
        subprocess.run(['dpkg-deb', '--root-owner-group', '--build', str(root), str(self.tmp / 'x.deb')], check=True, capture_output=True)
        return (self.tmp / 'x.deb').read_bytes()

    def store_release(self):
        env = {'HNMO_SIGNING_KEY_FILE': str(self.key)}
        for target in ('portable', 'win-x64', 'linux-x64'):
            self.package(target)
        # As pack-per-os-archives does: HNMO.zip is the Windows package, while manifest.json is the portable folder's.
        windows = self.pack('win-x64', 'HNMO-windows-x64.zip').read_bytes()
        self.store('HNMO.zip', windows)
        self.store('HNMO-windows-x64.zip', windows)
        self.store('HNMO-linux-x64.tar.gz', self.pack('linux-x64', 'l.tar.gz').read_bytes())
        self.store('HNMO-linux-x64.deb', self.deb())
        client = self.tmp / 'HNMO-client.zip'
        client.write_bytes(b'the client')
        tp.quiet(tp.ps.sign_client, str(client), NEW, tp.SHA, str(self.tmp / 'c.json'), str(self.tmp / 'c.sig'), env, False, str(self.pub))
        self.store('HNMO-client.zip', client.read_bytes())
        self.store('HNMO-client.manifest.json', (self.tmp / 'c.json').read_bytes())
        self.store('HNMO-client.manifest.json.sig', (self.tmp / 'c.sig').read_bytes())
        self.put_latest(NEW, self.bucket / 'releases' / NEW)

    def store_macos(self):
        self.package('macos')
        app = self.tmp / 'mac' / 'Start HNMO.app/Contents/Resources'
        app.mkdir(parents=True)
        shutil.copy(self.pack('macos', 'mac.zip'), app / 'HNMO.zip')
        subprocess.run(['zip', '-qr', str(self.tmp / 'HNMO-macos.zip'), 'Start HNMO.app'], cwd=self.tmp / 'mac', check=True)
        self.store('HNMO-macos.zip', (self.tmp / 'HNMO-macos.zip').read_bytes())

    def put_latest(self, version: str, folder: Path):
        notes = self.tmp / 'notes.json'
        notes.write_text(json.dumps(tl.NOTES, ensure_ascii=False), encoding='utf-8')
        env = {k: v for k, v in os.environ.items() if not k.startswith('HNMO_')} | {'HNMO_SIGNING_KEY_FILE': str(self.key)}
        code, text = tl.run_main(['--version', version, '--release-date', '2026-12-14', '--notes', str(notes), '--out',
                                  str(folder), '--trusted-public-key', str(self.pub)], env)
        self.assertEqual(code, 0, text)

    def run_script(self, *args: str, **extra: str) -> tuple[int, str]:
        env = os.environ | dict(FAKE_R2=str(self.tmp / 'r2'), AWS_BIN=str(self.tmp / 'aws'), GH_BIN=str(self.tmp / 'gh'),
                   FAKE_GH=str(self.gh), R2_ENDPOINT='https://r2.invalid', R2_BUCKET='bkt', AWS_ACCESS_KEY_ID='id',
                   AWS_SECRET_ACCESS_KEY='secret-value-xyz', HNMO_LATEST_PUBLIC_KEY=str(self.pub), GITHUB_REPOSITORY='o/r',
                   HUB_URL=f'http://127.0.0.1:{self.server.server_port}') | extra
        r = subprocess.run([sys.executable, str(SCRIPT), *args], capture_output=True, text=True, env=env, check=False)
        self.assertNotIn('secret-value-xyz', r.stdout + r.stderr)
        return r.returncode, r.stdout + r.stderr

    def public(self) -> str:
        return json.loads((self.bucket / 'latest.json').read_text())['version']

    def mirror(self) -> dict:
        return json.loads(self.gh.read_text())

    def assert_untouched(self, version: str = OLD):
        self.assertEqual(self.public(), version)
        self.assertEqual(self.mirror(), self.before)

    # -- the tests
    def test_after_the_button_everything_follows_once(self):
        code, text = self.run_script()
        self.assertEqual(code, 0, text)
        self.assertEqual(self.public(), NEW)
        self.assertEqual(self.mirror()['sha'], tp.SHA, 'the tag names the commit the client was built from')
        self.assertEqual(sorted(self.mirror()['assets']), ['HNMO-client.zip', 'HNMO-linux-x64.deb', 'HNMO-linux-x64.tar.gz',
                                                           'HNMO-windows-x64.zip', 'HNMO-windows.zip', 'HNMO.zip'])
        puts = (self.tmp / 'r2' / '_puts.log').read_text()
        code, text = self.run_script()
        self.assertEqual(code, 0, text)
        self.assertIn('Nothing to do', text)
        self.assertEqual((self.tmp / 'r2' / '_puts.log').read_text(), puts, 'the next run writes nothing')

    def test_while_testers_test_nothing_moves(self):
        self.hub = [(200, {'tag_name': OLD})]
        code, text = self.run_script()
        self.assertEqual(code, 0, text)
        self.assertIn('Nothing to do', text)
        self.assert_untouched()

    def test_it_never_goes_back(self):
        self.put_latest(NEWER, self.bucket)
        code, text = self.run_script()
        self.assertEqual(code, 0, text)
        self.assertIn('never goes back', text)
        self.assert_untouched(NEWER)

    def test_a_changed_archive_stops_everything(self):
        for name in ('HNMO.zip', 'HNMO-windows-x64.zip', 'HNMO-client.zip', 'HNMO-linux-x64.deb', 'HNMO-linux-x64.tar.gz'):
            with self.subTest(name=name):
                target = self.bucket / 'releases' / NEW / name
                good = target.read_bytes()
                target.write_bytes(good[:-1] + b'X')
                code, text = self.run_script()
                self.assertEqual(code, 4, text)
                self.assertIn(name, text)
                self.assert_untouched()
                target.write_bytes(good)

    def test_a_changed_archive_with_a_changed_checksum_still_fails_the_signature(self):
        stored = {p: p.read_bytes() for p in (self.bucket / 'releases' / NEW).iterdir()}
        for target, program in (('win-x64', 'web/HNMO.exe'), ('linux-x64', 'web/HNMO')):
            (self.tmp / target / 'HNMO' / program).write_bytes(b'swapped')
        swapped = {'HNMO.zip': self.pack('win-x64', 'x.zip').read_bytes(), 'HNMO-windows-x64.zip': self.pack('win-x64', 'x.zip').read_bytes(),
                   'HNMO-linux-x64.tar.gz': self.pack('linux-x64', 'x.tar.gz').read_bytes(), 'HNMO-linux-x64.deb': self.deb()}
        for name, data in swapped.items():
            with self.subTest(name=name):
                self.store(name, data)
                code, text = self.run_script()
                self.assertEqual(code, 4, text)
                self.assertIn(name, text)
                self.assert_untouched()
                for path, before in stored.items():
                    path.write_bytes(before)

    def test_the_archive_of_another_system_is_refused(self):
        self.store('HNMO-linux-x64.tar.gz', self.pack('win-x64', 'w.tar.gz').read_bytes())
        self.assertEqual(self.run_script()[0], 4)
        self.assert_untouched()

    def test_macos_files_that_come_later_are_mirrored_later(self):
        self.assertEqual(self.run_script()[0], 0)
        self.assertNotIn('HNMO-macos.zip', self.mirror()['assets'])
        self.store_macos()
        self.hub = [(200, {'tag_name': NEW, 'macos_available': True, 'macos_tag_name': NEW})]
        code, text = self.run_script()
        self.assertEqual(code, 0, text)
        self.assertIn('HNMO-macos.zip', self.mirror()['assets'])
        self.assertIn('Nothing to do', self.run_script()[1])

    def test_a_signature_that_was_not_written_is_repaired(self):
        code, text = self.run_script(FAKE_FAIL_PUT='latest.json.sig')
        self.assertNotEqual(code, 0, text)
        self.assertEqual(self.run_script()[0], 0)
        self.assertEqual((self.bucket / 'latest.json.sig').read_bytes(), (self.bucket / 'releases' / NEW / 'latest.json.sig').read_bytes())

    def test_a_version_from_before_the_testers_needs_no_stored_latest_file(self):
        self.assertEqual(self.run_script()[0], 0)
        for name in ('latest.json', 'latest.json.sig'):
            (self.bucket / 'releases' / NEW / name).unlink()
        self.gh.write_text(json.dumps(self.before))
        code, text = self.run_script()
        self.assertEqual(code, 0, text)
        self.assertEqual(self.mirror()['sha'], tp.SHA)

    def test_a_missing_checksum_or_file_stops_everything(self):
        (self.bucket / 'releases' / NEW / 'HNMO-linux-x64.deb.sha256').unlink()
        self.assertEqual(self.run_script()[0], 4)
        self.assert_untouched()
        self.store('HNMO-linux-x64.deb', b'a deb')
        (self.bucket / 'releases' / NEW / 'latest.json').unlink()
        self.assertEqual(self.run_script()[0], 4)
        self.assert_untouched()

    def test_another_key_is_refused(self):
        _, other = tl.make_key(self.tmp, 'k2')
        self.assertEqual(self.run_script(HNMO_LATEST_PUBLIC_KEY=str(other))[0], 4)
        self.assert_untouched()

    def test_a_silent_hub_or_storage_is_not_no_release(self):
        self.assertEqual(self.run_script(FAKE_R2_DOWN='1')[0], 1)
        self.hub = [(502, {})]
        self.assertEqual(self.run_script()[0], 1)
        self.hub = [(200, {'tag_name': '1.0.3; echo x'})]
        self.assertEqual(self.run_script()[0], 1)
        self.hub = [(404, {'error': 'none'})]
        self.assertEqual(self.run_script()[0], 0)
        self.assert_untouched()

    def test_gone_back_on_the_hub_while_it_checked(self):
        self.hub = [(200, {'tag_name': NEW}), (200, {'tag_name': OLD})]
        code, text = self.run_script()
        self.assertEqual(code, 0, text)
        self.assert_untouched()

    def test_a_failed_mirror_is_tried_again_and_does_not_hide_latest(self):
        for fail in ('upload', 'tag', 'last'):  # nothing uploaded; the tag not moved; only the last file missing
            with self.subTest(fail=fail):
                self.put_latest(OLD, self.bucket)
                self.gh.write_text(json.dumps(self.before | {'fail': fail}))
                code, text = self.run_script()
                self.assertEqual(code, 5, text)
                self.assertEqual(self.public(), NEW)
                self.gh.write_text(json.dumps(self.mirror() | {'fail': ''}))
                self.assertEqual(self.run_script()[0], 0)
                self.assertEqual(self.mirror()['sha'], tp.SHA)
                self.assertEqual(len(self.mirror()['assets']), 6)
                self.assertIn('Nothing to do', self.run_script()[1])

    def test_by_hand_it_can_only_look(self):
        code, text = self.run_script('--check-only')
        self.assertEqual(code, 0, text)
        self.assertIn('checked', text)
        self.assert_untouched()


if __name__ == '__main__':
    unittest.main(verbosity=1)
