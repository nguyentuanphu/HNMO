#!/usr/bin/env python3
"""Signs and verifies an HNMO folder: the installed integrity manifest and the signed update manifest (Ed25519).

    package-signing.py sign   --folder <HNMO folder> --target <runtime> [--trusted-public-key <pem>] [--official]
    package-signing.py verify --folder <HNMO folder> --target <runtime> [--public-key <pem> ...] [--revoked-key-id <id> ...]
    package-signing.py integrity-files --folder <HNMO folder> --target <runtime>
    package-signing.py key-id <public key pem>

The private key comes from HNMO_SIGNING_KEY (PEM text) or HNMO_SIGNING_KEY_FILE (a path), never from an argument. A key
given as text is written to a private temporary folder (mode 0700, file 0600) that is removed on every exit path; the
signatures are made in the same folder, so no shared, predictable temporary name is used. Nothing of the key is printed.

sign, in this order (version.json must already be final; its bytes are never rewritten):
  1. lists the security-sensitive immutable files that exist in the folder (exact names read from the directory, so a
     Windows package lists server/HNMO.Startup.exe and never an extensionless alias that is not there), fails when a
     required file of the target is missing or two paths collide after case folding;
  2. writes server/HNMO.integrity.json and signs its exact bytes into server/HNMO.integrity.sig (base64, as before);
  3. writes manifest.json again (write-update-manifest.py: the integrity files are listed with their final hashes);
  4. signs the exact bytes of manifest.json into manifest.json.sig (JSON: schemaVersion, algorithm, keyId, signature);
  5. verifies both signatures and every listed hash, size and executable flag against the folder.
The update manifest and its signature leave out manifest.json and manifest.json.sig (no circular hash); the integrity
manifest is made first and is listed in the update manifest like any other file.

--official (or HNMO_OFFICIAL_RELEASE=1): a missing key fails, and the key must be the one whose public half is embedded
in the server and the launcher (client/web/tools/hnmo/integrity-pub.pem); --trusted-public-key is refused. Without
--official a test key may be named with --trusted-public-key (a disposable key for local tests; never shipped).

verify without --public-key trusts what the launcher embeds: hnmo/integrity-pub.pem and hnmo/update-keys/*.pem, less
the key ids listed in hnmo/update-keys/revoked.txt (a revoked id is refused even when its key is named).

Exit codes: 0 done, 2 usage or input, 3 policy (official build without the authorized key), 4 verification failed.
"""
from __future__ import annotations

import argparse
import base64
import datetime as _dt
import hashlib
import importlib.util
import json
import os
import shutil
import subprocess
import sys
import tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
EMBEDDED_PUBLIC_KEY = os.path.join(HERE, 'hnmo', 'integrity-pub.pem')
UPDATE_KEYS_DIR = os.path.join(HERE, 'hnmo', 'update-keys')
INTEGRITY_JSON = 'server/HNMO.integrity.json'
INTEGRITY_SIG = 'server/HNMO.integrity.sig'
MANIFEST = 'manifest.json'
MANIFEST_SIG = 'manifest.json.sig'
SIGNATURE_SCHEMA = 1

# Files that are listed when they exist (the launcher scripts and the .NET start-up files decide what runs).
OPTIONAL_TOP = ('start-hnmo.sh', 'stop-hnmo.sh', 'Start HNMO.command', 'Start HNMO.bat')
OPTIONAL_SERVER = ('HNMO.Startup.deps.json', 'HNMO.Startup.runtimeconfig.json')
OPTIONAL_WEB = ('HNMO.dll', 'HNMO.deps.json', 'HNMO.runtimeconfig.json')
LAUNCHER_SUFFIXES = ('.ps1', '.vbs')
MAIN_BUNDLES = ('web/wwwroot/js/main.min.js', 'web/wwwroot/js/main.js')


class PolicyError(Exception):
    """The build must not go on (official signing rules)."""


class VerifyError(Exception):
    """A signature, a hash or the file set does not match."""


def _writer():
    spec = importlib.util.spec_from_file_location('write_update_manifest', os.path.join(HERE, 'write-update-manifest.py'))
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def truthy(name: str, env: dict[str, str]) -> bool:
    return env.get(name, '').strip().lower() in ('1', 'true', 'yes')


def sha256_file(path: str) -> str:
    digest = hashlib.sha256()
    with open(path, 'rb') as f:
        for chunk in iter(lambda: f.read(1 << 20), b''):
            digest.update(chunk)
    return digest.hexdigest()


def entries_of(folder: str, rel_dir: str) -> dict[str, str]:
    """The regular files directly in folder/rel_dir by their exact names (the directory's own listing, no aliases)."""
    full = os.path.join(folder, rel_dir) if rel_dir else folder
    try:
        with os.scandir(full) as it:
            return {e.name: e.name for e in it if e.is_file(follow_symlinks=False)}
    except FileNotFoundError:
        return {}


def required_files(target: str) -> list[str]:
    """The program files a package of this target must have (derived from how package-hnmo.sh publishes it)."""
    if target == 'portable':
        # Portable: framework-dependent; the app hosts of the build machine are removed, the .dll files start it.
        return ['server/HNMO.Startup.dll', 'web/HNMO.dll']
    if target.startswith('win-'):
        return ['server/HNMO.Startup.exe', 'server/HNMO.Startup.dll', 'web/HNMO.exe']
    if target.startswith(('linux-', 'osx-')):
        return ['server/HNMO.Startup', 'server/HNMO.Startup.dll', 'web/HNMO']
    raise ValueError(f'unknown package target {target!r}')


def integrity_files(folder: str, target: str) -> list[str]:
    """The security-sensitive immutable files of the folder, exact paths, sorted; raises on a missing or colliding one."""
    names = {d: entries_of(folder, d) for d in ('', 'server', 'web', 'launcher', 'web/wwwroot/js')}

    def exists(rel: str) -> bool:
        d, _, n = rel.rpartition('/')
        return n in names.get(d, entries_of(folder, d))

    required = required_files(target)
    missing = [r for r in required if not exists(r)]
    if missing:
        raise VerifyError(f'required program files missing for {target}: {", ".join(missing)}')
    files = list(required)
    files += [f'server/{n}' for n in sorted(names['server']) if n.startswith('HNMO.') and n.endswith('.dll')]
    files += [f'server/{n}' for n in OPTIONAL_SERVER if n in names['server']]
    files += [f'web/{n}' for n in OPTIONAL_WEB if n in names['web']]
    files += [n for n in OPTIONAL_TOP if n in names['']]
    files += [f'launcher/{n}' for n in sorted(names['launcher']) if n.lower().endswith(LAUNCHER_SUFFIXES)]
    bundle = next((b for b in MAIN_BUNDLES if exists(b)), None)
    if bundle is None:
        raise VerifyError('the web client bundle (web/wwwroot/js/main.min.js or main.js) is missing')
    files.append(bundle)
    if not exists('version.json'):
        raise VerifyError('version.json is missing')
    files.append('version.json')
    return check_unique(files)


def check_unique(paths: list[str]) -> list[str]:
    """Drops exact duplicates; raises when two different paths are the same file on a case-insensitive system."""
    seen: dict[str, str] = {}
    out: list[str] = []
    for p in paths:
        key = p.replace('\\', '/').casefold()
        if key in seen:
            if seen[key] != p:
                raise VerifyError(f'paths collide after case folding: {seen[key]} and {p}')
            continue
        seen[key] = p
        out.append(p)
    return sorted(out)


def integrity_bytes(folder: str, files: list[str], project_id: str, stamp: str, created: str) -> bytes:
    """The integrity manifest in the format the server has always read (projectId, buildStamp, created, algorithm, files)."""
    lines = ['{', f'  "projectId": {json.dumps(project_id)},', f'  "buildStamp": {json.dumps(stamp)},',
             f'  "created": {json.dumps(created)},', '  "algorithm": "SHA-256",', '  "files": [']
    for i, rel in enumerate(files):
        sep = ',' if i < len(files) - 1 else ''
        lines.append(f'    {{ "path": {json.dumps(rel)}, "sha256": "{sha256_file(os.path.join(folder, rel))}" }}{sep}')
    lines += ['  ]', '}']
    return ('\n'.join(lines) + '\n').encode('utf-8')


def pem_der(pem: bytes) -> bytes:
    body = b''.join(line.strip() for line in pem.splitlines() if line.strip() and not line.startswith(b'-----'))
    return base64.b64decode(body, validate=True)


def key_id(public_pem: bytes) -> str:
    """The id of a public key: the first 16 hex digits of the SHA-256 of its DER (SubjectPublicKeyInfo) bytes."""
    return hashlib.sha256(pem_der(public_pem)).hexdigest()[:16]


def openssl() -> str:
    found = shutil.which('openssl')
    if not found:
        raise OSError('openssl is not installed')
    return found


def run(args: list[str], data: bytes | None = None) -> bytes:
    result = subprocess.run(args, input=data, capture_output=True, check=False)
    if result.returncode != 0:
        # openssl's message names files, never key bytes.
        raise OSError(result.stderr.decode('utf-8', 'replace').strip().splitlines()[-1:] or ['openssl failed'])
    return result.stdout


class SigningKey:
    """The private key in a private temporary folder for the lifetime of the with-block."""

    def __init__(self, env: dict[str, str]):
        self._env = env
        self.work = ''
        self.path = ''

    def __enter__(self) -> 'SigningKey':
        old = os.umask(0o077)
        try:
            self.work = tempfile.mkdtemp(prefix='hnmo-sign-')
        finally:
            os.umask(old)
        os.chmod(self.work, 0o700)
        if self._env.get('HNMO_SIGNING_KEY_FILE', '').strip():
            self.path = self._env['HNMO_SIGNING_KEY_FILE'].strip()
            if not os.path.isfile(self.path):
                raise PolicyError('HNMO_SIGNING_KEY_FILE does not name a file')
        elif self._env.get('HNMO_SIGNING_KEY', '').strip():
            self.path = os.path.join(self.work, 'key.pem')
            fd = os.open(self.path, os.O_WRONLY | os.O_CREAT | os.O_EXCL, 0o600)
            with os.fdopen(fd, 'w', encoding='ascii', newline='\n') as f:
                f.write(self._env['HNMO_SIGNING_KEY'].strip() + '\n')
        return self

    def __exit__(self, *exc) -> None:
        if self.work:
            shutil.rmtree(self.work, ignore_errors=True)

    @property
    def present(self) -> bool:
        return bool(self.path)

    def public_pem(self) -> bytes:
        return run([openssl(), 'pkey', '-in', self.path, '-pubout'])

    def sign(self, data: bytes) -> bytes:
        msg = os.path.join(self.work, 'msg.bin')
        sig = os.path.join(self.work, 'sig.bin')
        with open(msg, 'wb') as f:
            f.write(data)
        try:
            run([openssl(), 'pkeyutl', '-sign', '-inkey', self.path, '-rawin', '-in', msg, '-out', sig])
            with open(sig, 'rb') as f:
                return f.read()
        finally:
            for p in (msg, sig):
                if os.path.exists(p):
                    os.remove(p)


def verify_signature(data: bytes, signature: bytes, public_pem: bytes) -> bool:
    work = tempfile.mkdtemp(prefix='hnmo-verify-')
    try:
        paths = {}
        for name, content in (('pub.pem', public_pem), ('msg.bin', data), ('sig.bin', signature)):
            paths[name] = os.path.join(work, name)
            with open(paths[name], 'wb') as f:
                f.write(content)
        result = subprocess.run([openssl(), 'pkeyutl', '-verify', '-pubin', '-inkey', paths['pub.pem'], '-rawin',
                                 '-in', paths['msg.bin'], '-sigfile', paths['sig.bin']], capture_output=True, check=False)
        return result.returncode == 0
    finally:
        shutil.rmtree(work, ignore_errors=True)


def signature_file_bytes(signature: bytes, public_pem: bytes) -> bytes:
    data = {'schemaVersion': SIGNATURE_SCHEMA, 'algorithm': 'Ed25519', 'keyId': key_id(public_pem),
            'signature': base64.b64encode(signature).decode('ascii')}
    return (json.dumps(data, separators=(',', ':')) + '\n').encode('utf-8')


def parse_signature_file(raw: bytes) -> tuple[str, bytes]:
    try:
        data = json.loads(raw.decode('utf-8'))
    except (UnicodeDecodeError, ValueError) as e:
        raise VerifyError(f'{MANIFEST_SIG} is not JSON') from e
    if not isinstance(data, dict) or data.get('schemaVersion') != SIGNATURE_SCHEMA or data.get('algorithm') != 'Ed25519':
        raise VerifyError(f'{MANIFEST_SIG}: unknown schema or algorithm')
    kid, sig = data.get('keyId'), data.get('signature')
    if not isinstance(kid, str) or len(kid) != 16 or not isinstance(sig, str):
        raise VerifyError(f'{MANIFEST_SIG}: keyId or signature missing')
    try:
        raw_sig = base64.b64decode(sig, validate=True)
    except ValueError as e:
        raise VerifyError(f'{MANIFEST_SIG}: signature is not base64') from e
    if len(raw_sig) != 64:
        raise VerifyError(f'{MANIFEST_SIG}: an Ed25519 signature has 64 bytes')
    return kid, raw_sig


def read(folder: str, rel: str) -> bytes:
    with open(os.path.join(folder, rel), 'rb') as f:
        return f.read()


def write_atomic(path: str, data: bytes) -> None:
    tmp = f'{path}.tmp-{os.getpid()}'
    with open(tmp, 'wb') as f:
        f.write(data)
        f.flush()
        os.fsync(f.fileno())
    os.replace(tmp, path)


def authorized_public_key(key: SigningKey, official: bool, trusted: str | None) -> bytes:
    """The public half of the signing key, checked against the authorized key (official) or the named test key."""
    public = key.public_pem()
    if official:
        if trusted:
            raise PolicyError('an official build is signed only with the authorized key (no --trusted-public-key)')
        with open(EMBEDDED_PUBLIC_KEY, 'rb') as f:
            embedded = f.read()
        if pem_der(public) != pem_der(embedded):
            raise PolicyError('the signing key is not the authorized key: its public half differs from the embedded '
                              'integrity-pub.pem (wrong or rotated key)')
        return embedded
    if trusted:
        with open(trusted, 'rb') as f:
            named = f.read()
        if pem_der(public) != pem_der(named):
            raise PolicyError('the signing key does not match --trusted-public-key')
    elif os.path.isfile(EMBEDDED_PUBLIC_KEY):
        with open(EMBEDDED_PUBLIC_KEY, 'rb') as f:
            if pem_der(public) != pem_der(f.read()):
                print('WARNING: signed with a key the shipped server and launcher do not trust (a test key): this folder '
                      'reports an invalid signature when it runs.', file=sys.stderr)
    return public


def sign_folder(folder: str, target: str, env: dict[str, str], official: bool, trusted: str | None) -> dict:
    writer = _writer()
    version_path = os.path.join(folder, 'version.json')
    if not os.path.isfile(version_path):
        raise VerifyError('version.json is missing: write it before signing')
    version_raw = read(folder, 'version.json')
    version_doc = json.loads(version_raw.decode('utf-8'))
    version, stamp, metadata = version_doc.get('version'), version_doc.get('build'), version_doc.get('buildMetadata')
    if not isinstance(version, str) or not isinstance(stamp, str):
        raise VerifyError('version.json needs "version" and "build"')
    if metadata is not None and metadata.get('packageTarget') != target:
        raise VerifyError(f'version.json was built for {metadata.get("packageTarget")!r}, not {target!r}')
    project_id = stamp.split('-', 1)[1].rsplit('-', 1)[0] if stamp.count('-') >= 2 else ''
    with SigningKey(env) as key:
        if not key.present:
            if official:
                raise PolicyError('an official release must be signed: HNMO_SIGNING_KEY or HNMO_SIGNING_KEY_FILE is not set')
            raise PolicyError('no signing key (HNMO_SIGNING_KEY / HNMO_SIGNING_KEY_FILE)')
        public = authorized_public_key(key, official, trusted)
        files = integrity_files(folder, target)
        created = _dt.datetime.now(_dt.timezone.utc).strftime('%Y-%m-%dT%H:%M:%SZ')
        integrity = integrity_bytes(folder, files, project_id, stamp, created)
        write_atomic(os.path.join(folder, INTEGRITY_JSON), integrity)
        write_atomic(os.path.join(folder, INTEGRITY_SIG), base64.b64encode(key.sign(integrity)))
        channel = 'official' if official else 'development'
        writer.write_outputs(folder, version, stamp, metadata, channel=channel)
        if read(folder, 'version.json') != version_raw:
            raise VerifyError('version.json changed while signing')
        manifest = read(folder, MANIFEST)
        write_atomic(os.path.join(folder, MANIFEST_SIG), signature_file_bytes(key.sign(manifest), public))
    result = verify_folder(folder, target, [public])
    result['integrityFiles'] = files
    return result


def verify_folder(folder: str, target: str, public_keys: list[bytes], revoked: set[str] | None = None) -> dict:
    """Checks both signatures and every hash, size and flag; raises VerifyError on the first problem."""
    revoked = revoked or set()
    trusted = {key_id(k): k for k in public_keys}
    # Installed integrity manifest.
    try:
        integrity = read(folder, INTEGRITY_JSON)
        integrity_sig = base64.b64decode(read(folder, INTEGRITY_SIG).strip(), validate=True)
    except FileNotFoundError as e:
        raise VerifyError(f'missing {e.filename}') from e
    except ValueError as e:
        raise VerifyError('HNMO.integrity.sig is not base64') from e
    if not any(verify_signature(integrity, integrity_sig, k) for kid, k in trusted.items() if kid not in revoked):
        raise VerifyError('HNMO.integrity.json: the signature does not verify with a trusted key')
    listed = [f['path'] for f in json.loads(integrity.decode('utf-8'))['files']]
    for entry in json.loads(integrity.decode('utf-8'))['files']:
        path = os.path.join(folder, entry['path'])
        if not os.path.isfile(path):
            raise VerifyError(f'HNMO.integrity.json lists {entry["path"]}, which is not in the folder')
        if sha256_file(path) != entry['sha256']:
            raise VerifyError(f'{entry["path"]} does not match HNMO.integrity.json')
    for req in required_files(target) + ['version.json']:
        if req not in listed:
            raise VerifyError(f'HNMO.integrity.json does not list the required file {req}')
    check_unique(listed)
    # Signed update manifest.
    try:
        manifest = read(folder, MANIFEST)
        kid, signature = parse_signature_file(read(folder, MANIFEST_SIG))
    except FileNotFoundError as e:
        raise VerifyError(f'missing {e.filename}') from e
    if kid in revoked:
        raise VerifyError(f'{MANIFEST_SIG}: key {kid} is revoked')
    if kid not in trusted:
        raise VerifyError(f'{MANIFEST_SIG}: key {kid} is not a trusted key')
    if not verify_signature(manifest, signature, trusted[kid]):
        raise VerifyError(f'{MANIFEST}: the signature does not verify')
    doc = json.loads(manifest.decode('utf-8'))
    meta = doc.get('buildMetadata')
    if isinstance(meta, dict) and meta.get('packageTarget') != target:
        raise VerifyError(f'{MANIFEST} is for {meta.get("packageTarget")!r}, not {target!r}')
    entries = doc.get('files')
    if not isinstance(entries, list) or not entries:
        raise VerifyError(f'{MANIFEST} lists no files')
    paths = [f.get('path') for f in entries]
    if len(set(paths)) != len(paths):
        raise VerifyError(f'{MANIFEST} lists a path twice')
    check_unique(paths)
    for f in entries:
        rel = f['path']
        if rel.startswith('/') or '\\' in rel or ':' in rel or any(p in ('', '.', '..') for p in rel.split('/')):
            raise VerifyError(f'unsafe path in {MANIFEST}: {rel}')
        full = os.path.join(folder, rel)
        if not os.path.isfile(full):
            raise VerifyError(f'{MANIFEST} lists {rel}, which is not in the folder')
        if os.path.getsize(full) != f['size'] or sha256_file(full) != f['sha256']:
            raise VerifyError(f'{rel} does not match {MANIFEST}')
        if os.name != 'nt' and bool(os.stat(full).st_mode & 0o111) != bool(f.get('exec')):
            raise VerifyError(f'{rel}: executable flag differs from {MANIFEST}')
    # The complete authorized file set: every file of the folder (but the save folder and the manifest pair) is listed.
    on_disk = {f['path'] for f in _writer().list_files(folder)} | {'version.json'}
    on_disk.discard(MANIFEST_SIG)
    extra = sorted(on_disk - set(paths))
    if extra:
        raise VerifyError(f'files in the folder that {MANIFEST} does not list: {", ".join(extra[:10])}')
    return {'integrityCount': len(listed), 'manifestCount': len(entries), 'keyId': kid,
            'version': doc.get('version'), 'channel': doc.get('channel')}


def default_trust() -> tuple[list[bytes], set[str]]:
    """The keys the launcher embeds: integrity-pub.pem and update-keys/*.pem, less the key ids in update-keys/revoked.txt."""
    paths = [EMBEDDED_PUBLIC_KEY]
    if os.path.isdir(UPDATE_KEYS_DIR):
        paths += sorted(os.path.join(UPDATE_KEYS_DIR, n) for n in os.listdir(UPDATE_KEYS_DIR) if n.endswith('.pem'))
    keys = []
    for p in paths:
        with open(p, 'rb') as f:
            keys.append(f.read())
    revoked = set()
    try:
        with open(os.path.join(UPDATE_KEYS_DIR, 'revoked.txt'), encoding='utf-8') as f:
            revoked = {line.strip().lower() for line in f if line.strip() and not line.lstrip().startswith('#')}
    except FileNotFoundError:
        pass
    return keys, revoked


def main(argv: list[str]) -> int:
    parser = argparse.ArgumentParser(description=__doc__.split('\n', 1)[0])
    sub = parser.add_subparsers(dest='command', required=True)
    s = sub.add_parser('sign')
    s.add_argument('--folder', required=True)
    s.add_argument('--target', required=True)
    s.add_argument('--trusted-public-key')
    s.add_argument('--official', action='store_true')
    v = sub.add_parser('verify')
    v.add_argument('--folder', required=True)
    v.add_argument('--target', required=True)
    v.add_argument('--public-key', action='append', default=[])
    v.add_argument('--revoked-key-id', action='append', default=[])
    i = sub.add_parser('integrity-files')
    i.add_argument('--folder', required=True)
    i.add_argument('--target', required=True)
    k = sub.add_parser('key-id')
    k.add_argument('pem')
    args = parser.parse_args(argv)
    env = dict(os.environ)
    try:
        if args.command == 'sign':
            official = args.official or truthy('HNMO_OFFICIAL_RELEASE', env)
            result = sign_folder(args.folder, args.target, env, official, args.trusted_public_key)
            print(f"Signed: {result['integrityCount']} file(s) in {INTEGRITY_JSON}, {result['manifestCount']} in "
                  f"{MANIFEST} (key {result['keyId']}, channel {result['channel']})")
        elif args.command == 'verify':
            keys, revoked = default_trust()
            if args.public_key:
                keys = []
                for p in args.public_key:
                    with open(p, 'rb') as f:
                        keys.append(f.read())
            result = verify_folder(args.folder, args.target, keys, revoked | {k.lower() for k in args.revoked_key_id})
            print(f"Verified: {result['integrityCount']} integrity file(s), {result['manifestCount']} manifest file(s), "
                  f"key {result['keyId']}, version {result['version']}")
        elif args.command == 'integrity-files':
            print('\n'.join(integrity_files(args.folder, args.target)))
        else:
            with open(args.pem, 'rb') as f:
                print(key_id(f.read()))
    except PolicyError as e:
        print(f'ERROR: {e}', file=sys.stderr)
        return 3
    except VerifyError as e:
        print(f'ERROR: verification failed: {e}', file=sys.stderr)
        return 4
    except (OSError, ValueError, KeyError) as e:
        print(f'ERROR: {e}', file=sys.stderr)
        return 2
    return 0


if __name__ == '__main__':
    sys.exit(main(sys.argv[1:]))
