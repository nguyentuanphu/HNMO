#!/usr/bin/env python3
"""The build metadata of an HNMO package: which source built it (version.json / manifest.json "buildMetadata").

package-hnmo.sh calls it twice:

    build-metadata.py precheck --repo <repository root> --target <runtime> --state <state file> [--exclude <output folder>]
    build-metadata.py finalize --repo <repository root> --state <state file> --out <metadata.json>

precheck runs before anything is built. It reads the checked-out commit (git rev-parse HEAD) and the working tree
(git status --porcelain --untracked-files=all) and applies the dirty policy:
  - a CI build (GITHUB_ACTIONS=true) or a release build (HNMO_RELEASE_BUILD=1 or HNMO_OFFICIAL_RELEASE=1) of a
    changed tree fails;
  - a local build of a changed tree fails unless HNMO_ALLOW_DIRTY_BUILD=1, and is then marked dirty;
  - without git (no repository at the root, or no git program) a CI or release build fails and a local build is marked
    "unverified" with no commit: a SHA is never made up.
Untracked files count when they are build inputs: under server/ or client/, or the root files the build reads (VERSION,
PROJECT_ID.txt and the .NET/NuGet settings files). Other untracked files at the root (a CI job's downloads such as
pg.zip) and the output folder are listed but do not make the build dirty. Every tracked change counts. Files git ignores
inside the folders the package copies as they are (client/src/bin/Data, Data_S9, client/web/public but its rebuilt js/)
stop a CI or release build and are listed for a local one.

finalize runs after the last build step that can touch the repository. It checks the tree again (a build that changed
its own sources is treated like a dirty one), checks that HEAD did not move, and writes the metadata once, validated,
as one JSON object. The metadata holds no user name, local path, machine id or secret.
"""
from __future__ import annotations

import argparse
import datetime as _dt
import json
import os
import re
import secrets
import subprocess
import sys

SCHEMA_VERSION = 1
FIELDS = (
    'schemaVersion', 'buildId', 'commitSha', 'shortSha', 'builtAtUtc', 'dirty', 'revisionState', 'source',
    'packageTarget', 'platform', 'architecture', 'ciRunId', 'ciRunAttempt',
)
OPTIONAL_FIELDS = ('ciEventSha', 'ciPullRequestHeadSha')
ROOT_INPUT_FILES = {
    'version', 'project_id.txt', 'directory.build.props', 'directory.build.targets', 'directory.packages.props',
    'global.json', 'nuget.config',
}
INPUT_DIRS = ('server/', 'client/')
# Folders package-hnmo.sh copies into the package as they are on disk: a file git ignores there would enter the package
# without being in the commit (client/web/public/js is rebuilt from source by the build itself and is left out).
COPIED_INPUT_DIRS = ('client/src/bin/Data', 'client/src/bin/Data_S9', 'client/web/public')
REBUILT_IGNORED = ('client/web/public/js/',)
SHA_RE = re.compile(r'^[0-9a-f]{40}$')
SHORT_RE = re.compile(r'^[0-9a-f]{12}$')
TIME_RE = re.compile(r'^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}Z$')
BUILD_ID_RE = re.compile(r'^\d{8}T\d{6}Z-(?:[0-9a-f]{12}|nogit)-[0-9a-f]{8}$')
TARGET_RE = re.compile(r'^[a-z0-9][a-z0-9-]{0,31}$')
CI_NUMBER_RE = re.compile(r'^[0-9]{1,20}$')


class PolicyError(Exception):
    """The build must not go on."""


def truthy(name: str, env: dict[str, str]) -> bool:
    return env.get(name, '').strip().lower() in ('1', 'true', 'yes')


def is_ci(env: dict[str, str]) -> bool:
    return truthy('GITHUB_ACTIONS', env)


def platform_of(target: str) -> tuple[str, str]:
    """The system and processor a package target runs on (portable: every supported one)."""
    if target == 'portable':
        return 'portable', 'multi'
    if target == 'macos':
        return 'macos', 'multi'
    system, _, arch = target.partition('-')
    names = {'win': 'windows', 'linux': 'linux', 'osx': 'macos', 'linux-musl': 'linux-musl'}
    return names.get(system, system), (arch or 'unknown')


def git(repo: str, *args: str) -> str:
    result = subprocess.run(['git', '-C', repo, *args], capture_output=True, check=False)
    if result.returncode != 0:
        raise OSError(result.stderr.decode('utf-8', 'replace').strip() or f'git {args[0]} failed')
    return result.stdout.decode('utf-8', 'replace')


def repository_of(repo: str) -> bool:
    """Whether repo is itself the top of a git work tree (not a folder inside another repository)."""
    try:
        top = git(repo, 'rev-parse', '--show-toplevel').strip()
    except (OSError, FileNotFoundError):
        return False
    try:
        return os.path.samefile(top, repo)
    except OSError:
        return False


def parse_porcelain(raw: str) -> list[tuple[str, str]]:
    """(status, path) of git status --porcelain -z; a rename gives its new path."""
    entries: list[tuple[str, str]] = []
    parts = raw.split('\0')
    i = 0
    while i < len(parts):
        item = parts[i]
        i += 1
        if len(item) < 4:
            continue
        status, path = item[:2], item[3:]
        if status[0] in 'RC':
            i += 1  # the old path follows
        entries.append((status, path))
    return entries


def relative_inside(path: str, repo: str) -> str | None:
    """The repository-relative path (forward slashes) of a folder inside the repository, else None."""
    try:
        rel = os.path.relpath(os.path.realpath(path), os.path.realpath(repo))
    except ValueError:  # another drive
        return None
    if rel == '.' or rel.startswith('..'):
        return None if rel.startswith('..') else ''
    return rel.replace(os.sep, '/').rstrip('/') + '/'


def classify(entries: list[tuple[str, str]], excluded: list[str]) -> tuple[list[str], list[str]]:
    """Splits the changes into those that make the build dirty and those outside the build inputs."""
    dirty: list[str] = []
    outside: list[str] = []
    for status, path in entries:
        if any(path == e.rstrip('/') or path.startswith(e) for e in excluded if e):
            continue
        if status != '??':
            dirty.append(f'{status} {path}')
        elif path.startswith(INPUT_DIRS) or ('/' not in path and path.lower() in ROOT_INPUT_FILES):
            dirty.append(f'{status} {path}')
        else:
            outside.append(path)
    return dirty, outside


def tree_state(repo: str, excluded: list[str]) -> dict:
    head = git(repo, 'rev-parse', 'HEAD').strip().lower()
    if not SHA_RE.match(head):
        raise OSError(f'git rev-parse HEAD gave no commit SHA: {head!r}')
    raw = git(repo, 'status', '--porcelain', '--untracked-files=all', '-z')
    dirty, outside = classify(parse_porcelain(raw), excluded)
    return {'head': head, 'dirty': dirty, 'outside': outside}


def ignored_inputs(repo: str) -> list[str]:
    """Files git ignores inside the folders the package copies as they are (they would ship without being committed)."""
    raw = git(repo, 'ls-files', '--others', '--ignored', '--exclude-standard', '-z', '--', *COPIED_INPUT_DIRS)
    return [p for p in raw.split('\0') if p and not p.startswith(REBUILT_IGNORED)]


def utc_now() -> _dt.datetime:
    return _dt.datetime.now(_dt.timezone.utc).replace(microsecond=0)


def precheck(repo: str, target: str, excluded_dirs: list[str], env: dict[str, str]) -> dict:
    if not TARGET_RE.match(target):
        raise PolicyError(f'Unknown package target {target!r}.')
    ci = is_ci(env)
    # An official (signed) release is a release build too: HNMO_ALLOW_DIRTY_BUILD never applies to it.
    release = ci or truthy('HNMO_RELEASE_BUILD', env) or truthy('HNMO_OFFICIAL_RELEASE', env)
    excluded = [rel for rel in (relative_inside(d, repo) for d in excluded_dirs) if rel]
    started = utc_now()
    state: dict = {'repo_ok': False, 'ci': ci, 'release': release, 'target': target, 'excluded': excluded,
                   'started': started.strftime('%Y-%m-%dT%H:%M:%SZ')}
    if not repository_of(repo):
        if release:
            raise PolicyError('No git repository at the source root: a CI or release build needs the checked-out commit.')
        print('WARNING: no git repository at the source root: this build is marked UNVERIFIED (no commit).', file=sys.stderr)
        state['buildId'] = f"{started.strftime('%Y%m%dT%H%M%SZ')}-nogit-{secrets.token_hex(4)}"
        return state
    tree = tree_state(repo, excluded)
    state.update(repo_ok=True, head=tree['head'], pre_dirty=tree['dirty'])
    state['buildId'] = f"{started.strftime('%Y%m%dT%H%M%SZ')}-{tree['head'][:12]}-{secrets.token_hex(4)}"
    for path in tree['outside']:
        print(f'note: untracked, not a build input: {path}', file=sys.stderr)
    ignored = ignored_inputs(repo)
    if ignored:
        listing = '\n  '.join(ignored[:20])
        if release:
            raise PolicyError(f'{len(ignored)} file(s) ignored by git are in folders the package copies; a CI or release '
                              f'build takes only committed files:\n  {listing}')
        print(f'note: {len(ignored)} file(s) ignored by git will be copied into this local package (not in the commit; '
              f'the manifest records their hashes):\n  {listing}', file=sys.stderr)
    if tree['dirty']:
        listing = '\n  '.join(tree['dirty'][:50])
        if ci:
            raise PolicyError(f'The checkout has changes: a CI build of a changed tree is refused.\n  {listing}')
        if release:
            raise PolicyError(f'The checkout has changes: a release build of a changed tree is refused.\n  {listing}')
        if not truthy('HNMO_ALLOW_DIRTY_BUILD', env):
            raise PolicyError('The checkout has changes (commit or stash them, or set HNMO_ALLOW_DIRTY_BUILD=1 to build '
                              f'a package marked DIRTY):\n  {listing}')
        print(f'WARNING: building a changed tree (HNMO_ALLOW_DIRTY_BUILD=1): the package is marked DIRTY.\n  {listing}', file=sys.stderr)
    return state


def ci_fields(head: str | None, env: dict[str, str]) -> dict:
    """ciRunId / ciRunAttempt, and the event's commits when they are not the checked-out one."""
    if not is_ci(env):
        return {'ciRunId': None, 'ciRunAttempt': None}
    run_id = env.get('GITHUB_RUN_ID', '').strip()
    attempt = env.get('GITHUB_RUN_ATTEMPT', '').strip()
    if not CI_NUMBER_RE.match(run_id) or not CI_NUMBER_RE.match(attempt):
        raise PolicyError('A CI build needs GITHUB_RUN_ID and GITHUB_RUN_ATTEMPT.')
    fields: dict = {'ciRunId': run_id, 'ciRunAttempt': attempt}
    event_sha = env.get('GITHUB_SHA', '').strip().lower()
    if SHA_RE.match(event_sha) and event_sha != head:
        fields['ciEventSha'] = event_sha
    event_path = env.get('GITHUB_EVENT_PATH', '')
    if event_path and os.path.isfile(event_path):
        try:
            with open(event_path, encoding='utf-8') as f:
                pr_head = ((json.load(f).get('pull_request') or {}).get('head') or {}).get('sha') or ''
        except (OSError, ValueError, AttributeError):
            pr_head = ''
        pr_head = str(pr_head).lower()
        if SHA_RE.match(pr_head) and pr_head != head:
            fields['ciPullRequestHeadSha'] = pr_head
    return fields


def finalize(repo: str, state: dict, env: dict[str, str], now: _dt.datetime | None = None) -> dict:
    ci, release, target = state['ci'], state['release'], state['target']
    system, arch = platform_of(target)
    built = (now or utc_now()).strftime('%Y-%m-%dT%H:%M:%SZ')
    if not state['repo_ok']:
        if release:
            raise PolicyError('No git repository at the source root.')
        meta = {'commitSha': None, 'shortSha': None, 'dirty': None, 'revisionState': 'unverified'}
        head = None
    else:
        tree = tree_state(repo, state['excluded'])
        head = tree['head']
        if head != state['head']:
            raise PolicyError(f"HEAD moved during the build ({state['head'][:12]} -> {head[:12]}): build again.")
        changed_by_build = sorted(set(tree['dirty']) - set(state['pre_dirty']))
        if changed_by_build:
            listing = '\n  '.join(changed_by_build[:50])
            if release:
                raise PolicyError(f'The build changed the checkout:\n  {listing}')
            if not truthy('HNMO_ALLOW_DIRTY_BUILD', env):
                raise PolicyError('The build changed the checkout (set HNMO_ALLOW_DIRTY_BUILD=1 to keep a package '
                                  f'marked DIRTY):\n  {listing}')
            print(f'WARNING: the build changed the checkout: the package is marked DIRTY.\n  {listing}', file=sys.stderr)
        dirty = bool(state['pre_dirty'] or tree['dirty'])
        meta = {'commitSha': head, 'shortSha': head[:12], 'dirty': dirty, 'revisionState': 'dirty' if dirty else 'clean'}
    result = {
        'schemaVersion': SCHEMA_VERSION,
        'buildId': state['buildId'],
        'commitSha': meta['commitSha'],
        'shortSha': meta['shortSha'],
        'builtAtUtc': built,
        'dirty': meta['dirty'],
        'revisionState': meta['revisionState'],
        'source': 'ci' if ci else 'local',
        'packageTarget': target,
        'platform': system,
        'architecture': arch,
    }
    result.update(ci_fields(head, env))
    validate(result)
    return result


def validate(meta: object) -> None:
    """Raises ValueError unless meta is a complete, consistent buildMetadata object of this schema."""
    if not isinstance(meta, dict):
        raise ValueError('buildMetadata must be an object')
    keys = set(meta)
    missing = [k for k in FIELDS if k not in keys]
    unknown = sorted(keys - set(FIELDS) - set(OPTIONAL_FIELDS))
    if missing or unknown:
        raise ValueError(f'buildMetadata fields: missing {missing}, unknown {unknown}')
    if meta['schemaVersion'] != SCHEMA_VERSION or isinstance(meta['schemaVersion'], bool):
        raise ValueError('schemaVersion')
    if not isinstance(meta['buildId'], str) or not BUILD_ID_RE.match(meta['buildId']):
        raise ValueError('buildId')
    if not isinstance(meta['builtAtUtc'], str) or not TIME_RE.match(meta['builtAtUtc']):
        raise ValueError('builtAtUtc must be ISO 8601 UTC like 2026-12-05T01:02:03Z')
    _dt.datetime.strptime(meta['builtAtUtc'], '%Y-%m-%dT%H:%M:%SZ')
    if meta['source'] not in ('local', 'ci'):
        raise ValueError('source')
    for key in ('packageTarget', 'platform', 'architecture'):
        if not isinstance(meta[key], str) or not TARGET_RE.match(meta[key]):
            raise ValueError(key)
    state = meta['revisionState']
    if state == 'unverified':
        if meta['commitSha'] is not None or meta['shortSha'] is not None or meta['dirty'] is not None:
            raise ValueError('an unverified build has no commit and no dirty flag')
        if meta['source'] == 'ci':
            raise ValueError('a CI build is never unverified')
        if '-nogit-' not in meta['buildId']:
            raise ValueError('buildId of an unverified build')
    elif state in ('clean', 'dirty'):
        sha = meta['commitSha']
        if not isinstance(sha, str) or not SHA_RE.match(sha):
            raise ValueError('commitSha must be the full 40-digit lower-case SHA')
        if meta['shortSha'] != sha[:12] or not SHORT_RE.match(meta['shortSha']):
            raise ValueError('shortSha must be the first 12 digits of commitSha')
        if meta['dirty'] is not (state == 'dirty'):
            raise ValueError('dirty and revisionState disagree')
        if meta['source'] == 'ci' and meta['dirty']:
            raise ValueError('a CI build is never dirty')
        if f'-{sha[:12]}-' not in meta['buildId']:
            raise ValueError('buildId names another commit')
    else:
        raise ValueError('revisionState')
    if meta['source'] == 'ci':
        for key in ('ciRunId', 'ciRunAttempt'):
            if not isinstance(meta[key], str) or not CI_NUMBER_RE.match(meta[key]):
                raise ValueError(key)
    elif meta['ciRunId'] is not None or meta['ciRunAttempt'] is not None or any(k in meta for k in OPTIONAL_FIELDS):
        raise ValueError('a local build has no CI fields')
    for key in OPTIONAL_FIELDS:
        if key in meta and (not isinstance(meta[key], str) or not SHA_RE.match(meta[key])):
            raise ValueError(key)


def write_json_atomic(path: str, data: object) -> None:
    folder = os.path.dirname(os.path.abspath(path))
    tmp = os.path.join(folder, f'.{os.path.basename(path)}.tmp-{os.getpid()}')
    with open(tmp, 'w', encoding='utf-8', newline='\n') as f:
        json.dump(data, f, indent=2)
        f.write('\n')
    os.replace(tmp, path)


def main(argv: list[str]) -> int:
    parser = argparse.ArgumentParser(description=__doc__.split('\n', 1)[0])
    sub = parser.add_subparsers(dest='command', required=True)
    pre = sub.add_parser('precheck')
    pre.add_argument('--repo', required=True)
    pre.add_argument('--target', required=True)
    pre.add_argument('--state', required=True)
    pre.add_argument('--exclude', action='append', default=[])
    fin = sub.add_parser('finalize')
    fin.add_argument('--repo', required=True)
    fin.add_argument('--state', required=True)
    fin.add_argument('--out', required=True)
    val = sub.add_parser('validate')
    val.add_argument('file')
    args = parser.parse_args(argv)
    env = dict(os.environ)
    try:
        if args.command == 'precheck':
            state = precheck(os.path.abspath(args.repo), args.target, args.exclude, env)
            write_json_atomic(args.state, state)
            print(f"Build {state['buildId']} ({'commit ' + state['head'] if state.get('head') else 'no commit: UNVERIFIED'})")
        elif args.command == 'finalize':
            with open(args.state, encoding='utf-8') as f:
                state = json.load(f)
            meta = finalize(os.path.abspath(args.repo), state, env)
            write_json_atomic(args.out, meta)
            print(f"Build metadata: {meta['buildId']}, {meta['revisionState']}, {meta['source']}")
        else:
            with open(args.file, encoding='utf-8') as f:
                validate(json.load(f))
    except PolicyError as e:
        print(f'ERROR: {e}', file=sys.stderr)
        return 3
    except (OSError, ValueError) as e:
        print(f'ERROR: build metadata: {e}', file=sys.stderr)
        return 2
    return 0


if __name__ == '__main__':
    sys.exit(main(sys.argv[1:]))
