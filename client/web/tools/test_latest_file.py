#!/usr/bin/env python3
"""Tests of write-latest-file.py and hnmo/publish-latest-file.sh (the host update flow's latest file, 12 Dec 2026).

Every key is made here with openssl; the storage is a fake `aws` that keeps objects in a folder. Nothing leaves this
computer. Run: python3 tools/test_latest_file.py
"""
from __future__ import annotations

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
HAS_OPENSSL = shutil.which('openssl') is not None
BASH = shutil.which('bash')


def load(name: str, file: str):
    spec = importlib.util.spec_from_file_location(name, HERE / file)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


signing = load('package_signing', 'package-signing.py')
latest = load('write_latest_file', 'write-latest-file.py')
NOTES = {'en': 'Fixes and the host update flow.', 'vi': 'Sửa lỗi và tự cập nhật.'}


def make_key(folder: Path, name: str) -> tuple[Path, Path]:
    key, pub = folder / f'{name}.pem', folder / f'{name}.pub.pem'
    subprocess.run(['openssl', 'genpkey', '-algorithm', 'ed25519', '-out', str(key)], check=True, capture_output=True)
    subprocess.run(['openssl', 'pkey', '-in', str(key), '-pubout', '-out', str(pub)], check=True, capture_output=True)
    return key, pub


def run_main(args: list[str], env: dict[str, str]) -> tuple[int, str]:
    old = dict(os.environ)
    os.environ.clear()
    os.environ.update(env)
    out, err = io.StringIO(), io.StringIO()
    try:
        with redirect_stdout(out), redirect_stderr(err):
            code = latest.main(args)
    finally:
        os.environ.clear()
        os.environ.update(old)
    return code, out.getvalue() + err.getvalue()


class BuildTests(unittest.TestCase):
    def test_the_bytes_are_fixed_and_compact(self):
        data = latest.build('1.0.6', '2026-12-14', NOTES)
        self.assertTrue(data.endswith(b'\n'))
        doc = json.loads(data)
        self.assertEqual(list(doc), ['schemaVersion', 'artifactType', 'channel', 'version', 'releaseDate', 'notes'])
        self.assertEqual(doc['artifactType'], 'hnmo-latest')
        self.assertEqual(doc['notes']['vi'], NOTES['vi'])
        self.assertNotIn('files', doc)
        self.assertEqual(data, latest.build('1.0.6', '2026-12-14', NOTES))

    def test_bad_input_is_refused(self):
        for version, date, notes in (('1.0', '2026-12-14', NOTES), ('1.0.6-beta', '2026-12-14', NOTES),
                                     ('1.0.6', '14/12/2026', NOTES), ('1.0.6', '2026-02-30', NOTES),
                                     ('1.0.6', '2026-12-14', {'en': 'only english'}),
                                     ('1.0.6', '2026-12-14', {'en': 'x', 'vi': '   '}),
                                     ('1.0.6', '2026-12-14', {'en': 'x' * 2001, 'vi': 'y'}),
                                     ('1.0.6', '2026-12-14', {'en': 'TODO owner', 'vi': 'y'}),
                                     ('1.0.6', '2026-12-14', ['en'])):
            with self.subTest(version=version, date=date):
                with self.assertRaises(ValueError):
                    latest.build(version, date, notes)


@unittest.skipUnless(HAS_OPENSSL, 'openssl is needed')
class SignTests(unittest.TestCase):
    def setUp(self):
        self.tmp = Path(tempfile.mkdtemp(prefix='hnmo-latest-test-'))
        self.key, self.pub = make_key(self.tmp, 'k1')
        self.other, self.other_pub = make_key(self.tmp, 'k2')
        (self.tmp / 'notes.json').write_text(json.dumps(NOTES, ensure_ascii=False), encoding='utf-8')
        self.env = {k: v for k, v in os.environ.items() if not k.startswith(('HNMO_', 'HUB_URL', 'RELEASE_PUBLISH_KEY'))}

    def tearDown(self):
        shutil.rmtree(self.tmp, ignore_errors=True)

    def write(self, *extra: str, key: Path | None = None) -> tuple[int, str]:
        env = dict(self.env, HNMO_SIGNING_KEY_FILE=str(key or self.key))
        return run_main(['--version', '1.0.6', '--release-date', '2026-12-14', '--notes', str(self.tmp / 'notes.json'),
                         '--out', str(self.tmp / 'out'), '--trusted-public-key', str(self.pub), *extra], env)

    def test_writes_a_pair_the_launcher_accepts(self):
        code, out = self.write()
        self.assertEqual(code, 0, out)
        data = (self.tmp / 'out' / 'latest.json').read_bytes()
        sig = (self.tmp / 'out' / 'latest.json.sig').read_bytes()
        result = latest.check(data, sig, [self.pub.read_bytes()], signing, '1.0.6')
        self.assertEqual(result['version'], '1.0.6')
        self.assertEqual(result['keyId'], signing.key_id(self.pub.read_bytes()))
        self.assertEqual(json.loads(sig)['algorithm'], 'Ed25519')

    def test_tampered_foreign_old_and_revoked_files_are_refused(self):
        self.assertEqual(self.write()[0], 0)
        data = (self.tmp / 'out' / 'latest.json').read_bytes()
        sig = (self.tmp / 'out' / 'latest.json.sig').read_bytes()
        pub = self.pub.read_bytes()
        with self.assertRaises(signing.VerifyError):
            latest.check(data.replace(b'1.0.6', b'9.9.9'), sig, [pub], signing)
        with self.assertRaises(signing.VerifyError):
            latest.check(data, sig, [self.other_pub.read_bytes()], signing)
        with self.assertRaises(signing.VerifyError):
            latest.check(data, sig, [pub], signing, expected_version='1.0.7')
        with self.assertRaises(signing.VerifyError):
            latest.check(data, sig, [pub], signing, revoked={signing.key_id(pub)})
        # A signed manifest is never a latest file.
        manifest = b'{"version":"1.0.6","channel":"official","files":[]}\n'
        with self.assertRaises(signing.VerifyError):
            key_sig = signing.SigningKey({'HNMO_SIGNING_KEY_FILE': str(self.key)})
            with key_sig as k:
                raw = k.sign(manifest)
            latest.check(manifest, signing.signature_file_bytes(raw, pub), [pub], signing)
        # Negative control: the untouched pair passes.
        self.assertEqual(latest.check(data, sig, [pub], signing)['version'], '1.0.6')

    def test_a_key_that_is_not_the_named_one_writes_nothing(self):
        code, out = self.write(key=self.other)
        self.assertEqual(code, 3, out)
        self.assertFalse((self.tmp / 'out' / 'latest.json').exists())

    def test_no_key_writes_nothing(self):
        code, out = run_main(['--version', '1.0.6', '--notes', str(self.tmp / 'notes.json'), '--out', str(self.tmp / 'out')], self.env)
        self.assertEqual(code, 3, out)
        self.assertFalse((self.tmp / 'out').exists())

    def test_notes_of_another_version_write_nothing(self):
        (self.tmp / 'notes.json').write_text(json.dumps(dict(NOTES, version='1.0.5')), encoding='utf-8')
        code, out = self.write()
        self.assertEqual(code, 2, out)
        self.assertIn('1.0.5', out)
        self.assertFalse((self.tmp / 'out').exists())
        (self.tmp / 'notes.json').write_text(json.dumps(dict(NOTES, version='1.0.6')), encoding='utf-8')
        self.assertEqual(self.write()[0], 0)

    def test_official_never_takes_a_test_key(self):
        code, out = self.write('--official')
        self.assertEqual(code, 3, out)


@unittest.skipUnless(HAS_OPENSSL and BASH, 'openssl and bash are needed')
class PublishTests(unittest.TestCase):
    FAKE_AWS = r'''#!/usr/bin/env bash
args=()
while [ $# -gt 0 ]; do
  case "$1" in
    --endpoint-url|--content-type|--cache-control|--metadata) shift 2 ;;
    --only-show-errors) shift ;;
    --bucket) bucket="$2"; shift 2 ;;
    --key) key="$2"; shift 2 ;;
    *) args+=("$1"); shift ;;
  esac
done
path() { local u="${1#s3://}"; echo "$FAKE_R2/$u"; }
case "${args[0]} ${args[1]}" in
  "s3 cp")
    src="${args[2]}"; dst="${args[3]}"
    if [[ "$src" == s3://* ]]; then
      if [ ! -f "$(path "$src")" ]; then echo "fatal error: An error occurred (404) when calling the HeadObject operation: Key does not exist" >&2; exit 1; fi
      cp "$(path "$src")" "$dst"; exit $?
    fi
    mkdir -p "$(dirname "$(path "$dst")")"; cp "$src" "$(path "$dst")"; echo "${dst#s3://*/}" >> "$FAKE_R2/_puts.log" ;;
  "s3api head-object")
    if [ ! -f "$FAKE_R2/$bucket/$key" ]; then echo "An error occurred (404) when calling the HeadObject operation: Not Found" >&2; exit 254; fi
    echo "{}" ;;
  *) echo "fake aws: unsupported ${args[*]}" >&2; exit 64 ;;
esac
'''

    def setUp(self):
        self.tmp = Path(tempfile.mkdtemp(prefix='hnmo-latest-pub-'))
        self.key, self.pub = make_key(self.tmp, 'k1')
        (self.tmp / 'aws').write_text(self.FAKE_AWS, encoding='utf-8', newline='\n')
        os.chmod(self.tmp / 'aws', 0o755)
        self.r2 = self.tmp / 'r2'
        (self.r2 / 'bkt').mkdir(parents=True)
        self.notes = self.tmp / 'notes.json'
        self.notes.write_text(json.dumps(NOTES, ensure_ascii=False), encoding='utf-8')

    def tearDown(self):
        shutil.rmtree(self.tmp, ignore_errors=True)

    def make(self, version: str) -> Path:
        out = self.tmp / f'out-{version}'
        env = {k: v for k, v in os.environ.items() if not k.startswith('HNMO_')}
        env['HNMO_SIGNING_KEY_FILE'] = str(self.key)
        code, text = run_main(['--version', version, '--release-date', '2026-12-14', '--notes', str(self.notes), '--out',
                               str(out), '--trusted-public-key', str(self.pub)], env)
        self.assertEqual(code, 0, text)
        return out

    def release(self, version: str):
        (self.r2 / 'bkt' / 'releases' / version).mkdir(parents=True, exist_ok=True)
        (self.r2 / 'bkt' / 'releases' / version / 'manifest.json').write_text('{}', encoding='utf-8')

    def publish(self, version: str, folder: Path, **extra: str) -> tuple[int, str]:
        env = dict(os.environ, FAKE_R2=str(self.r2).replace('\\', '/'), AWS_BIN=str(self.tmp / 'aws').replace('\\', '/'),
                   R2_ENDPOINT='https://r2.invalid', R2_BUCKET='bkt', AWS_ACCESS_KEY_ID='id',
                   AWS_SECRET_ACCESS_KEY='secret-value-xyz', HNMO_LATEST_PUBLIC_KEY=str(self.pub))
        env.update(extra)
        result = subprocess.run([BASH, str(HERE / 'hnmo' / 'publish-latest-file.sh'), version, str(folder)],
                                capture_output=True, text=True, env=env, check=False)
        return result.returncode, result.stdout + result.stderr

    def puts(self) -> list[str]:
        log = self.r2 / '_puts.log'
        return log.read_text(encoding='utf-8').split() if log.exists() else []

    def test_publishes_after_the_release_and_never_moves_back(self):
        out106 = self.make('1.0.6')
        code, text = self.publish('1.0.6', out106)
        self.assertEqual(code, 6, text)
        self.assertEqual(self.puts(), [], 'nothing before the release is on the storage')

        self.release('1.0.6')
        code, text = self.publish('1.0.6', out106)
        self.assertEqual(code, 0, text)
        self.assertEqual(self.puts(), ['latest.json.sig', 'latest.json'])
        self.assertEqual((self.r2 / 'bkt' / 'latest.json').read_bytes(), (out106 / 'latest.json').read_bytes())

        self.release('1.0.7')
        out107 = self.make('1.0.7')
        self.assertEqual(self.publish('1.0.7', out107)[0], 0)

        # An older release's job run again later: refused, nothing written.
        before = len(self.puts())
        code, text = self.publish('1.0.6', out106)
        self.assertEqual(code, 10, text)
        self.assertEqual(len(self.puts()), before)
        self.assertIn('1.0.7', (self.r2 / 'bkt' / 'latest.json').read_text(encoding='utf-8'))

    def test_a_pair_that_does_not_verify_or_names_another_version_writes_nothing(self):
        self.release('1.0.6')
        out = self.make('1.0.6')
        code, text = self.publish('1.0.7', out)
        self.assertEqual(code, 4, text)
        (out / 'latest.json').write_bytes((out / 'latest.json').read_bytes().replace(b'Fixes', b'Fixed'))
        code, text = self.publish('1.0.6', out)
        self.assertEqual(code, 4, text)
        self.assertEqual(self.puts(), [])

    def test_missing_secrets_name_the_variable_only(self):
        out = self.make('1.0.6')
        env_less = {'R2_BUCKET': ''}
        code, text = self.publish('1.0.6', out, **env_less)
        self.assertEqual(code, 2, text)
        self.assertIn('R2_BUCKET', text)
        self.assertNotIn('secret-value-xyz', text)


if __name__ == '__main__':
    unittest.main()
