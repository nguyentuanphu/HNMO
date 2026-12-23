#!/usr/bin/env python3
"""Lets latest.json and the GitHub mirror follow the owner's "Release to everyone" (i366, 23 Dec 2026).

A new release goes to the testers first: the release job uploads it, tells the hub with "test" and stores its signed
latest file next to it (publish-latest-file.sh --store). The button in the hub's console makes the version public there
(GET <hub>/api/latest). This script, run every few minutes and by hand, brings the two other public places after it:
https://download.hnmo.au/latest.json (what every host reads) and the files on the GitHub release page.

It signs nothing and needs no signing key: it only copies what the release job stored, after it checked, on the stored files:
  - every archive has the size and SHA-256 recorded at its upload;
  - HNMO.zip is a signed package of this version (both signatures, every file in it), and the stored manifest is its own;
  - the desktop client is signed for this version; the macOS archive holds the stored, signed macOS manifest;
  - the latest file is signed and names this version (publish-latest-file.sh checks it once more).
One fault, and nothing is written. It never goes back: a storage that already names a newer version than the hub (the
owner went back there) is left as it is; that way is publish-latest-file.sh --withdraw, by hand, after going back on the hub
(the other way round, the next run would bring the hub's version back).

  HUB_URL=... R2_BUCKET=... (and the other R2 variables) GITHUB_REPOSITORY=owner/repo GH_TOKEN=... release-to-everyone.py [--check-only]

Exit codes: 0 done, or nothing to do; 1 the hub, the storage or GitHub did not answer; 2 usage or secrets; 4 a check failed,
nothing was written; 5 latest.json is written, the mirror failed (the next run tries it again).
"""
from __future__ import annotations

import argparse
import hashlib
import importlib.util
import json
import os
import re
import subprocess
import sys
import tempfile
import urllib.error
import urllib.request

HERE = os.path.dirname(os.path.abspath(__file__))
TOOLS = os.path.dirname(HERE)
MIRROR = 'hnmo-latest'
REQUIRED = ('HNMO.zip', 'HNMO-client.zip')
OPTIONAL = ('HNMO-windows-x64.zip', 'HNMO-linux.deb', 'HNMO-linux-x64.deb', 'HNMO-linux-x64.tar.gz', 'HNMO-linux-arm64.deb',
            'HNMO-linux-arm64.tar.gz')
MACOS = 'HNMO-macos.zip'
NOTES = ('Windows: extract HNMO-windows-x64.zip and open Start HNMO.bat. Desktop game client for players (Windows): extract '
         'HNMO-client.zip and open HNMO Launcher.exe. macOS: extract HNMO-macos.zip and open Start HNMO.app. Ubuntu and '
         'Debian: install HNMO-linux-x64.deb (or HNMO-linux-arm64.deb) and open HNMO from the applications menu. Other Linux '
         'distros: extract HNMO-linux-x64.tar.gz (or HNMO-linux-arm64.tar.gz) and run start-hnmo.sh. See the packaged README '
         'for first-launch and save instructions.')


class CheckFailed(Exception):
    """A stored file is not what it must be."""


class NoAnswer(Exception):
    """The hub, the storage or GitHub could not be asked."""


def load(name: str, *path: str):
    spec = importlib.util.spec_from_file_location(name, os.path.join(TOOLS, *path))
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


signing = load('package_signing', 'package-signing.py')
macos_zip = load('verify_macos_zip', 'hnmo', 'verify-macos-zip.py')


def number(version: str) -> tuple[int, ...]:
    return tuple(int(part) for part in version.split('.'))


def is_version(value: object) -> bool:
    return isinstance(value, str) and re.fullmatch(r'\d{1,4}\.\d{1,4}\.\d{1,4}', value) is not None


def sha256(path: str) -> str:
    with open(path, 'rb') as f:
        return hashlib.file_digest(f, 'sha256').hexdigest()


def read(path: str) -> bytes:
    with open(path, 'rb') as f:
        return f.read()


def hub_release(hub: str) -> tuple[str, bool] | None:
    """The version the hub offers to everyone, and whether macOS belongs to it; None when nothing is published."""
    request = urllib.request.Request(f'{hub}/api/latest', headers={'User-Agent': 'HNMO-release', 'Cache-Control': 'no-cache'})
    try:
        with urllib.request.urlopen(request, timeout=30) as response:
            doc = json.load(response)
    except urllib.error.HTTPError as e:
        if e.code == 404:
            return None
        raise NoAnswer(f'the hub answered HTTP {e.code}') from None
    except (OSError, ValueError):
        raise NoAnswer('the hub did not answer') from None
    tag = doc.get('tag_name') if isinstance(doc, dict) else None
    if not is_version(tag):
        raise NoAnswer('the hub answered something unexpected')
    return tag, doc.get('macos_available') is True and doc.get('macos_tag_name') == tag


class Storage:
    def __init__(self, env: dict[str, str]):
        self.aws = env.get('AWS_BIN') or 'aws'
        self.endpoint = env.get('R2_ENDPOINT') or f"https://{env.get('R2_ACCOUNT_ID')}.r2.cloudflarestorage.com"
        self.bucket = env['R2_BUCKET']

    def run(self, *args: str) -> str | None:
        """The answer; None when the object isn't there."""
        result = subprocess.run([self.aws, *args, '--endpoint-url', self.endpoint], capture_output=True, text=True, check=False)
        if result.returncode == 0:
            return result.stdout
        if re.search(r'not found|404|NoSuchKey|does not exist', result.stderr, re.I):
            return None
        raise NoAnswer(f'the storage did not answer for {args[-1]}')

    def head(self, key: str) -> dict | None:
        answer = self.run('s3api', 'head-object', '--bucket', self.bucket, '--key', key)
        return None if answer is None else json.loads(answer)

    def get(self, key: str, path: str) -> bool:
        return self.run('s3', 'cp', f's3://{self.bucket}/{key}', path, '--only-show-errors') is not None


def recorded(head: dict, name: str) -> str:
    sha = (head.get('Metadata') or {}).get('sha256')
    if not isinstance(sha, str) or not re.fullmatch(r'[0-9a-f]{64}', sha.strip()):
        raise CheckFailed(f'{name} has no SHA-256 on record')
    return sha.strip()


def gh(env: dict[str, str], *args: str) -> str | None:
    result = subprocess.run([env.get('GH_BIN') or 'gh', *args], capture_output=True, text=True, check=False)
    if result.returncode == 0:
        return result.stdout
    if re.search(r'not found|HTTP 404', result.stderr, re.I):
        return None
    raise NoAnswer('GitHub did not answer')


def mirror_digests(env: dict[str, str]) -> dict[str, str] | None:
    """The files on the release page with their digests; None when there is no page yet."""
    answer = gh(env, 'api', f"repos/{env['GITHUB_REPOSITORY']}/releases/tags/{MIRROR}")
    return None if answer is None else {a['name']: a.get('digest') or '' for a in json.loads(answer).get('assets', [])}


def check_manifest(data: bytes, signature: bytes, version: str, keys: list[bytes], revoked: set[str], name: str) -> None:
    key_id, raw = signing.parse_signature_file(signature)
    trusted = {signing.key_id(k): k for k in keys}
    if key_id in revoked or key_id not in trusted or not signing.verify_signature(data, raw, trusted[key_id]):
        raise CheckFailed(f'the signature of {name} does not verify')
    if json.loads(data).get('version') != version:
        raise CheckFailed(f'{name} is not for {version}')


def check_release(storage: Storage, version: str, heads: dict[str, dict], work: str, keys: list[bytes], revoked: set[str]) -> str:
    """Downloads the stored release into `work` and checks it; returns the commit it was built from."""
    base = f'releases/{version}'
    small = ['manifest.json', 'manifest.json.sig', 'HNMO-client.manifest.json', 'HNMO-client.manifest.json.sig', 'latest.json',
             'latest.json.sig']
    if MACOS in heads:
        small += ['manifest-macos.json', 'manifest-macos.json.sig']
    for name in [*small, *heads]:
        path = os.path.join(work, name)
        if not storage.get(f'{base}/{name}', path):
            raise CheckFailed(f'{name} is missing')
        if name in heads and (os.path.getsize(path) != heads[name].get('ContentLength') or sha256(path) != recorded(heads[name], name)):
            raise CheckFailed(f'{name} is not the file that was uploaded')
    at = lambda name: os.path.join(work, name)  # noqa: E731

    check_manifest(read(at('manifest.json')), read(at('manifest.json.sig')), version, keys, revoked, 'manifest.json')
    # unzip and not zipfile: it keeps the programs' executable flags, which the manifest names too.
    if subprocess.run(['unzip', '-q', at('HNMO.zip'), '-d', at('package')], check=False).returncode != 0:
        raise CheckFailed('HNMO.zip can not be unpacked')
    folder = os.path.join(at('package'), 'HNMO')
    if not os.path.isfile(os.path.join(folder, 'manifest.json')) or read(os.path.join(folder, 'manifest.json')) != read(at('manifest.json')):
        raise CheckFailed('HNMO.zip does not hold the stored manifest.json')
    target = (json.loads(read(at('manifest.json'))).get('buildMetadata') or {}).get('packageTarget') or ''
    try:
        signing.verify_folder(folder, target, keys, revoked)
    except (signing.VerifyError, ValueError) as e:
        raise CheckFailed(f'HNMO.zip: {e}') from None
    subprocess.run(['rm', '-rf', at('package')], check=True)

    try:
        signing.verify_client(at('HNMO-client.zip'), at('HNMO-client.manifest.json'), at('HNMO-client.manifest.json.sig'), keys, revoked,
                              expected_version=version)
    except (signing.VerifyError, ValueError) as e:
        raise CheckFailed(f'HNMO-client.zip: {e}') from None
    if MACOS in heads:
        check_manifest(read(at('manifest-macos.json')), read(at('manifest-macos.json.sig')), version, keys, revoked, 'manifest-macos.json')
        try:
            macos_zip.verify_macos_zip(at(MACOS), None, sha256(at('manifest-macos.json')))
        except (RuntimeError, ValueError) as e:
            raise CheckFailed(f'{MACOS}: {e}') from None
    commit = json.loads(read(at('HNMO-client.manifest.json'))).get('commit')
    if not isinstance(commit, str) or not re.fullmatch(r'[0-9a-f]{40}', commit):
        raise CheckFailed('the client names no commit')
    return commit


def mirror(env: dict[str, str], work: str, names: list[str], commit: str, page_exists: bool) -> None:
    old_name = os.path.join(work, 'HNMO-windows.zip')  # the same file under the old name: earlier links keep working
    if not os.path.exists(old_name):
        os.link(os.path.join(work, 'HNMO.zip'), old_name)
    files = [os.path.join(work, name) for name in [*names, 'HNMO-windows.zip']]
    if page_exists:
        steps = (('release', 'upload', MIRROR, *files, '--clobber'),
                 ('api', '-X', 'PATCH', f"repos/{env['GITHUB_REPOSITORY']}/git/refs/tags/{MIRROR}", '-f', f'sha={commit}', '-F', 'force=true'),
                 ('release', 'edit', MIRROR, '--latest', '--title', 'HNMO', '--notes', NOTES))
    else:
        steps = (('release', 'create', MIRROR, *files, '--target', commit, '--latest', '--title', 'HNMO', '--notes', NOTES),)
    for step in steps:
        if gh(env, *step) is None:
            raise NoAnswer('GitHub did not find the release page')


def follow(env: dict[str, str], check_only: bool) -> int:
    hub, storage = env['HUB_URL'].rstrip('/'), Storage(env)
    offered = hub_release(hub)
    if offered is None:
        print('The hub offers no release. Nothing to do.')
        return 0
    version, has_macos = offered
    with tempfile.TemporaryDirectory(prefix='hnmo-everyone-') as work:
        now = ''
        if storage.get('latest.json', os.path.join(work, 'public.json')):
            now = json.loads(read(os.path.join(work, 'public.json'))).get('version')
            if not is_version(now):
                raise CheckFailed('the public latest.json names no version')
        if now and number(now) > number(version):
            print(f'::notice::latest.json already names HNMO {now} and the hub offers {version}: this never goes back by itself.')
            return 0

        heads: dict[str, dict] = {}
        for name in (*REQUIRED, *OPTIONAL, *([MACOS] if has_macos else [])):
            head = storage.head(f'releases/{version}/{name}')
            if head is not None:
                heads[name] = head
            elif name in REQUIRED:
                raise CheckFailed(f'{name} is missing')
        page = mirror_digests(env)
        mirrored = page is not None and all(page.get(name) == f'sha256:{recorded(head, name)}' for name, head in heads.items())
        if now == version and mirrored and not check_only:
            print(f'Nothing to do: HNMO {version} is public everywhere.')
            return 0

        keys, revoked = signing.default_trust()
        if env.get('HNMO_LATEST_PUBLIC_KEY'):
            keys = [read(env['HNMO_LATEST_PUBLIC_KEY'])]
        try:
            commit = check_release(storage, version, heads, work, keys, revoked)
        except signing.VerifyError as e:
            raise CheckFailed(str(e)) from None
        print(f'HNMO {version}: {len(heads)} archives and their signatures checked.')
        # The downloads took minutes: only go on while the hub still offers this version.
        again = hub_release(hub)
        if again is None or again[0] != version:
            print(f'::notice::The hub no longer offers HNMO {version}. Nothing was written.')
            return 0
        # publish-latest-file.sh checks the pair before it writes; here also for --check-only and before the mirror.
        latest = load('write_latest_file', 'write-latest-file.py')
        try:
            latest.check(read(os.path.join(work, 'latest.json')), read(os.path.join(work, 'latest.json.sig')), keys, signing, version, revoked)
        except (signing.VerifyError, ValueError) as e:
            raise CheckFailed(f'latest.json: {e}') from None
        if check_only:
            return 0
        if now != version:
            code = subprocess.run(['bash', os.path.join(HERE, 'publish-latest-file.sh'), version, work], check=False, env=env).returncode
            if code != 0:
                return 0 if code == 10 else 4 if code in (4, 6) else 1
        if not mirrored:
            try:
                mirror(env, work, list(heads), commit, page is not None)
            except NoAnswer as e:
                print(f'::error::latest.json names HNMO {version}, but the GitHub release page was not updated ({e}). The next run tries again.')
                return 5
            print(f'The GitHub release page has the files of HNMO {version}.')
    return 0


def main(argv: list[str]) -> int:
    parser = argparse.ArgumentParser(description='Lets latest.json and the mirror follow "Release to everyone".')
    parser.add_argument('--check-only', action='store_true', help='check the stored release and write nothing')
    args = parser.parse_args(argv)
    env = dict(os.environ)
    absent = [n for n in ('HUB_URL', 'R2_BUCKET', 'AWS_ACCESS_KEY_ID', 'AWS_SECRET_ACCESS_KEY', 'GITHUB_REPOSITORY') if not env.get(n)]
    if not env.get('R2_ENDPOINT') and not env.get('R2_ACCOUNT_ID'):
        absent.append('R2_ACCOUNT_ID')
    if absent:
        print(f"::error::Not set: {', '.join(absent)}.")
        return 2
    if not re.match(r'https://|http://(127\.0\.0\.1|localhost):', env['HUB_URL']):
        print('::error::HUB_URL must start with https://')
        return 2
    sys.stdout.reconfigure(line_buffering=True)
    try:
        return follow(env, args.check_only)
    except CheckFailed as e:
        print(f'::error::{e}. Nothing was written.')
        return 4
    except NoAnswer as e:
        print(f'::error::{e}. Nothing was written; the next run tries again.')
        return 1


if __name__ == '__main__':
    sys.exit(main(sys.argv[1:]))
