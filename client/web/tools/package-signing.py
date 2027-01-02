#!/usr/bin/env python3
"""Signs and verifies an HNMO folder: the installed integrity manifest and the signed update manifest (Ed25519).

    package-signing.py sign   --folder <HNMO folder> --target <runtime> [--trusted-public-key <pem>] [--official]
                              [--remote-signer] [--tag <version>]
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

--remote-signer (or HNMO_REMOTE_SIGNER=1): the developer hub makes both signatures, with the key it made and holds;
there is no private key on this computer. HUB_URL (https, or http to this computer's loopback address for tests) and
RELEASE_PUBLISH_KEY (HMAC key, read from the environment only, never printed) are required, and so is --official (the
hub signs official releases only). --tag defaults to the version in version.json and must equal it. Each payload goes
as POST <hub>/api/release-sign {tag, kind ("integrity" or "manifest"), payload (base64 of the exact bytes), timestamp
(unix seconds), signature}; signature = lowercase hex HMAC-SHA256 with RELEASE_PUBLISH_KEY of
"release-sign\n<tag>\n<kind>\n<sha256 hex of the payload>\n<timestamp>". The order is the same as with a local key. Each
returned signature is checked here against the embedded integrity-pub.pem before it is written: another key id, or a
signature that does not verify, fails the build. A network error is tried again twice (each try signed again with a
new second); any HTTP error status fails at once and prints the hub's short "error" field.

verify without --public-key trusts what the launcher embeds: hnmo/integrity-pub.pem and hnmo/update-keys/*.pem, less
the key ids listed in hnmo/update-keys/revoked.txt (a revoked id is refused even when its key is named).

Exit codes: 0 done, 2 usage or input, 3 policy (official build without the authorized key), 4 verification failed,
5 the remote signer (hub) refused the request or could not be reached.
"""
from __future__ import annotations

import argparse
import base64
import datetime as _dt
import hashlib
import hmac
import http.client
import importlib.util
import json
import os
import re
import shutil
import subprocess
import sys
import tempfile
import time
import urllib.error
import urllib.request

HERE = os.path.dirname(os.path.abspath(__file__))
EMBEDDED_PUBLIC_KEY = os.path.join(HERE, 'hnmo', 'integrity-pub.pem')
UPDATE_KEYS_DIR = os.path.join(HERE, 'hnmo', 'update-keys')
INTEGRITY_JSON = 'server/HNMO.integrity.json'
INTEGRITY_SIG = 'server/HNMO.integrity.sig'
MANIFEST = 'manifest.json'
MANIFEST_SIG = 'manifest.json.sig'
CLIENT_ARTIFACT_TYPE = 'hnmo-desktop-client'
CLIENT_SIGN_DOMAIN = b'HNMO-CLIENT-MANIFEST-V1\n'
CLIENT_INTEGRITY_ARTIFACT_TYPE = 'hnmo-desktop-client-integrity'
CLIENT_INTEGRITY_SIGN_DOMAIN = b'HNMO-CLIENT-INTEGRITY-V1\n'
CLIENT_INTEGRITY_MANIFEST = 'Data/hnmo.client.integrity.json'
CLIENT_INTEGRITY_SIG = 'Data/hnmo.client.integrity.json.sig'
PAK_SIGN_DOMAIN = b'HNMO-PAK-MANIFEST-V1\n'
FILE_SIGN_DOMAIN = b'HNMO-FILE-V1\n'
# The host update flow's latest.json (write-latest-file.py) is signed over this prefix + its bytes (hub kind "latest"),
# so its signature never stands for an integrity list or an update manifest (signed without a prefix), nor the reverse.
LATEST_SIGN_DOMAIN = b'HNMO-LATEST-V1\n'
SIGNATURE_SCHEMA = 1
REMOTE_SIGN_PATH = '/api/release-sign'
REMOTE_MAX_PAYLOAD = 5 * 1024 * 1024  # the hub's limit
REMOTE_NETWORK_RETRIES = 2  # a network error is tried again this many times
REMOTE_RETRY_WAIT = 3.0  # seconds before a retry (tests set 0)
REMOTE_TIMEOUT = 60

# Files that are listed when they exist (the launcher scripts and the .NET start-up files decide what runs).
OPTIONAL_TOP = ('start-hnmo.sh', 'stop-hnmo.sh', 'Start HNMO.command', 'Start HNMO.bat')
OPTIONAL_SERVER = ('HNMO.Startup.deps.json', 'HNMO.Startup.runtimeconfig.json')
OPTIONAL_WEB = ('HNMO.dll', 'HNMO.deps.json', 'HNMO.runtimeconfig.json')
LAUNCHER_SUFFIXES = ('.ps1', '.vbs')
MAIN_BUNDLES = ('web/wwwroot/js/main.min.js', 'web/wwwroot/js/main.js')

# Explicit credit-bearing / credit-styling allowlist (excluded: save/, logs/, appsettings.json, ConnectionSettings.xml,
# web/wwwroot/images/, account-profile-preview.html, and non-credit assets).
CREDIT_PUBLIC_HTML = (
    'web/wwwroot/home.html',
    'web/wwwroot/index.html',
    'web/wwwroot/account.html',
    'web/wwwroot/topup.html',
    'web/wwwroot/information.html',
    'web/wwwroot/guide.html',
    'web/wwwroot/calculator.html',
    'web/wwwroot/build-planner.html',
    'web/wwwroot/tracker.html',
    'web/wwwroot/jewel-history.html',
    'web/wwwroot/pvp-history.html',
)
CREDIT_WEB_CSS = (
    'web/wwwroot/website-shell.css',
    'web/wwwroot/website-themes.css',
)
CREDIT_SERVER_STATIC = (
    'server/wwwroot/_content/HNMO.Web.AdminPanel/HNMO.Web.AdminPanel.styles.css',
    'server/wwwroot/HNMO.Startup.styles.css',
)
CREDIT_LAUNCHER_BINARIES = ('launcher/Start HNMO.exe', 'launcher/Start HNMO.dll')
CREDIT_EXACT_PATHS = frozenset({
    'server/HNMO.Startup.exe',
    'server/HNMO.Startup',
    'server/HNMO.Web.AdminPanel.dll',
    'web/HNMO.dll',
    'web/HNMO.exe',
    'web/HNMO',
    *CREDIT_LAUNCHER_BINARIES,
    *CREDIT_SERVER_STATIC,
    *CREDIT_PUBLIC_HTML,
    *CREDIT_WEB_CSS,
})


class PolicyError(Exception):
    """The build must not go on (official signing rules)."""


class VerifyError(Exception):
    """A signature, a hash or the file set does not match."""


class HubError(Exception):
    """The remote signer refused the request, answered something unexpected or could not be reached."""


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
    if target in ('portable', 'macos'):
        # Portable, and the macOS package (I7: built the same way with only the two macOS runtimes): framework-dependent;
        # the app hosts of the build machine are removed, the .dll files start it.
        return ['server/HNMO.Startup.dll', 'web/HNMO.dll']
    if target.startswith('win-'):
        return ['server/HNMO.Startup.exe', 'web/HNMO.exe']
    if target.startswith(('linux-', 'osx-')):
        return ['server/HNMO.Startup', 'web/HNMO']
    raise ValueError(f'unknown package target {target!r}')


def _culture_resource_files(folder: str, base_rel: str, skip_dirs: tuple[str, ...], predicate) -> list[str]:
    """Lists regular files inside direct subdirectories `<base_rel>/<culture>/<name>` matching `predicate(name)`."""
    base_dir = os.path.join(folder, base_rel)
    out: list[str] = []
    try:
        with os.scandir(base_dir) as dirs:
            subdirs = sorted((d.name for d in dirs if d.name not in skip_dirs and d.is_dir(follow_symlinks=False)))
    except FileNotFoundError:
        return out
    for sub in subdirs:
        sub_rel = f'{base_rel}/{sub}'
        for name in sorted(entries_of(folder, sub_rel)):
            if predicate(name):
                out.append(f'{sub_rel}/{name}')
    return out


def is_credit_file(rel: str) -> bool:
    """Returns True when `rel` belongs to the shipped developer-credit / fixed-theme integrity allowlist."""
    norm = rel.replace('\\', '/')
    if norm in CREDIT_EXACT_PATHS:
        return True
    parts = norm.split('/')
    if len(parts) == 3 and parts[0] == 'server' and parts[1] not in ('wwwroot', 'runtimes'):
        return parts[2].startswith('HNMO.') and parts[2].endswith('.resources.dll')
    if parts[0] == 'launcher':
        if len(parts) == 3:
            return parts[2] == 'Start HNMO.resources.dll'
    if len(parts) == 4 and norm.startswith('web/wwwroot/js/') and parts[3].endswith('.js'):
        return True
    return False


def _is_single_file_target(target: str) -> bool:
    return target.startswith(('win-', 'linux-', 'osx-'))


def _layout_paths(folder: str) -> tuple[str, str, str, str, str, str]:
    """Returns (app_prefix, integrity_json, integrity_sig, manifest, manifest_sig, version_json)."""
    app_dir = os.path.join(folder, 'app')
    if os.path.isdir(app_dir) and (
        os.path.isdir(os.path.join(app_dir, 'server'))
        or os.path.isfile(os.path.join(folder, 'HNMO Server.exe'))
        or os.path.isfile(os.path.join(app_dir, 'version.json'))
    ):
        return (
            'app/',
            'app/server/HNMO.integrity.json',
            'app/server/HNMO.integrity.sig',
            'app/manifest.json',
            'app/manifest.json.sig',
            'app/version.json',
        )
    return ('', INTEGRITY_JSON, INTEGRITY_SIG, MANIFEST, MANIFEST_SIG, 'version.json')


def _validate_single_file_server_layout(folder: str, target: str) -> None:
    """Fail closed if a single-file package contains loose DLLs (other than win-* native) or startup JSONs."""
    if not _is_single_file_target(target):
        return
    app_prefix = _layout_paths(folder)[0]
    server_dir = os.path.join(folder, app_prefix + 'server')
    if not os.path.isdir(server_dir):
        return
    for root, _dirs, filenames in os.walk(server_dir, followlinks=False):
        for name in sorted(filenames):
            full = os.path.join(root, name)
            rel = os.path.relpath(full, folder).replace('\\', '/')
            low = rel.lower()
            if low.endswith('.dll'):
                if target.startswith('win-') and rel == f'{app_prefix}server/HNMO.Security.Native.dll':
                    continue
                raise VerifyError(f'loose DLL is forbidden in single-file package {target}: {rel}')
            if os.path.basename(low) in ('hnmo.startup.deps.json', 'hnmo.startup.runtimeconfig.json'):
                raise VerifyError(f'loose startup config is forbidden in single-file package {target}: {rel}')


def integrity_files(folder: str, target: str) -> list[str]:
    """The security-sensitive immutable files of the folder, exact paths, sorted; raises on a missing or colliding one."""
    app_prefix, _, _, _, _, version_rel = _layout_paths(folder)
    names = {
        '': entries_of(folder, ''),
        'server': entries_of(folder, app_prefix + 'server'),
        'web': entries_of(folder, app_prefix + 'web'),
        'launcher': entries_of(folder, app_prefix + 'launcher'),
        'web/wwwroot': entries_of(folder, app_prefix + 'web/wwwroot'),
        'web/wwwroot/js': entries_of(folder, app_prefix + 'web/wwwroot/js'),
    }

    def exists(rel: str) -> bool:
        d, _, n = rel.rpartition('/')
        return n in names.get(d, entries_of(folder, app_prefix + d))

    required = [app_prefix + r for r in required_files(target)]
    missing = [r for r in required if not os.path.isfile(os.path.join(folder, r))]
    if missing:
        raise VerifyError(f'required program files missing for {target}: {", ".join(missing)}')
    _validate_single_file_server_layout(folder, target)
    files = list(required)
    native_lib_names = ('HNMO.Security.Native.dll', 'libHNMO.Security.Native.so', 'libHNMO.Security.Native.dylib')
    files += [f'{app_prefix}server/{n}' for n in sorted(names['server']) if (n.startswith('HNMO.') and n.endswith('.dll')) or n in native_lib_names]
    files += _culture_resource_files(
        folder,
        app_prefix + 'server',
        ('wwwroot', 'runtimes'),
        lambda n: n.startswith('HNMO.') and n.endswith('.resources.dll'),
    )
    files += [f'{app_prefix}server/{n}' for n in OPTIONAL_SERVER if n in names['server'] and f'{app_prefix}server/{n}' not in files]
    for rel in CREDIT_SERVER_STATIC:
        if exists(rel):
            files.append(app_prefix + rel)
    runtimes_dir = os.path.join(folder, app_prefix + 'server', 'runtimes')
    if os.path.isdir(runtimes_dir):
        for rid_name in sorted(os.listdir(runtimes_dir)):
            native_dir = os.path.join(runtimes_dir, rid_name, 'native')
            if not os.path.isdir(native_dir):
                continue
            for native_name in native_lib_names:
                candidate = os.path.join(native_dir, native_name)
                if os.path.isfile(candidate):
                    rel_native = f'{app_prefix}server/runtimes/{rid_name}/native/{native_name}'
                    if rel_native not in files:
                        files.append(rel_native)
    files += [f'{app_prefix}web/{n}' for n in OPTIONAL_WEB if n in names['web']]
    files += [n for n in OPTIONAL_TOP + ('HNMO Server.exe',) if n in names['']]
    files += [app_prefix + rel for rel in CREDIT_LAUNCHER_BINARIES if exists(rel)]
    files += _culture_resource_files(
        folder,
        app_prefix + 'launcher',
        (),
        lambda n: n == 'Start HNMO.resources.dll',
    )
    files += [f'{app_prefix}launcher/{n}' for n in sorted(names['launcher']) if n.lower().endswith(LAUNCHER_SUFFIXES)]
    for rel in CREDIT_PUBLIC_HTML + CREDIT_WEB_CSS:
        if exists(rel):
            files.append(app_prefix + rel)
    bundle = next((b for b in MAIN_BUNDLES if exists(b)), None)
    if bundle is None:
        raise VerifyError('the web client bundle (web/wwwroot/js/main.min.js or main.js) is missing')
    files.append(app_prefix + bundle)
    files += [
        f'{app_prefix}web/wwwroot/js/{n}'
        for n in sorted(names['web/wwwroot/js'])
        if n.endswith('.min.js') or (n.startswith('chunk-') and n.endswith('.js'))
    ]
    if not os.path.isfile(os.path.join(folder, version_rel)):
        raise VerifyError(f'{version_rel} is missing')
    files.append(version_rel)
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
        role_part = ', "role": "credit"' if is_credit_file(rel) else ''
        lines.append(f'    {{ "path": {json.dumps(rel)}, "sha256": "{sha256_file(os.path.join(folder, rel))}"{role_part} }}{sep}')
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


def _short_code(value) -> str:
    """The hub's error field when it is a short, printable code; never free text of any length."""
    if isinstance(value, str) and re.fullmatch(r'[A-Za-z0-9_.:, -]{1,80}', value):
        return value
    return ''


class RemoteSigner:
    """Signs through the developer hub (POST <hub>/api/release-sign); every answer is verified with the trusted key."""

    def __init__(self, env: dict[str, str], tag: str, trusted_public_pem: bytes):
        hub = env.get('HUB_URL', '').strip().rstrip('/')
        self._key = env.get('RELEASE_PUBLISH_KEY', '').strip().encode('utf-8')
        if not hub or not self._key:
            raise PolicyError('the remote signer needs HUB_URL and RELEASE_PUBLISH_KEY')
        if not re.match(r'^(https://|http://127\.0\.0\.1:|http://localhost:|http://\[::1\]:)', hub):
            raise PolicyError('HUB_URL must start with https:// (plain http only to this computer\'s loopback address)')
        if not tag:
            raise PolicyError('the remote signer needs a release tag')
        self.url = hub + REMOTE_SIGN_PATH
        self.tag = tag
        self.public = trusted_public_pem
        self.key_id = key_id(trusted_public_pem)
        self._last_stamp = 0

    def _stamp(self) -> int:
        # The hub accepts a signed request once: never reuse a second.
        stamp = int(time.time())
        while stamp <= self._last_stamp:
            time.sleep(0.2)
            stamp = int(time.time())
        self._last_stamp = stamp
        return stamp

    def _body(self, kind: str, data: bytes) -> bytes:
        stamp = str(self._stamp())
        message = '\n'.join(('release-sign', self.tag, kind, hashlib.sha256(data).hexdigest(), stamp))
        mac = hmac.new(self._key, message.encode('utf-8'), hashlib.sha256).hexdigest()
        return json.dumps({'tag': self.tag, 'kind': kind, 'payload': base64.b64encode(data).decode('ascii'),
                           'timestamp': stamp, 'signature': mac}).encode('utf-8')

    def _post(self, kind: str, data: bytes) -> dict:
        attempts = 1 + REMOTE_NETWORK_RETRIES
        for attempt in range(1, attempts + 1):
            request = urllib.request.Request(self.url, data=self._body(kind, data), method='POST',
                                             headers={'Content-Type': 'application/json', 'Accept': 'application/json',
                                                      'User-Agent': 'hnmo-package-signing'})
            try:
                with urllib.request.urlopen(request, timeout=REMOTE_TIMEOUT) as response:
                    raw = response.read(1 << 16)
                    status = response.status
            except urllib.error.HTTPError as e:
                try:
                    detail = _short_code(json.loads(e.read(1 << 16).decode('utf-8')).get('error'))
                except (ValueError, AttributeError, UnicodeDecodeError, OSError):
                    detail = ''
                raise HubError(f'the hub refused the {kind} signature: HTTP {e.code}'
                               + (f', error: {detail}' if detail else ' (no error field)')) from None
            except (urllib.error.URLError, http.client.HTTPException, OSError) as e:
                reason = getattr(e, 'reason', None) or type(e).__name__
                print(f'remote signer: {kind} attempt {attempt}/{attempts}: network error ({reason})', file=sys.stderr)
                if attempt == attempts:
                    raise HubError(f'the hub could not be reached for the {kind} signature after {attempts} attempts') from None
                time.sleep(REMOTE_RETRY_WAIT)
                continue
            if status != 200:
                raise HubError(f'the hub answered HTTP {status} for the {kind} signature')
            try:
                doc = json.loads(raw.decode('utf-8'))
            except (UnicodeDecodeError, ValueError):
                doc = None
            if not isinstance(doc, dict):
                raise HubError(f'the hub\'s answer for the {kind} signature is not a JSON object')
            return doc
        raise HubError('unreachable')

    def sign(self, kind: str, data: bytes) -> bytes:
        if kind not in ('integrity', 'manifest', 'client-manifest', 'latest', 'pak-manifest', 'client-integrity'):
            raise ValueError(f'unknown signature kind {kind!r}')
        if len(data) > REMOTE_MAX_PAYLOAD:
            raise PolicyError(f'the {kind} payload ({len(data)} bytes) is over the hub\'s 5 MiB limit')
        doc = self._post(kind, data)
        kid, sig = doc.get('keyId'), doc.get('signature')
        if not isinstance(kid, str) or not isinstance(sig, str):
            raise HubError(f'the hub\'s answer for the {kind} signature has no keyId or signature')
        try:
            raw_sig = base64.b64decode(sig, validate=True)
        except ValueError:
            raise HubError(f'the hub\'s {kind} signature is not base64') from None
        if len(raw_sig) != 64:
            raise VerifyError(f'the hub\'s {kind} signature is not a 64-byte Ed25519 signature')
        if kid.lower() != self.key_id:
            raise PolicyError(f'the hub signed the {kind} with key {_short_code(kid) or "(invalid id)"}, not the trusted '
                              f'key {self.key_id} (embedded integrity-pub.pem): wrong or rotated key')
        if not verify_signature(data, raw_sig, self.public):
            raise VerifyError(f'the hub\'s {kind} signature does not verify with the trusted key {self.key_id}')
        return raw_sig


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


def latest_signed_bytes(data: bytes) -> bytes:
    """The bytes a latest file's signature covers: LATEST_SIGN_DOMAIN + the exact bytes of latest.json."""
    return LATEST_SIGN_DOMAIN + data


def verify_latest_signature(data: bytes, signature: bytes, public_pem: bytes) -> bool:
    """Checks a latest file's signature over the prefix and the stored bytes (never the bytes alone)."""
    return verify_signature(latest_signed_bytes(data), signature, public_pem)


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


def remote_public_key(official: bool, trusted: str | None) -> bytes:
    """The key a remote signature must verify with: the embedded integrity-pub.pem (official releases only)."""
    if not official:
        raise PolicyError('the remote signer signs official releases only: add --official (or HNMO_OFFICIAL_RELEASE=1)')
    if trusted:
        raise PolicyError('an official build is signed only with the authorized key (no --trusted-public-key)')
    with open(EMBEDDED_PUBLIC_KEY, 'rb') as f:
        return f.read()


def sign_folder(folder: str, target: str, env: dict[str, str], official: bool, trusted: str | None,
                remote: bool = False, tag: str | None = None) -> dict:
    writer = _writer()
    _app_prefix, integrity_json, integrity_sig, manifest_rel, manifest_sig_rel, version_rel = _layout_paths(folder)
    version_path = os.path.join(folder, version_rel)
    if not os.path.isfile(version_path):
        raise VerifyError(f'{version_rel} is missing: write it before signing')
    version_raw = read(folder, version_rel)
    version_doc = json.loads(version_raw.decode('utf-8'))
    version, stamp, metadata = version_doc.get('version'), version_doc.get('build'), version_doc.get('buildMetadata')
    if not isinstance(version, str) or not isinstance(stamp, str):
        raise VerifyError(f'{version_rel} needs "version" and "build"')
    if metadata is not None and metadata.get('packageTarget') != target:
        raise VerifyError(f'{version_rel} was built for {metadata.get("packageTarget")!r}, not {target!r}')
    project_id = stamp.split('-', 1)[1].rsplit('-', 1)[0] if stamp.count('-') >= 2 else ''

    def write_signed(sign, public: bytes) -> list[str]:
        """Integrity manifest + signature, then manifest.json again, then its signature (the order the hub expects)."""
        files = integrity_files(folder, target)
        created = _dt.datetime.now(_dt.timezone.utc).strftime('%Y-%m-%dT%H:%M:%SZ')
        integrity = integrity_bytes(folder, files, project_id, stamp, created)
        write_atomic(os.path.join(folder, integrity_json), integrity)
        write_atomic(os.path.join(folder, integrity_sig), base64.b64encode(sign('integrity', integrity)))
        channel = 'official' if official else 'development'
        writer.write_outputs(folder, version, stamp, metadata, channel=channel)
        if read(folder, version_rel) != version_raw:
            raise VerifyError(f'{version_rel} changed while signing')
        manifest = read(folder, manifest_rel)
        write_atomic(os.path.join(folder, manifest_sig_rel), signature_file_bytes(sign('manifest', manifest), public))
        return files

    if remote:
        tag = (tag or version).strip()
        if tag != version:
            raise PolicyError(f'the release tag {tag!r} is not the version in version.json ({version!r})')
        public = remote_public_key(official, trusted)
        signer = RemoteSigner(env, tag, public)
        files = write_signed(signer.sign, public)
    else:
        with SigningKey(env) as key:
            if not key.present:
                if official:
                    raise PolicyError('an official release must be signed: HNMO_SIGNING_KEY or HNMO_SIGNING_KEY_FILE is not set')
                raise PolicyError('no signing key (HNMO_SIGNING_KEY / HNMO_SIGNING_KEY_FILE)')
            public = authorized_public_key(key, official, trusted)
            files = write_signed(lambda _kind, data: key.sign(data), public)
    result = verify_folder(folder, target, [public])
    result['integrityFiles'] = files
    return result


def verify_folder(folder: str, target: str, public_keys: list[bytes], revoked: set[str] | None = None) -> dict:
    """Checks both signatures and every hash, size and flag; raises VerifyError on the first problem."""
    revoked = revoked or set()
    trusted = {key_id(k): k for k in public_keys}
    app_prefix, integrity_json, integrity_sig_rel, manifest_rel, manifest_sig_rel, version_rel = _layout_paths(folder)
    # Installed integrity manifest.
    try:
        integrity = read(folder, integrity_json)
        integrity_sig = base64.b64decode(read(folder, integrity_sig_rel).strip(), validate=True)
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
    for req in [app_prefix + r for r in required_files(target)] + [version_rel]:
        if req not in listed:
            raise VerifyError(f'HNMO.integrity.json does not list the required file {req}')
    check_unique(listed)
    _validate_single_file_server_layout(folder, target)
    # Signed update manifest.
    try:
        manifest = read(folder, manifest_rel)
        kid, signature = parse_signature_file(read(folder, manifest_sig_rel))
    except FileNotFoundError as e:
        raise VerifyError(f'missing {e.filename}') from e
    if kid in revoked:
        raise VerifyError(f'{manifest_sig_rel}: key {kid} is revoked')
    if kid not in trusted:
        raise VerifyError(f'{manifest_sig_rel}: key {kid} is not a trusted key')
    if not verify_signature(manifest, signature, trusted[kid]):
        raise VerifyError(f'{manifest_rel}: the signature does not verify')
    doc = json.loads(manifest.decode('utf-8'))
    meta = doc.get('buildMetadata')
    if isinstance(meta, dict) and meta.get('packageTarget') != target:
        raise VerifyError(f'{manifest_rel} is for {meta.get("packageTarget")!r}, not {target!r}')
    entries = doc.get('files')
    if not isinstance(entries, list) or not entries:
        raise VerifyError(f'{manifest_rel} lists no files')
    paths = [f.get('path') for f in entries]
    if len(set(paths)) != len(paths):
        raise VerifyError(f'{manifest_rel} lists a path twice')
    check_unique(paths)
    for f in entries:
        rel = f['path']
        if rel.startswith('/') or '\\' in rel or ':' in rel or any(p in ('', '.', '..') for p in rel.split('/')):
            raise VerifyError(f'unsafe path in {manifest_rel}: {rel}')
        full = os.path.join(folder, rel)
        if not os.path.isfile(full):
            raise VerifyError(f'{manifest_rel} lists {rel}, which is not in the folder')
        if os.path.getsize(full) != f['size'] or sha256_file(full) != f['sha256']:
            raise VerifyError(f'{rel} does not match {manifest_rel}')
        if os.name != 'nt' and bool(os.stat(full).st_mode & 0o111) != bool(f.get('exec')):
            raise VerifyError(f'{rel}: executable flag differs from {manifest_rel}')
    # The complete authorized file set: every file of the folder (but the save folder and the manifest pair) is listed.
    on_disk = {f['path'] for f in _writer().list_files(folder)} | {version_rel}
    on_disk.discard(manifest_sig_rel)
    extra = sorted(on_disk - set(paths))
    if extra:
        raise VerifyError(f'files in the folder that {manifest_rel} does not list: {", ".join(extra[:10])}')
    return {'integrityCount': len(listed), 'manifestCount': len(entries), 'keyId': kid,
            'version': doc.get('version'), 'channel': doc.get('channel')}


def build_client_manifest(zip_path: str, version: str, commit: str, key_id_hex: str,
                          file_name: str | None = None, platform: str = 'windows', arch: str = 'x64') -> bytes:
    if not os.path.isfile(zip_path) or os.path.getsize(zip_path) == 0:
        raise VerifyError(f'client archive missing or empty: {zip_path}')
    doc = {
        'schemaVersion': SIGNATURE_SCHEMA,
        'artifactType': CLIENT_ARTIFACT_TYPE,
        'file': file_name or os.path.basename(zip_path),
        'platform': platform,
        'arch': arch,
        'version': version,
        'commit': commit,
        'size': os.path.getsize(zip_path),
        'sha256': sha256_file(zip_path),
        'keyId': key_id_hex,
    }
    return (json.dumps(doc, indent=2) + '\n').encode('utf-8')


def sign_client(zip_path: str, version: str, commit: str, manifest_out: str, sig_out: str,
                env: dict[str, str], official: bool, trusted: str | None,
                remote: bool = False, tag: str | None = None,
                platform: str = 'windows', arch: str = 'x64') -> dict:
    if not re.fullmatch(r'\d+\.\d+\.\d+', version or ''):
        raise ValueError(f'invalid client version {version!r}')
    if remote:
        tag = (tag or version).strip()
        if tag != version:
            raise PolicyError(f'the release tag {tag!r} is not the version {version!r}')
        public = remote_public_key(official, trusted)
        signer = RemoteSigner(env, tag, public)
        manifest_bytes = build_client_manifest(zip_path, version, commit, key_id(public), platform=platform, arch=arch)
        raw_sig = signer.sign('client-manifest', CLIENT_SIGN_DOMAIN + manifest_bytes)
    else:
        with SigningKey(env) as key:
            if not key.present:
                if official:
                    raise PolicyError('an official release must be signed: HNMO_SIGNING_KEY or HNMO_SIGNING_KEY_FILE is not set')
                raise PolicyError('no signing key (HNMO_SIGNING_KEY / HNMO_SIGNING_KEY_FILE)')
            public = authorized_public_key(key, official, trusted)
            manifest_bytes = build_client_manifest(zip_path, version, commit, key_id(public), platform=platform, arch=arch)
            raw_sig = key.sign(CLIENT_SIGN_DOMAIN + manifest_bytes)
    write_atomic(manifest_out, manifest_bytes)
    write_atomic(sig_out, signature_file_bytes(raw_sig, public))
    return verify_client(zip_path, manifest_out, sig_out, [public], expected_version=version)


def verify_client(zip_path: str, manifest_path: str, sig_path: str, public_keys: list[bytes],
                  revoked: set[str] | None = None, expected_version: str | None = None) -> dict:
    revoked = revoked or set()
    trusted = {key_id(k): k for k in public_keys}
    try:
        with open(manifest_path, 'rb') as f:
            manifest_bytes = f.read()
        with open(sig_path, 'rb') as f:
            sig_bytes = f.read()
    except FileNotFoundError as e:
        raise VerifyError(f'missing {e.filename}') from e
    kid, signature = parse_signature_file(sig_bytes)
    if kid in revoked:
        raise VerifyError(f'{os.path.basename(sig_path)}: key {kid} is revoked')
    if kid not in trusted:
        raise VerifyError(f'{os.path.basename(sig_path)}: key {kid} is not a trusted key')
    if not verify_signature(CLIENT_SIGN_DOMAIN + manifest_bytes, signature, trusted[kid]):
        raise VerifyError(f'{os.path.basename(manifest_path)}: the signature does not verify')
    try:
        doc = json.loads(manifest_bytes.decode('utf-8'))
    except (UnicodeDecodeError, ValueError) as e:
        raise VerifyError(f'{os.path.basename(manifest_path)} is not JSON') from e
    if not isinstance(doc, dict):
        raise VerifyError(f'{os.path.basename(manifest_path)} must be a JSON object')
    if doc.get('schemaVersion') != SIGNATURE_SCHEMA or doc.get('artifactType') != CLIENT_ARTIFACT_TYPE:
        raise VerifyError(f'{os.path.basename(manifest_path)}: invalid schemaVersion or artifactType')
    for field in ('file', 'platform', 'arch', 'version', 'commit', 'sha256', 'keyId'):
        if not isinstance(doc.get(field), str) or not doc.get(field):
            raise VerifyError(f'{os.path.basename(manifest_path)}: missing {field}')
    if doc['keyId'].lower() != kid.lower():
        raise VerifyError(f'{os.path.basename(manifest_path)}: keyId {doc["keyId"]} does not match signature keyId {kid}')
    if expected_version is not None and doc['version'] != expected_version:
        raise VerifyError(f'{os.path.basename(manifest_path)} is for {doc["version"]!r}, expected {expected_version!r}')
    if not isinstance(doc.get('size'), int) or doc['size'] <= 0:
        raise VerifyError(f'{os.path.basename(manifest_path)}: invalid size')
    if not os.path.isfile(zip_path):
        raise VerifyError(f'client archive missing: {zip_path}')
    if os.path.getsize(zip_path) != doc['size'] or sha256_file(zip_path) != doc['sha256']:
        raise VerifyError(f'{os.path.basename(zip_path)} does not match {os.path.basename(manifest_path)}')
    return {'version': doc['version'], 'keyId': kid, 'size': doc['size'], 'sha256': doc['sha256'],
            'platform': doc['platform'], 'arch': doc['arch'], 'artifactType': doc['artifactType']}


def sign_pak(manifest_path: str, sig_out: str, env: dict[str, str], official: bool, trusted: str | None,
             remote: bool = False, tag: str | None = None, version: str | None = None) -> dict:
    with open(manifest_path, 'rb') as f:
        manifest_bytes = f.read()
    if remote:
        tag = (tag or version or '').strip()
        if not tag:
            raise PolicyError('--tag or --version is required with --remote-signer')
        public = remote_public_key(official, trusted)
        signer = RemoteSigner(env, tag, public)
        raw_sig = signer.sign('pak-manifest', PAK_SIGN_DOMAIN + manifest_bytes)
    else:
        with SigningKey(env) as key:
            if not key.present:
                raise PolicyError('no signing key (HNMO_SIGNING_KEY / HNMO_SIGNING_KEY_FILE)')
            public = authorized_public_key(key, official, trusted)
            raw_sig = key.sign(PAK_SIGN_DOMAIN + manifest_bytes)
    write_atomic(sig_out, signature_file_bytes(raw_sig, public))
    return verify_pak_manifest(manifest_path, sig_out, [public])


def verify_pak_manifest(manifest_path: str, sig_path: str, public_keys: list[bytes], revoked: set[str] | None = None) -> dict:
    revoked = revoked or set()
    trusted = {key_id(k): k for k in public_keys}
    with open(manifest_path, 'rb') as f:
        manifest_bytes = f.read()
    with open(sig_path, 'rb') as f:
        sig_bytes = f.read()
    kid, signature = parse_signature_file(sig_bytes)
    if kid in revoked:
        raise VerifyError(f'{os.path.basename(sig_path)}: key {kid} is revoked')
    if kid not in trusted:
        raise VerifyError(f'{os.path.basename(sig_path)}: key {kid} is not a trusted key')
    if not verify_signature(PAK_SIGN_DOMAIN + manifest_bytes, signature, trusted[kid]):
        raise VerifyError(f'{os.path.basename(manifest_path)}: the signature does not verify')
    return {'keyId': kid, 'verified': True}


def sign_file(file_path: str, sig_out: str, env: dict[str, str], official: bool, trusted: str | None) -> dict:
    """Sign a standalone artifact (e.g. an installer .exe) over its SHA-256 hex digest."""
    if not os.path.isfile(file_path):
        raise ValueError(f'file not found: {file_path}')
    digest = sha256_file(file_path)
    payload = FILE_SIGN_DOMAIN + digest.encode('ascii')
    with SigningKey(env) as key:
        if not key.present:
            if official:
                raise PolicyError('an official release must be signed: HNMO_SIGNING_KEY or HNMO_SIGNING_KEY_FILE is not set')
            raise PolicyError('no signing key (HNMO_SIGNING_KEY / HNMO_SIGNING_KEY_FILE)')
        public = authorized_public_key(key, official, trusted)
        raw_sig = key.sign(payload)
    write_atomic(sig_out, signature_file_bytes(raw_sig, public))
    return verify_file(file_path, sig_out, [public])


def verify_file(file_path: str, sig_path: str, public_keys: list[bytes], revoked: set[str] | None = None) -> dict:
    revoked = revoked or set()
    trusted = {key_id(k): k for k in public_keys}
    if not os.path.isfile(file_path):
        raise VerifyError(f'file missing: {file_path}')
    with open(sig_path, 'rb') as f:
        sig_bytes = f.read()
    kid, signature = parse_signature_file(sig_bytes)
    if kid in revoked:
        raise VerifyError(f'{os.path.basename(sig_path)}: key {kid} is revoked')
    if kid not in trusted:
        raise VerifyError(f'{os.path.basename(sig_path)}: key {kid} is not a trusted key')
    digest = sha256_file(file_path)
    if not verify_signature(FILE_SIGN_DOMAIN + digest.encode('ascii'), signature, trusted[kid]):
        raise VerifyError(f'{os.path.basename(file_path)}: the signature does not verify')
    return {'keyId': kid, 'sha256': digest, 'verified': True}


CLIENT_MUTABLE_FILES = frozenset({'config.ini', 'hnmo-server.json'})
CLIENT_MUTABLE_DIRS = frozenset({'save', 'logs'})
# The data packs (PACKS in hnmo/pack-client-data.py) and the signed manifest that names them all.
CLIENT_PAK_FILES = (
    'Data/hnmo.pak', 'Data/hnmo-monster.pak', 'Data/hnmo-character.pak', 'Data/hnmo-map.pak',
    'Data/hnmo-sound.pak', 'Data/hnmo-season9.pak',
    'Data/hnmo.pak.manifest.json', 'Data/hnmo.pak.manifest.json.sig',
)
# The files each platform's list must name (they carry the role "credit"), relative to the client folder: the unpacked
# HNMO-client on Windows, HNMO.app/Contents/Resources on macOS (the game is a bundle inside it; the launcher,
# HNMO.app/Contents/MacOS/HNMO, lies outside and is covered by the signed manifest of the zip). The game requires the
# same files before it connects (SeasonDataRoot.cpp, VerifyClientIntegrity).
CLIENT_LAYOUTS = {
    'windows': ('HNMO.exe', 'game/HNMO-game.exe', *CLIENT_PAK_FILES),
    'macos': ('HNMO-game.app/Contents/MacOS/Main', *CLIENT_PAK_FILES),
}


def client_required_files(platform: str) -> tuple[str, ...]:
    if platform not in CLIENT_LAYOUTS:
        raise ValueError(f'unknown client platform {platform!r}')
    return CLIENT_LAYOUTS[platform]


def client_integrity_files(client_dir: str, platform: str = 'windows') -> list[str]:
    """Lists all immutable shipped files inside an unpacked desktop client folder."""
    files: list[str] = []
    for root_dir, dirnames, filenames in os.walk(client_dir, followlinks=False):
        rel_root = os.path.relpath(root_dir, client_dir).replace('\\', '/')
        if rel_root == '.':
            rel_root = ''
            dirnames[:] = sorted(d for d in dirnames if d.casefold() not in CLIENT_MUTABLE_DIRS)
        else:
            dirnames[:] = sorted(dirnames)
        for name in sorted(filenames):
            rel = f'{rel_root}/{name}' if rel_root else name
            norm = rel.replace('\\', '/')
            if norm in (CLIENT_INTEGRITY_MANIFEST, CLIENT_INTEGRITY_SIG):
                continue
            if norm.casefold() in CLIENT_MUTABLE_FILES or norm.lower().endswith('.log'):
                continue
            norm_cf = norm.casefold()
            if (
                norm_cf.startswith('fonts/')
                or '/fonts/' in norm_cf
                or norm_cf.endswith(('.ttf', '.otf'))
                or os.path.basename(norm_cf) in ('hnmoicon.png', 'hnmo.ico')
            ):
                raise VerifyError(f'forbidden loose font or icon file in desktop client: {norm}')
            files.append(norm)
    existing = set(files)
    missing = [req for req in client_required_files(platform) if req not in existing]
    if missing:
        raise VerifyError(f'required desktop client files missing: {", ".join(missing)}')
    return check_unique(files)


def client_integrity_bytes(client_dir: str, version: str, commit: str, files: list[str], platform: str = 'windows') -> bytes:
    credit = client_required_files(platform)
    entries = []
    for rel in files:
        entry: dict[str, str] = {'path': rel, 'sha256': sha256_file(os.path.join(client_dir, rel))}
        if rel in credit:
            entry['role'] = 'credit'
        entries.append(entry)
    doc = {
        'schemaVersion': SIGNATURE_SCHEMA,
        'artifactType': CLIENT_INTEGRITY_ARTIFACT_TYPE,
        'version': version,
        'commit': commit,
        'algorithm': 'SHA-256',
        'files': entries,
    }
    return (json.dumps(doc, indent=2) + '\n').encode('utf-8')


def sign_client_integrity(client_dir: str, version: str, commit: str, env: dict[str, str], official: bool,
                          trusted: str | None, remote: bool = False, tag: str | None = None,
                          manifest_out: str | None = None, sig_out: str | None = None,
                          platform: str = 'windows') -> dict:
    if not re.fullmatch(r'\d+\.\d+\.\d+', version or ''):
        raise ValueError(f'invalid client version {version!r}')
    manifest_out = manifest_out or os.path.join(client_dir, CLIENT_INTEGRITY_MANIFEST)
    sig_out = sig_out or (manifest_out + '.sig')
    os.makedirs(os.path.dirname(manifest_out), exist_ok=True)
    files = client_integrity_files(client_dir, platform)
    manifest_bytes = client_integrity_bytes(client_dir, version, commit, files, platform)
    if remote:
        tag = (tag or version).strip()
        if tag != version:
            raise PolicyError(f'the release tag {tag!r} is not the version {version!r}')
        public = remote_public_key(official, trusted)
        signer = RemoteSigner(env, tag, public)
        raw_sig = signer.sign('client-integrity', CLIENT_INTEGRITY_SIGN_DOMAIN + manifest_bytes)
    else:
        with SigningKey(env) as key:
            if not key.present:
                if official:
                    raise PolicyError('an official release must be signed: HNMO_SIGNING_KEY or HNMO_SIGNING_KEY_FILE is not set')
                raise PolicyError('no signing key (HNMO_SIGNING_KEY / HNMO_SIGNING_KEY_FILE)')
            public = authorized_public_key(key, official, trusted)
            raw_sig = key.sign(CLIENT_INTEGRITY_SIGN_DOMAIN + manifest_bytes)
    write_atomic(manifest_out, manifest_bytes)
    write_atomic(sig_out, signature_file_bytes(raw_sig, public))
    return verify_client_integrity(client_dir, [public], expected_version=version,
                                   manifest_path=manifest_out, sig_path=sig_out, platform=platform)


def verify_client_integrity(client_dir: str, public_keys: list[bytes], revoked: set[str] | None = None,
                            expected_version: str | None = None, manifest_path: str | None = None,
                            sig_path: str | None = None, platform: str = 'windows') -> dict:
    revoked = revoked or set()
    trusted = {key_id(k): k for k in public_keys}
    manifest_path = manifest_path or os.path.join(client_dir, CLIENT_INTEGRITY_MANIFEST)
    sig_path = sig_path or os.path.join(client_dir, CLIENT_INTEGRITY_SIG)
    try:
        with open(manifest_path, 'rb') as f:
            manifest_bytes = f.read()
        with open(sig_path, 'rb') as f:
            sig_bytes = f.read()
    except FileNotFoundError as e:
        raise VerifyError(f'missing {e.filename}') from e
    kid, signature = parse_signature_file(sig_bytes)
    if kid in revoked:
        raise VerifyError(f'{os.path.basename(sig_path)}: key {kid} is revoked')
    if kid not in trusted:
        raise VerifyError(f'{os.path.basename(sig_path)}: key {kid} is not a trusted key')
    if not verify_signature(CLIENT_INTEGRITY_SIGN_DOMAIN + manifest_bytes, signature, trusted[kid]):
        raise VerifyError(f'{os.path.basename(manifest_path)}: the signature does not verify')
    try:
        doc = json.loads(manifest_bytes.decode('utf-8'))
    except (UnicodeDecodeError, ValueError) as e:
        raise VerifyError(f'{os.path.basename(manifest_path)} is not JSON') from e
    if not isinstance(doc, dict) or doc.get('schemaVersion') != SIGNATURE_SCHEMA or doc.get('artifactType') != CLIENT_INTEGRITY_ARTIFACT_TYPE:
        raise VerifyError(f'{os.path.basename(manifest_path)}: invalid schemaVersion or artifactType')
    if expected_version is not None and doc.get('version') != expected_version:
        raise VerifyError(f'{os.path.basename(manifest_path)} is for {doc.get("version")!r}, expected {expected_version!r}')
    entries = doc.get('files')
    if not isinstance(entries, list) or not entries:
        raise VerifyError(f'{os.path.basename(manifest_path)}: missing files list')
    listed_paths: list[str] = []
    client_root = os.path.realpath(client_dir)
    for entry in entries:
        if not isinstance(entry, dict) or not isinstance(entry.get('path'), str) or not isinstance(entry.get('sha256'), str):
            raise VerifyError(f'{os.path.basename(manifest_path)}: malformed file entry')
        rel = entry['path']
        if os.path.isabs(rel) or '\\' in rel or '..' in rel.split('/'):
            raise VerifyError(f'{os.path.basename(manifest_path)}: unsafe path {rel!r}')
        full = os.path.realpath(os.path.join(client_root, rel))
        if not (full == client_root or full.startswith(client_root + os.sep)) or not os.path.isfile(full):
            raise VerifyError(f'{os.path.basename(manifest_path)} lists missing file {rel}')
        if sha256_file(full) != entry['sha256']:
            raise VerifyError(f'{rel} does not match {os.path.basename(manifest_path)}')
        listed_paths.append(rel)
    check_unique(listed_paths)
    listed_set = set(listed_paths)
    for req in client_required_files(platform):
        if req not in listed_set:
            raise VerifyError(f'{os.path.basename(manifest_path)} does not list required file {req}')
    return {'version': doc.get('version'), 'keyId': kid, 'fileCount': len(listed_paths)}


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
    s.add_argument('--remote-signer', action='store_true', help='sign through the developer hub (HUB_URL, RELEASE_PUBLISH_KEY)')
    s.add_argument('--tag', help='release tag for the remote signer (default: the version in version.json)')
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
    sc = sub.add_parser('sign-client')
    sc.add_argument('--zip', required=True)
    sc.add_argument('--version', required=True)
    sc.add_argument('--commit', default='unknown')
    sc.add_argument('--manifest')
    sc.add_argument('--sig')
    sc.add_argument('--platform', default='windows')
    sc.add_argument('--arch', default='x64')
    sc.add_argument('--trusted-public-key')
    sc.add_argument('--official', action='store_true')
    sc.add_argument('--remote-signer', action='store_true')
    sc.add_argument('--tag')
    vc = sub.add_parser('verify-client')
    vc.add_argument('--zip', required=True)
    vc.add_argument('--manifest', required=True)
    vc.add_argument('--sig', required=True)
    vc.add_argument('--version')
    vc.add_argument('--public-key', action='append', default=[])
    vc.add_argument('--revoked-key-id', action='append', default=[])
    sp = sub.add_parser('sign-pak')
    sp.add_argument('--manifest', required=True)
    sp.add_argument('--sig')
    sp.add_argument('--version')
    sp.add_argument('--tag')
    sp.add_argument('--trusted-public-key')
    sp.add_argument('--official', action='store_true')
    sp.add_argument('--remote-signer', action='store_true')
    vp = sub.add_parser('verify-pak')
    vp.add_argument('--manifest', required=True)
    vp.add_argument('--sig', required=True)
    vp.add_argument('--public-key', action='append', default=[])
    vp.add_argument('--revoked-key-id', action='append', default=[])
    sf = sub.add_parser('sign-file')
    sf.add_argument('--file', required=True)
    sf.add_argument('--sig')
    sf.add_argument('--trusted-public-key')
    sf.add_argument('--official', action='store_true')
    vf = sub.add_parser('verify-file')
    vf.add_argument('--file', required=True)
    vf.add_argument('--sig', required=True)
    vf.add_argument('--public-key', action='append', default=[])
    vf.add_argument('--revoked-key-id', action='append', default=[])
    sci = sub.add_parser('sign-client-integrity')
    sci.add_argument('--client-dir', required=True)
    sci.add_argument('--version', required=True)
    sci.add_argument('--commit', default='unknown')
    sci.add_argument('--manifest')
    sci.add_argument('--sig')
    sci.add_argument('--trusted-public-key')
    sci.add_argument('--official', action='store_true')
    sci.add_argument('--remote-signer', action='store_true')
    sci.add_argument('--tag')
    sci.add_argument('--platform', default='windows', choices=sorted(CLIENT_LAYOUTS))
    vci = sub.add_parser('verify-client-integrity')
    vci.add_argument('--client-dir', required=True)
    vci.add_argument('--manifest')
    vci.add_argument('--sig')
    vci.add_argument('--version')
    vci.add_argument('--platform', default='windows', choices=sorted(CLIENT_LAYOUTS))
    vci.add_argument('--public-key', action='append', default=[])
    vci.add_argument('--revoked-key-id', action='append', default=[])
    args = parser.parse_args(argv)
    env = dict(os.environ)
    try:
        if args.command == 'sign':
            official = args.official or truthy('HNMO_OFFICIAL_RELEASE', env)
            remote = args.remote_signer or truthy('HNMO_REMOTE_SIGNER', env)
            if args.tag and not remote:
                raise PolicyError('--tag is used with the remote signer only')
            result = sign_folder(args.folder, args.target, env, official, args.trusted_public_key, remote, args.tag)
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
        elif args.command == 'sign-client':
            official = args.official or truthy('HNMO_OFFICIAL_RELEASE', env)
            remote = args.remote_signer or truthy('HNMO_REMOTE_SIGNER', env)
            if args.tag and not remote:
                raise PolicyError('--tag is used with the remote signer only')
            manifest_out = args.manifest or (os.path.splitext(args.zip)[0] + '.manifest.json')
            sig_out = args.sig or (manifest_out + '.sig')
            result = sign_client(args.zip, args.version, args.commit, manifest_out, sig_out, env, official,
                                 args.trusted_public_key, remote, args.tag, args.platform, args.arch)
            print(f"Signed client: {os.path.basename(manifest_out)} (key {result['keyId']}, version {result['version']})")
        elif args.command == 'verify-client':
            keys, revoked = default_trust()
            if args.public_key:
                keys = []
                for p in args.public_key:
                    with open(p, 'rb') as f:
                        keys.append(f.read())
            result = verify_client(args.zip, args.manifest, args.sig, keys,
                                   revoked | {k.lower() for k in args.revoked_key_id}, expected_version=args.version)
            print(f"Verified client: {result['platform']}/{result['arch']} {result['version']} (key {result['keyId']})")
        elif args.command == 'sign-pak':
            official = args.official or truthy('HNMO_OFFICIAL_RELEASE', env)
            remote = args.remote_signer or truthy('HNMO_REMOTE_SIGNER', env)
            sig_out = args.sig or (args.manifest + '.sig')
            result = sign_pak(args.manifest, sig_out, env, official, args.trusted_public_key, remote, args.tag, args.version)
            print(f"Signed pak manifest: {os.path.basename(sig_out)} (key {result['keyId']})")
        elif args.command == 'verify-pak':
            keys, revoked = default_trust()
            if args.public_key:
                keys = [open(p, 'rb').read() for p in args.public_key]
            result = verify_pak_manifest(args.manifest, args.sig, keys, revoked | {k.lower() for k in args.revoked_key_id})
            print(f"Verified pak manifest (key {result['keyId']})")
        elif args.command == 'sign-file':
            official = args.official or truthy('HNMO_OFFICIAL_RELEASE', env)
            sig_out = args.sig or (args.file + '.sig')
            result = sign_file(args.file, sig_out, env, official, args.trusted_public_key)
            print(f"Signed file: {os.path.basename(sig_out)} (key {result['keyId']}, sha256 {result['sha256']})")
        elif args.command == 'verify-file':
            keys, revoked = default_trust()
            if args.public_key:
                keys = [open(p, 'rb').read() for p in args.public_key]
            result = verify_file(args.file, args.sig, keys, revoked | {k.lower() for k in args.revoked_key_id})
            print(f"Verified file: {os.path.basename(args.file)} (key {result['keyId']}, sha256 {result['sha256']})")
        elif args.command == 'sign-client-integrity':
            official = args.official or truthy('HNMO_OFFICIAL_RELEASE', env)
            remote = args.remote_signer or truthy('HNMO_REMOTE_SIGNER', env)
            if args.tag and not remote:
                raise PolicyError('--tag is used with the remote signer only')
            result = sign_client_integrity(args.client_dir, args.version, args.commit, env, official,
                                           args.trusted_public_key, remote, args.tag, args.manifest, args.sig,
                                           args.platform)
            print(f"Signed client integrity ({result['fileCount']} file(s), key {result['keyId']}, version {result['version']})")
        elif args.command == 'verify-client-integrity':
            keys, revoked = default_trust()
            if args.public_key:
                keys = [open(p, 'rb').read() for p in args.public_key]
            result = verify_client_integrity(args.client_dir, keys,
                                             revoked | {k.lower() for k in args.revoked_key_id},
                                             expected_version=args.version, manifest_path=args.manifest, sig_path=args.sig,
                                             platform=args.platform)
            print(f"Verified client integrity ({result['fileCount']} file(s), key {result['keyId']}, version {result['version']})")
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
    except HubError as e:
        print(f'ERROR: remote signer: {e}', file=sys.stderr)
        return 5
    except (OSError, ValueError, KeyError) as e:
        print(f'ERROR: {e}', file=sys.stderr)
        return 2
    return 0


if __name__ == '__main__':
    sys.exit(main(sys.argv[1:]))
