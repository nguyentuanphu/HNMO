#!/usr/bin/env python3
"""Verify hnmo-package.yml and desktop-client.yml decouple macOS from Windows/Linux builds, signing, and release."""
from __future__ import annotations

import json
import re
import unittest
from pathlib import Path

try:
    import yaml  # type: ignore[import-not-found]
except ImportError:  # GitHub ubuntu-latest runners ship stdlib python3 without PyYAML
    yaml = None

REPO_ROOT = Path(__file__).resolve().parents[4]
PACKAGE_WORKFLOW = REPO_ROOT / '.github' / 'workflows' / 'hnmo-package.yml'
DESKTOP_WORKFLOW = REPO_ROOT / '.github' / 'workflows' / 'desktop-client.yml'

MACOS_JOBS = frozenset({
    'postgres-macos',
    'package-macos-folder',
    'sign-macos',
    'pack-macos-folder',
    'macos-package',
    'macos-start',
    'client-macos',
    'sign-client-macos',
    'release-macos',
})

NON_MACOS_PIPELINE_JOBS = (
    'postgres',
    'package',
    'package-per-os',
    'client',
    'sign-client',
    'sign',
    'sign-per-os',
    'unsigned',
    'pack-per-os-archives',
    'windows-start',
    'per-os-start',
    'linux-start',
    'linux-container-start',
    'release',
)


def _strip_quotes(value: str) -> str:
    value = value.strip()
    if len(value) >= 2 and value[0] == value[-1] and value[0] in ("'", '"'):
        return value[1:-1]
    return value


def _parse_inline_list(value: str) -> list[str]:
    inner = value.strip()[1:-1].strip()
    if not inner:
        return []
    return [_strip_quotes(item) for item in inner.split(',') if item.strip()]


def parse_workflow_jobs_stdlib(text: str) -> tuple[dict[str, str], dict[str, dict[str, object]]]:
    """Extract top-level permissions and each job's needs, runs-on, environment, permissions, and body text."""
    lines = text.splitlines()
    top_permissions: dict[str, str] = {}
    jobs: dict[str, dict[str, object]] = {}

    section = ''
    current_job: str | None = None
    in_needs_list = False
    in_job_permissions = False
    in_top_permissions = False
    job_lines: list[str] = []

    def finish_job() -> None:
        nonlocal current_job, job_lines
        if current_job is not None:
            jobs[current_job]['raw'] = '\n'.join(job_lines)
        current_job = None
        job_lines = []

    for raw_line in lines:
        stripped = raw_line.strip()
        if not stripped or stripped.startswith('#'):
            if current_job is not None:
                job_lines.append(raw_line)
            continue

        indent = len(raw_line) - len(raw_line.lstrip(' '))
        if indent == 0:
            finish_job()
            in_needs_list = False
            in_job_permissions = False
            in_top_permissions = False
            key = stripped.split(':', 1)[0].strip()
            section = key
            if key == 'permissions':
                in_top_permissions = True
            continue

        if section == 'permissions' and in_top_permissions and indent == 2 and ':' in stripped:
            k, v = stripped.split(':', 1)
            top_permissions[k.strip()] = _strip_quotes(v)
            continue

        if section != 'jobs':
            continue

        if indent == 2 and stripped.endswith(':'):
            finish_job()
            current_job = stripped[:-1].strip()
            jobs[current_job] = {
                'needs': [],
                'runs_on': '',
                'environment': '',
                'permissions': {},
                'raw': '',
            }
            in_needs_list = False
            in_job_permissions = False
            continue

        if current_job is None:
            continue

        job_lines.append(raw_line)
        job = jobs[current_job]

        if indent == 4:
            in_needs_list = False
            in_job_permissions = False
            if ':' in stripped:
                k, v = stripped.split(':', 1)
                k = k.strip()
                v = v.strip()
                if k == 'needs':
                    if not v:
                        in_needs_list = True
                    elif v.startswith('[') and v.endswith(']'):
                        job['needs'] = _parse_inline_list(v)
                    else:
                        job['needs'] = [_strip_quotes(v)]
                elif k == 'runs-on':
                    job['runs_on'] = _strip_quotes(v)
                elif k == 'environment':
                    job['environment'] = _strip_quotes(v)
                elif k == 'permissions' and not v:
                    in_job_permissions = True
        elif indent == 6:
            if in_needs_list and stripped.startswith('- '):
                cast_needs: list[str] = job['needs']  # type: ignore[assignment]
                cast_needs.append(_strip_quotes(stripped[2:]))
            elif in_job_permissions and ':' in stripped:
                k, v = stripped.split(':', 1)
                perms: dict[str, str] = job['permissions']  # type: ignore[assignment]
                perms[k.strip()] = _strip_quotes(v)

    finish_job()
    return top_permissions, jobs


def transitive_needs(jobs: dict[str, list[str]], start: str) -> set[str]:
    visited: set[str] = set()
    stack = list(jobs[start])
    while stack:
        dep = stack.pop()
        if dep in visited:
            continue
        if dep not in jobs:
            raise AssertionError(f'Job {start!r} depends on unknown job {dep!r}')
        visited.add(dep)
        stack.extend(jobs[dep])
    return visited


def find_macos_runner_jobs(jobs: dict[str, dict[str, object]]) -> set[str]:
    found: set[str] = set()
    for name, info in jobs.items():
        runs_on = str(info.get('runs_on', ''))
        raw = str(info.get('raw', ''))
        if 'macos' in runs_on.lower() or (
            'matrix.' in runs_on.lower() and re.search(r'["\'\[\s:]macos-\d', raw, re.IGNORECASE)
        ):
            found.add(name)
    return found


class WorkflowStructureTests(unittest.TestCase):
    def test_package_workflow_decouples_macos_from_windows_and_linux(self) -> None:
        raw = PACKAGE_WORKFLOW.read_text(encoding='utf-8')
        top_perms, stdlib_jobs = parse_workflow_jobs_stdlib(raw)

        self.assertEqual(top_perms, {'contents': 'read'})

        needs_map: dict[str, list[str]] = {
            name: list(info['needs'])  # type: ignore[arg-type]
            for name, info in stdlib_jobs.items()
        }

        if yaml is not None:
            parsed = yaml.safe_load(raw)
            self.assertEqual(parsed['permissions'], {'contents': 'read'})
            yaml_jobs = parsed['jobs']
            self.assertEqual(set(yaml_jobs.keys()), set(stdlib_jobs.keys()))
            for jname, jdef in yaml_jobs.items():
                raw_needs = jdef.get('needs', [])
                expected_needs = [raw_needs] if isinstance(raw_needs, str) else list(raw_needs)
                self.assertEqual(needs_map[jname], expected_needs, f'needs mismatch for {jname}')

        for m in re.finditer(r"fromJSON\('([^']*)'\)", raw):
            json.loads(m.group(1))

        macos_jobs = set(MACOS_JOBS) | find_macos_runner_jobs(stdlib_jobs)
        self.assertTrue(MACOS_JOBS.issubset(stdlib_jobs.keys()))
        self.assertEqual(
            find_macos_runner_jobs(stdlib_jobs),
            {'postgres-macos', 'macos-package', 'macos-start', 'client-macos', 'sign-client-macos'},
        )

        for job_name in NON_MACOS_PIPELINE_JOBS:
            self.assertIn(job_name, stdlib_jobs)
            closure = transitive_needs(needs_map, job_name)
            overlap = sorted(closure & macos_jobs)
            self.assertEqual(
                overlap,
                [],
                f'Non-macOS job {job_name!r} transitively needs macOS job(s): {overlap}',
            )

        # No macOS runner/target inside Linux/Windows jobs.
        self.assertNotIn('macos', str(stdlib_jobs['postgres']['raw']).lower())
        self.assertNotIn('macos', str(stdlib_jobs['package-per-os']['raw']).lower())
        self.assertNotIn('macos', str(stdlib_jobs['per-os-start']['raw']).lower())
        self.assertIn('HNMO_SKIP_MACOS: "1"', str(stdlib_jobs['release']['raw']))
        self.assertNotIn('name: HNMO-macos', str(stdlib_jobs['release']['raw']))
        self.assertNotRegex(str(stdlib_jobs['release']['raw']), r'files=\([^)]*HNMO-macos\.zip')

        # Independent macOS signing & release jobs preserve release-signing and main-only guards.
        self.assertEqual(stdlib_jobs['sign-macos']['environment'], 'release-signing')
        sign_macos_raw = str(stdlib_jobs['sign-macos']['raw'])
        self.assertIn("github.ref == 'refs/heads/main'", sign_macos_raw)
        self.assertIn("github.event_name == 'push' || github.event_name == 'workflow_dispatch'", sign_macos_raw)
        self.assertIn('--target macos', sign_macos_raw)

        rel_mac_raw = str(stdlib_jobs['release-macos']['raw'])
        self.assertEqual(
            stdlib_jobs['release-macos']['permissions'],
            {'contents': 'write', 'id-token': 'write'},
        )
        self.assertEqual(
            stdlib_jobs['release']['permissions'],
            {'contents': 'write', 'id-token': 'write'},
        )
        self.assertIn("github.ref == 'refs/heads/main'", rel_mac_raw)
        self.assertIn("github.event_name == 'push' || github.event_name == 'workflow_dispatch'", rel_mac_raw)
        self.assertIn('HNMO_MACOS_ONLY: "1"', rel_mac_raw)
        self.assertIn('verify-macos-zip.py --zip HNMO-macos.zip --folder per-os/macos/HNMO', rel_mac_raw)
        self.assertIn('publish-latest-macos.sh', rel_mac_raw)
        self.assertIn('per-os/macos/HNMO/manifest.json', rel_mac_raw)
        self.assertIn("steps.hub.outcome == 'success' && steps.hub.outputs.hub_accepted == 'true'", rel_mac_raw)
        self.assertIn('mirror-macos-release.sh', rel_mac_raw)
        self.assertIn('steps.hub.outputs.accepted_manifest_sha256', rel_mac_raw)
        hub_script = (REPO_ROOT / 'client' / 'web' / 'tools' / 'hnmo' / 'publish-latest-macos.sh').read_text(encoding='utf-8')
        mirror_script = (REPO_ROOT / 'client' / 'web' / 'tools' / 'hnmo' / 'mirror-macos-release.sh').read_text(encoding='utf-8')
        publish_script = (REPO_ROOT / 'client' / 'web' / 'tools' / 'hnmo' / 'publish-latest.sh').read_text(encoding='utf-8')
        self.assertIn('publish-latest.sh', hub_script)
        self.assertIn('--macos-manifest-sha256', hub_script)
        self.assertIn('--commit-sha', hub_script)
        self.assertIn('resp_commit_sha', publish_script)
        self.assertIn('release upload', mirror_script)
        self.assertIn('--clobber', mirror_script)
        self.assertIn('behind|ahead|diverged', mirror_script)
        self.assertIn('accepted_manifest_sha256', mirror_script)
        self.assertIn('verify-macos-zip.py', mirror_script)
        rel_mac_closure = transitive_needs(needs_map, 'release-macos')
        self.assertTrue({'sign-macos', 'macos-package', 'macos-start'}.issubset(rel_mac_closure))

        # The macOS game client: waited for, never required, uploaded after the server release, and its absence is said.
        self.assertIn('sign-client-macos', needs_map['release-macos'])
        rel_mac_if = re.search(r'^    if: (.*)$', rel_mac_raw, re.MULTILINE).group(1)  # type: ignore[union-attr]
        self.assertNotIn('client-macos', rel_mac_if)
        self.assertLess(rel_mac_raw.index('publish-latest-macos.sh'), rel_mac_raw.index('HNMO_MACOS_CLIENT_ONLY: "1"'))
        self.assertLess(rel_mac_raw.index('mirror-macos-release.sh'), rel_mac_raw.index('HNMO_MACOS_CLIENT_ONLY: "1"'))
        self.assertIn('::warning::HNMO-client-macos.zip is missing from this release', rel_mac_raw)

    def test_macos_client_build_follows_the_macos_rules_and_holds_no_secret(self) -> None:
        _, jobs = parse_workflow_jobs_stdlib(PACKAGE_WORKFLOW.read_text(encoding='utf-8'))
        raw = str(jobs['client-macos']['raw'])
        self.assertEqual(jobs['client-macos']['needs'], ['changes'])
        self.assertEqual(jobs['client-macos']['environment'], '')
        self.assertNotIn('secrets.', raw)

        def condition(name: str) -> str:
            return re.search(r'^    if: (.*)$', str(jobs[name]['raw']), re.MULTILINE).group(1)  # type: ignore[union-attr]

        self.assertEqual(condition('client-macos'), condition('postgres-macos'))
        for step in (
            'submodules: recursive',
            'cmake --preset macos-arm64',
            '-DOPENSSL_USE_STATIC_LIBS=TRUE',
            'libturbojpeg.a',
            'HNMO.ClientLauncher.MacOs.Tests.csproj',
            'test_package_client_macos.py',
            'package-client-macos.sh',
            'check-client-names.py HNMO-client-macos.zip',
            'check-s9-leak.py HNMO-client-macos.zip',
        ):
            self.assertIn(step, raw)

    def test_macos_client_is_signed_on_main_only_and_resealed_without_the_secret(self) -> None:
        _, jobs = parse_workflow_jobs_stdlib(PACKAGE_WORKFLOW.read_text(encoding='utf-8'))
        raw = str(jobs['sign-client-macos']['raw'])
        self.assertEqual(jobs['sign-client-macos']['environment'], 'release-signing')
        self.assertEqual(jobs['sign-client-macos']['needs'], ['client-macos', 'version-check'])
        sign_macos_if = re.search(r'^    if: (.*)$', str(jobs['sign-macos']['raw']), re.MULTILINE).group(1)  # type: ignore[union-attr]
        self.assertIn(
            sign_macos_if.replace(
                "needs.package.result == 'success' && needs.package-macos-folder.result", 'needs.client-macos.result'),
            raw,
        )
        # The file list is signed before the app is sealed again, and the zip after it.
        order = [raw.index(text) for text in (
            'sign-pak --official', 'sign-client-integrity --official', 'codesign --force --sign - app/HNMO.app',
            'verify-client-integrity --platform macos', 'ditto -c -k', 'sign-client --official', 'verify-client --zip',
        )]
        self.assertEqual(order, sorted(order))
        self.assertNotIn('codesign --force --sign - --deep', raw)
        for step in re.split(r'^      - ', raw, flags=re.MULTILINE)[1:]:
            if 'secrets.' in step:
                self.assertNotRegex(step, r'codesign|ditto|brew')

    def test_desktop_client_windows_job_does_not_need_macos(self) -> None:
        raw = DESKTOP_WORKFLOW.read_text(encoding='utf-8')
        _, stdlib_jobs = parse_workflow_jobs_stdlib(raw)
        needs_map = {
            name: list(info['needs'])  # type: ignore[arg-type]
            for name, info in stdlib_jobs.items()
        }
        macos_jobs = find_macos_runner_jobs(stdlib_jobs)
        self.assertEqual(macos_jobs, {'macos'})
        self.assertEqual(transitive_needs(needs_map, 'windows-x64') & macos_jobs, set())

    def test_version_check_skips_signing_and_release_when_already_published(self) -> None:
        raw = PACKAGE_WORKFLOW.read_text(encoding='utf-8')
        _, stdlib_jobs = parse_workflow_jobs_stdlib(raw)
        needs_map = {
            name: list(info['needs'])  # type: ignore[arg-type]
            for name, info in stdlib_jobs.items()
        }

        self.assertIn('version-check', stdlib_jobs)
        vc_raw = str(stdlib_jobs['version-check']['raw'])
        self.assertEqual(needs_map['version-check'], [])
        self.assertIn('already_published', vc_raw)
        self.assertIn('macos_already_published', vc_raw)
        self.assertIn('releases/$version/manifest.json', vc_raw)
        self.assertIn('/api/latest', vc_raw)
        self.assertIn('::notice::', vc_raw)

        for gated_job in ('sign-client', 'sign', 'sign-per-os', 'sign-macos', 'sign-client-macos', 'release', 'release-macos'):
            self.assertIn('version-check', needs_map[gated_job], f'{gated_job} must depend on version-check')
            self.assertIn(
                "needs.version-check.result == 'success'",
                str(stdlib_jobs[gated_job]['raw']),
                f'{gated_job} must not sign or release when version-check itself fails (e.g. bad VERSION)',
            )
            self.assertIn(
                "needs.version-check.outputs.already_published != 'true'",
                str(stdlib_jobs[gated_job]['raw']),
                f'{gated_job} must skip when VERSION is already published',
            )

        self.assertIn('version-check', needs_map['unsigned'])
        self.assertIn(
            "needs.version-check.outputs.already_published == 'true'",
            str(stdlib_jobs['unsigned']['raw']),
        )

        upload_script = (REPO_ROOT / 'client' / 'web' / 'tools' / 'hnmo' / 'upload-release.sh').read_text(encoding='utf-8')
        self.assertIn('version_conflict', upload_script)

    def test_hub_oidc_permissions_and_scripts_are_scoped_correctly(self) -> None:
        raw = PACKAGE_WORKFLOW.read_text(encoding='utf-8')
        top_perms, stdlib_jobs = parse_workflow_jobs_stdlib(raw)

        self.assertEqual(top_perms, {'contents': 'read'})
        expected_oidc = {'contents': 'write', 'id-token': 'write'}
        for jname, info in stdlib_jobs.items():
            perms = dict(info['permissions'])  # type: ignore[arg-type]
            if jname in ('release', 'release-macos'):
                self.assertEqual(perms, expected_oidc, f'{jname} must grant contents:write + id-token:write')
                self.assertEqual(info.get('environment'), 'release-signing', f'{jname} must run in environment: release-signing for Hub OIDC pin')
            else:
                self.assertNotIn('id-token', perms, f'{jname} must not grant id-token permission')

        publish_script = (REPO_ROOT / 'client' / 'web' / 'tools' / 'hnmo' / 'publish-latest.sh').read_text(encoding='utf-8')
        self.assertIn('ACTIONS_ID_TOKEN_REQUEST_URL', publish_script)
        self.assertIn('Authorization: Bearer', publish_script)
        self.assertIn('RELEASE_PUBLISH_KEY', publish_script)
        self.assertIn('401', publish_script)
        self.assertIn('403', publish_script)

        hub_macos_script = (REPO_ROOT / 'client' / 'web' / 'tools' / 'hnmo' / 'publish-latest-macos.sh').read_text(encoding='utf-8')
        self.assertIn('ACTIONS_ID_TOKEN_REQUEST_URL', hub_macos_script)
        self.assertIn('RELEASE_PUBLISH_KEY', hub_macos_script)

    def test_negative_control_detects_transitive_macos_dependency(self) -> None:
        graph = {
            'postgres-macos': [],
            'package': ['postgres-macos'],
            'sign': ['package'],
            'release': ['sign'],
        }
        self.assertIn('postgres-macos', transitive_needs(graph, 'release'))


if __name__ == '__main__':
    unittest.main()
