#!/usr/bin/env python3
"""Tests of write-update-manifest.py and build-metadata.py on small temporary folders and git repositories.

    python3 client/web/tools/test_update_manifest.py
"""
from __future__ import annotations

import datetime as dt
import getpass
import hashlib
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


writer = _load('write_update_manifest', 'write-update-manifest.py')
bm = _load('build_metadata', 'build-metadata.py')

SHA = '0123456789abcdef0123456789abcdef01234567'
STAMP = 'HNMO-1abdb72e-f72e-457c-93d5-3141ad991109-20261205'
HAS_GIT = shutil.which('git') is not None


def sample_metadata(**changes) -> dict:
    meta = {
        'schemaVersion': 1, 'buildId': f'20261205T010203Z-{SHA[:12]}-1a2b3c4d', 'commitSha': SHA, 'shortSha': SHA[:12],
        'builtAtUtc': '2026-12-05T01:02:03Z', 'dirty': False, 'revisionState': 'clean', 'source': 'local',
        'packageTarget': 'portable', 'platform': 'portable', 'architecture': 'multi', 'ciRunId': None, 'ciRunAttempt': None,
    }
    meta.update(changes)
    return meta


def old_writer(folder: str, version: str, stamp: str) -> None:
    """The writer as it was before buildMetadata (111c4df9e), to compare the three-argument call byte for byte."""
    files = []
    for root, dirs, names in os.walk(folder):
        rel_root = os.path.relpath(root, folder)
        if rel_root == '.':
            dirs[:] = [d for d in dirs if d not in {'save'}]
        for name in names:
            rel = os.path.normpath(os.path.join(rel_root, name)).replace(os.sep, '/')
            if rel in {'manifest.json'}:
                continue
            path = os.path.join(root, name)
            data = Path(path).read_bytes()
            files.append({'path': rel, 'size': len(data), 'sha256': hashlib.sha256(data).hexdigest(), 'exec': bool(os.stat(path).st_mode & 0o111)})
    with open(os.path.join(folder, 'version.json'), 'w', encoding='utf-8') as f:
        json.dump({'version': version, 'build': stamp}, f)
    data = Path(folder, 'version.json').read_bytes()
    files = [f for f in files if f['path'] != 'version.json']
    files.append({'path': 'version.json', 'size': len(data), 'sha256': hashlib.sha256(data).hexdigest(), 'exec': False})
    files.sort(key=lambda f: f['path'])
    with open(os.path.join(folder, 'manifest.json'), 'w', encoding='utf-8') as f:
        json.dump({'version': version, 'build': stamp, 'files': files}, f, separators=(',', ':'))


def make_folder(root: Path) -> Path:
    folder = root / 'HNMO'
    for rel, text in {'server/HNMO.Startup.dll': 'dll', 'web/wwwroot/index.html': '<html>', 'Data/packs/a.hpk': 'pack',
                      'README.txt': 'readme', 'save/hnmo-settings.json': '{}', 'web/wwwroot/x/manifest.json': '{}'}.items():
        (folder / rel).parent.mkdir(parents=True, exist_ok=True)
        (folder / rel).write_text(text, encoding='utf-8')
    return folder


def quiet(fn, *args, **kwargs):
    with redirect_stdout(io.StringIO()), redirect_stderr(io.StringIO()):
        return fn(*args, **kwargs)


class WriterTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.root = Path(self.tmp.name)

    def tearDown(self):
        self.tmp.cleanup()

    def run_main(self, *args: str) -> int:
        return quiet(writer.main, list(args))

    def test_the_three_argument_call_writes_what_it_wrote_before(self):
        a, b = make_folder(self.root / 'a'), make_folder(self.root / 'b')
        old_writer(str(a), '1.0.2', STAMP)
        self.assertEqual(self.run_main(str(b), '1.0.2', STAMP), 0)
        for name in ('version.json', 'manifest.json'):
            self.assertEqual((a / name).read_bytes(), (b / name).read_bytes(), name)
        self.assertNotIn('buildMetadata', json.loads((b / 'manifest.json').read_text()))

    def test_build_metadata_is_added_and_version_build_files_stay(self):
        a, b = make_folder(self.root / 'a'), make_folder(self.root / 'b')
        self.run_main(str(a), '1.0.2', STAMP)
        meta_file = self.root / 'meta.json'
        meta_file.write_text(json.dumps(sample_metadata()))
        self.assertEqual(self.run_main(str(b), '1.0.2', STAMP, '--build-metadata', str(meta_file)), 0)
        old, new = json.loads((a / 'manifest.json').read_text()), json.loads((b / 'manifest.json').read_text())
        self.assertEqual(list(new), ['version', 'build', 'files', 'buildMetadata'])
        self.assertEqual((new['version'], new['build']), (old['version'], old['build']))
        self.assertEqual(new['buildMetadata'], sample_metadata())
        strip = lambda files: [f for f in files if f['path'] != 'version.json']
        self.assertEqual(strip(new['files']), strip(old['files']), 'every other file is listed exactly as before')
        version = json.loads((b / 'version.json').read_text())
        self.assertEqual(list(version), ['version', 'build', 'buildMetadata'])
        self.assertEqual(version['buildMetadata'], sample_metadata())

    def test_tidy_layout_writes_app_manifest_and_keeps_only_data_packs(self):
        folder = self.root / 'HNMO-tidy'
        for rel, text in {
            'HNMO Server.exe': 'exe',
            'app/server/HNMO.Startup.dll': 'dll',
            'app/web/wwwroot/index.html': '<html>',
            'app/Data/packs/a.hpk': 'pack',
            'save/database/PG_VERSION': '16',
            'save/hnmo-settings.json': '{"ServerName":"Keep"}',
            'save/logs/console.log': 'log',
        }.items():
            (folder / rel).parent.mkdir(parents=True, exist_ok=True)
            (folder / rel).write_text(text, encoding='utf-8')
        self.assertEqual(self.run_main(str(folder), '1.1.0', STAMP), 0)
        self.assertTrue((folder / 'app' / 'version.json').is_file())
        self.assertTrue((folder / 'app' / 'manifest.json').is_file())
        self.assertFalse((folder / 'manifest.json').exists())
        listed = {f['path'] for f in json.loads((folder / 'app' / 'manifest.json').read_text())['files']}
        self.assertIn('HNMO Server.exe', listed)
        self.assertIn('app/server/HNMO.Startup.dll', listed)
        self.assertIn('app/version.json', listed)
        self.assertIn('app/Data/packs/a.hpk', listed)
        self.assertNotIn('save/database/PG_VERSION', listed)
        self.assertNotIn('save/hnmo-settings.json', listed)
        self.assertNotIn('save/logs/console.log', listed)
        self.assertNotIn('app/manifest.json', listed)

    def test_version_json_is_listed_once_with_the_hash_of_its_bytes(self):
        folder = make_folder(self.root)
        (folder / 'version.json').write_text('{"version": "0.0.1"}')  # an old one from an earlier run
        meta_file = self.root / 'meta.json'
        meta_file.write_text(json.dumps(sample_metadata()))
        self.run_main(str(folder), '1.0.2', STAMP, '--build-metadata', str(meta_file))
        files = json.loads((folder / 'manifest.json').read_text())['files']
        entries = [f for f in files if f['path'] == 'version.json']
        self.assertEqual(len(entries), 1)
        data = (folder / 'version.json').read_bytes()
        self.assertEqual(entries[0]['sha256'], hashlib.sha256(data).hexdigest())
        self.assertEqual(entries[0]['size'], len(data))
        self.assertEqual([f['path'] for f in files], sorted(f['path'] for f in files))
        self.assertFalse(any(p['path'].startswith('save/') for p in files), 'the save folder is never listed')
        self.assertIn('web/wwwroot/x/manifest.json', [f['path'] for f in files], 'only the top manifest.json is left out')
        self.assertEqual([n for n in os.listdir(folder) if '.tmp-' in n], [], 'no temporary file is left')

    def test_the_same_input_gives_the_same_bytes(self):
        folder = make_folder(self.root)
        meta_file = self.root / 'meta.json'
        meta_file.write_text(json.dumps(sample_metadata()))
        self.run_main(str(folder), '1.0.2', STAMP, '--build-metadata', str(meta_file))
        first = ((folder / 'version.json').read_bytes(), (folder / 'manifest.json').read_bytes())
        self.run_main(str(folder), '1.0.2', STAMP, '--build-metadata', str(meta_file))
        self.assertEqual(first, ((folder / 'version.json').read_bytes(), (folder / 'manifest.json').read_bytes()))

    def test_version_only_then_the_manifest_keeps_the_signed_version_json(self):
        folder = make_folder(self.root)
        meta_file = self.root / 'meta.json'
        meta_file.write_text(json.dumps(sample_metadata()))
        self.run_main(str(folder), '1.0.2', STAMP, '--build-metadata', str(meta_file), '--version-only')
        self.assertFalse((folder / 'manifest.json').exists())
        signed = hashlib.sha256((folder / 'version.json').read_bytes()).hexdigest()
        self.run_main(str(folder), '1.0.2', STAMP, '--build-metadata', str(meta_file))
        entry = [f for f in json.loads((folder / 'manifest.json').read_text())['files'] if f['path'] == 'version.json'][0]
        self.assertEqual(entry['sha256'], signed)

    def test_a_metadata_only_change_changes_only_version_json(self):
        a, b = make_folder(self.root / 'a'), make_folder(self.root / 'b')
        for folder, sha in ((a, SHA), (b, 'f' * 40)):
            meta_file = folder.parent / 'meta.json'
            meta_file.write_text(json.dumps(sample_metadata(commitSha=sha, shortSha=sha[:12], buildId=f'20261205T010203Z-{sha[:12]}-1a2b3c4d')))
            self.run_main(str(folder), '1.0.2', STAMP, '--build-metadata', str(meta_file))
        fa = {f['path']: f['sha256'] for f in json.loads((a / 'manifest.json').read_text())['files']}
        fb = {f['path']: f['sha256'] for f in json.loads((b / 'manifest.json').read_text())['files']}
        self.assertEqual(sorted(p for p in fa if fa[p] != fb.get(p)), ['version.json'])

    def test_invalid_metadata_writes_nothing(self):
        folder = make_folder(self.root)
        meta_file = self.root / 'meta.json'
        meta_file.write_text(json.dumps(sample_metadata(commitSha='abc')))
        self.assertEqual(self.run_main(str(folder), '1.0.2', STAMP, '--build-metadata', str(meta_file)), 2)
        self.assertFalse((folder / 'version.json').exists())
        self.assertFalse((folder / 'manifest.json').exists())


class ValidateTests(unittest.TestCase):
    def test_a_complete_record_passes(self):
        bm.validate(sample_metadata())
        bm.validate(sample_metadata(source='ci', ciRunId='47379931107', ciRunAttempt='2', ciEventSha='a' * 40))
        bm.validate(sample_metadata(dirty=True, revisionState='dirty'))
        bm.validate(sample_metadata(commitSha=None, shortSha=None, dirty=None, revisionState='unverified', buildId='20261205T010203Z-nogit-1a2b3c4d'))

    def test_bad_records_are_refused(self):
        bad = [
            sample_metadata(commitSha=SHA.upper()), sample_metadata(commitSha=SHA[:39]), sample_metadata(shortSha=SHA[:7]),
            sample_metadata(builtAtUtc='2026-12-05 01:02:03'), sample_metadata(builtAtUtc='2026-13-05T01:02:03Z'),
            sample_metadata(dirty=True), sample_metadata(source='ci'), sample_metadata(source='ci', ciRunId='1', ciRunAttempt='1', dirty=True, revisionState='dirty'),
            sample_metadata(ciRunId='5'), sample_metadata(user='someone'), sample_metadata(packageTarget='C:\\Users\\x'),
            sample_metadata(revisionState='unverified'), sample_metadata(schemaVersion=2), sample_metadata(buildId='x'),
            sample_metadata(buildId=f'20261205T010203Z-{"f" * 12}-1a2b3c4d'),
            {k: v for k, v in sample_metadata().items() if k != 'dirty'},
        ]
        for meta in bad:
            with self.subTest(meta=meta), self.assertRaises(ValueError):
                bm.validate(meta)

    def test_platform_of_a_target(self):
        self.assertEqual(bm.platform_of('portable'), ('portable', 'multi'))
        self.assertEqual(bm.platform_of('win-x64'), ('windows', 'x64'))
        self.assertEqual(bm.platform_of('osx-arm64'), ('macos', 'arm64'))
        self.assertEqual(bm.platform_of('linux-x64'), ('linux', 'x64'))
        self.assertEqual(bm.platform_of('macos'), ('macos', 'multi'))


@unittest.skipUnless(HAS_GIT, 'git is not installed')
class PolicyTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.repo = os.path.realpath(self.tmp.name)
        self.git('init', '-q')
        self.git('config', 'user.email', 'test@example.invalid')
        self.git('config', 'user.name', 'test')
        self.git('config', 'core.autocrlf', 'false')
        for rel in ('server/a.cs', 'client/b.ts', 'VERSION'):
            os.makedirs(os.path.join(self.repo, os.path.dirname(rel) or '.'), exist_ok=True)
            Path(self.repo, rel).write_text('x\n')
        self.git('add', '-A')
        self.git('commit', '-q', '-m', 'init')
        self.head = self.git('rev-parse', 'HEAD').strip()

    def tearDown(self):
        self.tmp.cleanup()

    def git(self, *args):
        return subprocess.run(['git', '-C', self.repo, *args], check=True, capture_output=True, text=True).stdout

    def build(self, env=None, exclude=(), between=None, target='portable'):
        env = dict(env or {})
        state = quiet(bm.precheck, self.repo, target, list(exclude), env)
        state = json.loads(json.dumps(state))  # as it goes through the state file
        if between:
            between()
        return quiet(bm.finalize, self.repo, state, env, dt.datetime(2026, 12, 5, 1, 2, 3, tzinfo=dt.timezone.utc))

    def test_a_clean_local_build_records_the_checked_out_commit(self):
        meta = self.build()
        self.assertEqual(meta['commitSha'], self.head)
        self.assertEqual(meta['shortSha'], self.head[:12])
        self.assertEqual((meta['dirty'], meta['revisionState'], meta['source']), (False, 'clean', 'local'))
        self.assertEqual(meta['builtAtUtc'], '2026-12-05T01:02:03Z')
        self.assertIsNone(meta['ciRunId'])
        self.assertTrue(meta['buildId'].startswith('20') and f'-{self.head[:12]}-' in meta['buildId'])

    def test_every_build_gets_its_own_build_id(self):
        self.assertNotEqual(self.build()['buildId'], self.build()['buildId'])

    def test_a_changed_tracked_file_stops_a_local_build_without_the_override(self):
        Path(self.repo, 'server/a.cs').write_text('changed\n')
        with self.assertRaises(bm.PolicyError):
            self.build()
        meta = self.build({'HNMO_ALLOW_DIRTY_BUILD': '1'})
        self.assertEqual((meta['dirty'], meta['revisionState'], meta['commitSha']), (True, 'dirty', self.head))

    def test_an_untracked_build_input_is_a_change_but_a_root_download_is_not(self):
        Path(self.repo, 'pg.zip').write_text('download')
        os.makedirs(os.path.join(self.repo, 'pg-artifacts'))
        Path(self.repo, 'pg-artifacts/postgres.tar.gz').write_text('download')
        self.assertFalse(self.build()['dirty'])
        Path(self.repo, 'client/new.ts').write_text('x')
        with self.assertRaises(bm.PolicyError):
            self.build()

    def test_an_untracked_root_build_setting_is_a_change(self):
        Path(self.repo, 'Directory.Build.props').write_text('<Project/>')
        with self.assertRaises(bm.PolicyError):
            self.build()

    def test_the_output_folder_inside_the_repository_does_not_count(self):
        out = os.path.join(self.repo, 'client', 'dist-out')
        os.makedirs(out)
        Path(out, 'version.json').write_text('{}')
        self.assertFalse(self.build(exclude=[out])['dirty'])

    def ci_env(self, **extra):
        env = {'GITHUB_ACTIONS': 'true', 'GITHUB_RUN_ID': '47379931107', 'GITHUB_RUN_ATTEMPT': '2', 'GITHUB_SHA': self.head}
        env.update(extra)
        return env

    def test_a_dirty_ci_build_fails_even_with_the_override(self):
        Path(self.repo, 'server/a.cs').write_text('changed\n')
        with self.assertRaises(bm.PolicyError):
            self.build(self.ci_env(HNMO_ALLOW_DIRTY_BUILD='1'))

    def test_a_ci_build_records_its_run_and_the_event_commits_that_differ(self):
        event = Path(self.repo).parent / f'event-{os.getpid()}.json'
        event.write_text(json.dumps({'pull_request': {'head': {'sha': 'b' * 40}}}))
        try:
            meta = self.build(self.ci_env(GITHUB_SHA='a' * 40, GITHUB_EVENT_PATH=str(event)))
        finally:
            event.unlink()
        self.assertEqual((meta['source'], meta['ciRunId'], meta['ciRunAttempt']), ('ci', '47379931107', '2'))
        self.assertEqual(meta['commitSha'], self.head, 'the checked-out HEAD, not GITHUB_SHA')
        self.assertEqual(meta['ciEventSha'], 'a' * 40)
        self.assertEqual(meta['ciPullRequestHeadSha'], 'b' * 40)
        same = self.build(self.ci_env())
        self.assertNotIn('ciEventSha', same, 'recorded only when it differs')

    def test_a_build_that_changes_its_checkout_is_refused_in_ci_and_dirty_locally(self):
        touch = lambda: Path(self.repo, 'server/a.cs').write_text('generated\n')
        with self.assertRaises(bm.PolicyError):
            self.build(self.ci_env(), between=touch)
        self.git('checkout', '--', 'server/a.cs')
        with self.assertRaises(bm.PolicyError):
            self.build(between=touch)
        self.git('checkout', '--', 'server/a.cs')
        self.assertTrue(self.build({'HNMO_ALLOW_DIRTY_BUILD': '1'}, between=touch)['dirty'])

    def test_head_moving_during_the_build_is_refused(self):
        def commit():
            Path(self.repo, 'client/b.ts').write_text('y\n')
            self.git('commit', '-q', '-am', 'second')
        with self.assertRaises(bm.PolicyError):
            self.build(between=commit)

    def test_without_git_a_local_build_is_unverified_and_a_release_build_fails(self):
        plain = Path(self.repo).parent / f'plain-{os.getpid()}'
        plain.mkdir()
        try:
            meta = quiet(bm.finalize, str(plain), quiet(bm.precheck, str(plain), 'win-x64', [], {}), {})
            self.assertEqual((meta['commitSha'], meta['shortSha'], meta['dirty'], meta['revisionState']), (None, None, None, 'unverified'))
            self.assertIn('-nogit-', meta['buildId'])
            for env in ({'GITHUB_ACTIONS': 'true'}, {'HNMO_RELEASE_BUILD': '1'}):
                with self.subTest(env=env), self.assertRaises(bm.PolicyError):
                    quiet(bm.precheck, str(plain), 'win-x64', [], env)
        finally:
            plain.rmdir()

    def test_a_folder_inside_another_repository_is_not_taken_for_a_checkout(self):
        inner = os.path.join(self.repo, 'client', 'copy')
        os.makedirs(inner)
        meta = quiet(bm.finalize, inner, quiet(bm.precheck, inner, 'portable', [], {}), {})
        self.assertEqual(meta['revisionState'], 'unverified')

    def test_the_metadata_names_no_user_and_no_local_path(self):
        Path(self.repo, 'server/a.cs').write_text('changed\n')
        text = json.dumps(self.build({'HNMO_ALLOW_DIRTY_BUILD': '1'}))
        for secret in {self.repo, os.path.basename(self.repo), getpass.getuser(), os.path.expanduser('~')}:
            self.assertNotIn(secret.replace('\\', '\\\\'), text)
        self.assertNotIn('a.cs', text, 'the changed files are printed, not stored')

    def test_the_command_line_writes_one_validated_file(self):
        state, out = os.path.join(self.repo, '..', f's-{os.getpid()}.json'), os.path.join(self.repo, '..', f'm-{os.getpid()}.json')
        try:
            self.assertEqual(quiet(bm.main, ['precheck', '--repo', self.repo, '--target', 'win-x64', '--state', state]), 0)
            self.assertEqual(quiet(bm.main, ['finalize', '--repo', self.repo, '--state', state, '--out', out]), 0)
            meta = json.loads(Path(out).read_text())
            self.assertEqual((meta['platform'], meta['architecture'], meta['packageTarget']), ('windows', 'x64', 'win-x64'))
            self.assertEqual(quiet(bm.main, ['validate', out]), 0)
            Path(self.repo, 'server/a.cs').write_text('changed\n')
            self.assertEqual(quiet(bm.main, ['precheck', '--repo', self.repo, '--target', 'win-x64', '--state', state]), 3)
        finally:
            for f in (state, out):
                if os.path.exists(f):
                    os.unlink(f)


if __name__ == '__main__':
    unittest.main()
