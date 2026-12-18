#!/usr/bin/env python3
"""Tests for Linux .deb architecture enforcement and container smoke workflow contracts."""
from __future__ import annotations

import io
import json
import os
import re
import shutil
import struct
import subprocess
import sys
import tarfile
import tempfile
import unittest
import zipfile
from pathlib import Path

try:
    import yaml  # type: ignore
except ImportError:  # pragma: no cover - optional on minimal runners
    yaml = None

TOOLS_DIR = Path(__file__).resolve().parent
REPO_ROOT = TOOLS_DIR.parents[3]
SMOKE_SCRIPT = TOOLS_DIR / "smoke-unix-package.sh"
WORKFLOW_PATH = REPO_ROOT / ".github" / "workflows" / "hnmo-package.yml"

EM_X86_64 = 62
EM_AARCH64 = 183


def find_bash() -> str | None:
    if os.name != "nt":
        return shutil.which("bash")
    # Prefer Git for Windows' usr/bin/bash.exe so System32 bash (WSL) and Git/bin/bash.exe
    # (which prepends /usr/bin ahead of fake_bin on PATH) are avoided.
    git = shutil.which("git")
    if git:
        for parent in Path(git).resolve().parents[:3]:
            usr_bash = parent / "usr" / "bin" / "bash.exe"
            if usr_bash.is_file():
                return str(usr_bash)
            bin_bash = parent / "bin" / "bash.exe"
            if bin_bash.is_file():
                return str(bin_bash)
    return None


BASH = find_bash()


def make_elf_stub(machine: int) -> bytes:
    e_ident = b"\x7fELF\x02\x01\x01" + b"\x00" * 9
    return e_ident + struct.pack("<HHI", 2, machine, 1) + b"\x00" * 40


def make_hnmo_zip(
    rid: str,
    elf_machine: int,
    package_target: str | None = None,
    omit_entries: tuple[str, ...] = (),
    corrupt_entries: dict[str, bytes] | None = None,
) -> bytes:
    target = package_target or rid
    arch_label = "arm64" if "arm64" in target else "x64"
    buf = io.BytesIO()
    elf = make_elf_stub(elf_machine)
    corrupt = corrupt_entries or {}
    version_json = json.dumps(
        {
            "version": "1.0.7",
            "build": "HNMO-TEST",
            "buildMetadata": {
                "schemaVersion": 1,
                "packageTarget": target,
                "platform": "linux",
                "architecture": arch_label,
            },
        }
    ).encode("utf-8")
    entries: dict[str, bytes] = {
        "HNMO/version.json": version_json,
        "HNMO/start-hnmo.sh": b"#!/usr/bin/env bash\nexit 0\n",
        "HNMO/web/HNMO": elf,
        "HNMO/server/HNMO.Startup": elf,
        f"HNMO/postgres/{rid}/bin/postgres": elf,
    }
    for name in omit_entries:
        entries.pop(name, None)
    entries.update(corrupt)
    with zipfile.ZipFile(buf, "w") as zf:
        for name, data in entries.items():
            zf.writestr(name, data)
    return buf.getvalue()


def _tar_gz_bytes(entries: dict[str, tuple[bytes, int]]) -> bytes:
    buf = io.BytesIO()
    with tarfile.open(fileobj=buf, mode="w:gz") as tf:
        for name, (data, mode) in entries.items():
            info = tarfile.TarInfo(name)
            info.size = len(data)
            info.mode = mode
            tf.addfile(info, io.BytesIO(data))
    return buf.getvalue()


def _ar_archive(members: list[tuple[str, bytes]]) -> bytes:
    chunks = [b"!<arch>\n"]
    for name, data in members:
        header = (
            name.encode("ascii").ljust(16, b" ")
            + b"0".ljust(12, b" ")
            + b"0".ljust(6, b" ")
            + b"0".ljust(6, b" ")
            + b"100644".ljust(8, b" ")
            + str(len(data)).encode("ascii").ljust(10, b" ")
            + b"`\n"
        )
        assert len(header) == 60
        chunks.append(header)
        chunks.append(data)
        if len(data) % 2 == 1:
            chunks.append(b"\n")
    return b"".join(chunks)


def build_deb_fixture(
    path: Path,
    deb_arch: str,
    rid: str,
    elf_machine: int,
    package_target: str | None = None,
    omit_zip_entries: tuple[str, ...] = (),
    corrupt_zip_entries: dict[str, bytes] | None = None,
) -> Path:
    control_text = (
        "Package: hnmo\n"
        "Version: 1.0.7\n"
        "Section: games\n"
        "Priority: optional\n"
        f"Architecture: {deb_arch}\n"
        "Maintainer: HNMO\n"
        "Description: HNMO desktop server launcher\n"
    ).encode("utf-8")
    control_tar = _tar_gz_bytes({"./control": (control_text, 0o644)})
    desktop_bytes = (TOOLS_DIR / "Start HNMO.desktop").read_bytes()
    hnmo_zip = make_hnmo_zip(
        rid=rid,
        elf_machine=elf_machine,
        package_target=package_target,
        omit_entries=omit_zip_entries,
        corrupt_entries=corrupt_zip_entries,
    )
    data_tar = _tar_gz_bytes(
        {
            "./usr/share/applications/hnmo.desktop": (desktop_bytes, 0o644),
            "./usr/bin/hnmo": (b"#!/usr/bin/env bash\necho installed-hnmo-bin\n", 0o755),
            "./usr/lib/hnmo/HNMO.zip": (hnmo_zip, 0o644),
        }
    )
    deb_bytes = _ar_archive(
        [
            ("debian-binary", b"2.0\n"),
            ("control.tar.gz", control_tar),
            ("data.tar.gz", data_tar),
        ]
    )
    path.write_bytes(deb_bytes)
    return path


DEB_HELPER_PY = r"""
import bz2, gzip, io, lzma, os, sys, tarfile

def read_ar(deb_path):
    data = open(deb_path, "rb").read()
    if not data.startswith(b"!<arch>\n"):
        raise SystemExit(f"Not an ar archive: {deb_path}")
    pos = 8
    members = {}
    while pos < len(data):
        hdr = data[pos:pos + 60]
        if len(hdr) < 60:
            break
        name = hdr[:16].decode("ascii").rstrip(" /")
        size = int(hdr[48:58].decode("ascii").strip())
        pos += 60
        members[name] = data[pos:pos + size]
        pos += size + (size % 2)
    return members

def extract_tar(tf, dest):
    os.makedirs(dest, exist_ok=True)
    try:
        tf.extractall(dest, filter="tar")
    except TypeError:
        tf.extractall(dest)

def read_field(deb_path, field):
    members = read_ar(deb_path)
    ctrl_name = next(k for k in members if k.startswith("control.tar"))
    with tarfile.open(fileobj=io.BytesIO(members[ctrl_name]), mode="r:*") as tf:
        for m in tf.getmembers():
            if m.name.lstrip("./") == "control":
                text = tf.extractfile(m).read().decode("utf-8")
                for line in text.splitlines():
                    if line.startswith(f"{field}:"):
                        return line.split(":", 1)[1].strip()
    raise SystemExit(f"Missing control field {field}")

cmd = sys.argv[1]
if cmd == "field":
    print(read_field(sys.argv[2], sys.argv[3]))
elif cmd == "extract":
    deb_path, dest = sys.argv[2], sys.argv[3]
    members = read_ar(deb_path)
    data_name = next(k for k in members if k.startswith("data.tar"))
    with tarfile.open(fileobj=io.BytesIO(members[data_name]), mode="r:*") as tf:
        extract_tar(tf, dest)
elif cmd == "fsys-tarfile":
    deb_path = sys.argv[2]
    members = read_ar(deb_path)
    data_name = next(k for k in members if k.startswith("data.tar"))
    raw = members[data_name]
    if data_name.endswith(".gz"):
        raw = gzip.decompress(raw)
    elif data_name.endswith(".xz"):
        raw = lzma.decompress(raw)
    elif data_name.endswith(".bz2"):
        raw = bz2.decompress(raw)
    sys.stdout.buffer.write(raw)
elif cmd == "apt-install":
    deb_path, root_dir, state_file = sys.argv[2], sys.argv[3], sys.argv[4]
    arch = read_field(deb_path, "Architecture")
    members = read_ar(deb_path)
    data_name = next(k for k in members if k.startswith("data.tar"))
    with tarfile.open(fileobj=io.BytesIO(members[data_name]), mode="r:*") as tf:
        extract_tar(tf, root_dir)
    os.makedirs(os.path.dirname(state_file), exist_ok=True)
    with open(state_file, "w", encoding="utf-8") as fh:
        fh.write(f"install ok installed\t{arch}\n")
"""


FAKE_LINUX_TOOLS = r"""#!/usr/bin/env bash
set -eu
tool=${0##*/}
case "$tool" in
  uname)
    case "$1" in
      -s) echo Linux ;;
      -m) echo "$FIXTURE_MACHINE" ;;
    esac
    ;;
  dpkg-deb)
    printf '%s\n' "$*" >> "$FIXTURE_DPKG_LOG"
    if [ -n "${REAL_DPKG_DEB:-}" ] && [ -x "${REAL_DPKG_DEB}" ]; then
      exec "$REAL_DPKG_DEB" "$@"
    fi
    case "${1:-}" in
      -f)
        exec "$FIXTURE_PYTHON" "$FIXTURE_DEB_HELPER" field "$2" "$3"
        ;;
      -x)
        exec "$FIXTURE_PYTHON" "$FIXTURE_DEB_HELPER" extract "$2" "$3"
        ;;
      --fsys-tarfile)
        exec "$FIXTURE_PYTHON" "$FIXTURE_DEB_HELPER" fsys-tarfile "$2"
        ;;
      *)
        exit 2
        ;;
    esac
    ;;
  dpkg-query)
    printf '%s\n' "$*" >> "$FIXTURE_DPKG_QUERY_LOG"
    [ -f "$FIXTURE_INSTALLED_STATE" ] || exit 1
    cat "$FIXTURE_INSTALLED_STATE"
    ;;
  sudo)
    printf '%s\n' "$*" >> "$FIXTURE_SUDO_LOG"
    if [ "${FIXTURE_ALLOW_SUDO:-1}" != 1 ]; then
      echo "sudo: a password is required" >&2
      exit 1
    fi
    while [ $# -gt 0 ]; do
      case "$1" in
        -n|-E) shift ;;
        *) break ;;
      esac
    done
    exec "$@"
    ;;
  apt-get)
    printf '%s\n' "$*" >> "$FIXTURE_APT_LOG"
    sub="${1:-}"
    shift || true
    case "$sub" in
      install)
        deb_arg=""
        for arg in "$@"; do
          case "$arg" in
            *.deb) deb_arg="$arg" ;;
          esac
        done
        [ -n "$deb_arg" ] || exit 2
        "$FIXTURE_PYTHON" "$FIXTURE_DEB_HELPER" apt-install "$deb_arg" "$HNMO_INSTALLED_ROOT" "$FIXTURE_INSTALLED_STATE"
        ;;
      remove)
        rm -rf "$HNMO_INSTALLED_ROOT/usr" "$FIXTURE_INSTALLED_STATE"
        ;;
      *)
        exit 2
        ;;
    esac
    ;;
  desktop-file-validate)
    printf '%s\n' "$*" >> "$FIXTURE_VALIDATE_LOG"
    test -f "$1"
    ;;
  sleep)
    ;;
  gio)
    [ "$1" = launch ]
    desktop="$2"
    printf '%s\n' "$*" >> "$FIXTURE_GIO_LOG"
    test -f "$desktop"
    command -v hnmo >/dev/null 2>&1
    printf '%s\n' "$(command -v hnmo)" >> "$FIXTURE_GIO_LOG"
    hnmo >/dev/null
    pkg_usr="${desktop%/share/applications/hnmo.desktop}"
    test -f "$pkg_usr/lib/hnmo/HNMO.zip"
    folder="$XDG_DATA_HOME/HNMO"
    db="$folder/save/database"
    logs="$folder/save/logs"
    bin="$folder/postgres/$FIXTURE_RID/bin"
    mkdir -p "$db" "$logs" "$bin"
    printf '16\n' > "$db/PG_VERSION"
    printf '1234\n' > "$folder/save/hnmo.pid"
    printf '1235\n' > "$folder/save/server.pid"
    printf '1236\n' > "$db/postmaster.pid"
    printf 'started\n' > "$logs/launcher.log"
    printf '%s\n' "$bin/postgres -D x" > "${FIXTURE_PS_FILE:-$folder/save/fake-ps.txt}"
    cp "$0" "$bin/pg_ctl"
    cp "$0" "$bin/pg_dump"
    cp "$0" "$folder/stop-hnmo.sh"
    ;;
  ps)
    if [ "${3:-}" = -o ] && [ "${4:-}" = "command=" ]; then
      if [ -f "${FIXTURE_PS_FILE:-}" ]; then
        cat "$FIXTURE_PS_FILE"
      else
        echo "$XDG_DATA_HOME/HNMO/postgres/$FIXTURE_RID/bin/postgres -D x"
      fi
    else
      echo "$2 1 S fake-hnmo"
    fi
    ;;
  pg_ctl)
    [ "$1" = status ] && [ "$2" = -D ] && [ -f "$3/PG_VERSION" ]
    echo 'pg_ctl: server is running (PID: 1236)'
    ;;
  pg_dump)
    [ "$1" = --version ]
    echo 'pg_dump (PostgreSQL) 16.16'
    ;;
  stop-hnmo.sh)
    echo 'fixture cleanup invoked'
    ;;
  curl)
    for arg in "$@"; do
      case "$arg" in
        http://127.0.0.1:8095/)
          printf 302
          exit 0
          ;;
      esac
    done
    printf 200
    ;;
  start-hnmo.sh)
    folder="${0%/*}"
    db="$folder/save/database"
    logs="$folder/save/logs"
    bin="$folder/postgres/$FIXTURE_RID/bin"
    mkdir -p "$db" "$logs" "$bin"
    printf '16\n' > "$db/PG_VERSION"
    printf '1234\n' > "$folder/save/hnmo.pid"
    printf '1235\n' > "$folder/save/server.pid"
    printf '1236\n' > "$db/postmaster.pid"
    printf 'started\n' > "$logs/launcher.log"
    printf '%s\n' "$bin/postgres -D x" > "${FIXTURE_PS_FILE:-$folder/save/fake-ps.txt}"
    cp "$FIXTURE_TOOL_BIN" "$bin/pg_ctl"
    cp "$FIXTURE_TOOL_BIN" "$bin/pg_dump"
    cp "$FIXTURE_TOOL_BIN" "$folder/stop-hnmo.sh"
    ;;
  *)
    exit 99
    ;;
esac
"""


@unittest.skipUnless(BASH, "bash is required")
class LinuxContainerSmokeTests(unittest.TestCase):
    def _setup_env(
        self,
        root: Path,
        machine: str,
        rid: str,
        allow_sudo: bool = True,
    ) -> tuple[dict[str, str], dict[str, Path]]:
        fake_bin = root / "bin"
        fake_bin.mkdir(parents=True, exist_ok=True)
        installed_root = root / "installed"
        installed_root.mkdir(parents=True, exist_ok=True)
        deb_helper = root / "deb_helper.py"
        deb_helper.write_text(DEB_HELPER_PY, encoding="utf-8")
        logs = {
            "dpkg": root / "dpkg-deb.log",
            "dpkg_query": root / "dpkg-query.log",
            "apt": root / "apt-get.log",
            "sudo": root / "sudo.log",
            "validate": root / "validate.log",
            "gio": root / "gio.log",
            "state": root / "installed-state.txt",
            "installed_root": installed_root,
        }
        for key in ("dpkg", "dpkg_query", "apt", "sudo", "validate", "gio"):
            logs[key].write_text("", encoding="utf-8")
        real_dpkg = shutil.which("dpkg-deb") or ""

        for tool in (
            "uname",
            "dpkg-deb",
            "dpkg-query",
            "sudo",
            "apt-get",
            "desktop-file-validate",
            "gio",
            "ps",
            "curl",
            "sleep",
        ):
            p = fake_bin / tool
            p.write_text(FAKE_LINUX_TOOLS, encoding="utf-8")
            p.chmod(0o755)

        py_dir = str(Path(sys.executable).resolve().parent)
        path_parts = [str(fake_bin), py_dir]
        if os.name == "nt" and BASH:
            path_parts.append(str(Path(BASH).resolve().parent))
        path_parts.append(os.environ.get("PATH", os.defpath))
        env = dict(os.environ)
        env.update(
            {
                "PATH": os.pathsep.join(path_parts),
                "RUNNER_TEMP": str(root),
                "HNMO_DEVELOPER_HUB": "off",
                "HNMO_INSTALLED_ROOT": str(installed_root),
                "FIXTURE_MACHINE": machine,
                "FIXTURE_RID": rid,
                "FIXTURE_PYTHON": sys.executable,
                "FIXTURE_DEB_HELPER": str(deb_helper),
                "FIXTURE_DPKG_LOG": str(logs["dpkg"]),
                "FIXTURE_DPKG_QUERY_LOG": str(logs["dpkg_query"]),
                "FIXTURE_APT_LOG": str(logs["apt"]),
                "FIXTURE_SUDO_LOG": str(logs["sudo"]),
                "FIXTURE_VALIDATE_LOG": str(logs["validate"]),
                "FIXTURE_GIO_LOG": str(logs["gio"]),
                "FIXTURE_INSTALLED_STATE": str(logs["state"]),
                "FIXTURE_PS_FILE": str(root / "fake-ps.txt"),
                "FIXTURE_ALLOW_SUDO": "1" if allow_sudo else "0",
                "REAL_DPKG_DEB": real_dpkg,
            }
        )
        return env, logs

    def _run_smoke(
        self,
        root: Path,
        machine: str,
        rid: str,
        args: list[str],
        preinstall_deb: Path | None = None,
        allow_sudo: bool = True,
    ) -> tuple[subprocess.CompletedProcess[str], dict[str, list[str]], Path]:
        env, logs = self._setup_env(root, machine, rid, allow_sudo=allow_sudo)
        if preinstall_deb is not None:
            subprocess.run(
                [
                    sys.executable,
                    str(root / "deb_helper.py"),
                    "apt-install",
                    str(preinstall_deb),
                    str(logs["installed_root"]),
                    str(logs["state"]),
                ],
                check=True,
            )
        res = subprocess.run(
            [BASH, str(SMOKE_SCRIPT), *args],
            env=env,
            stdout=subprocess.PIPE,
            stderr=subprocess.STDOUT,
            text=True,
            timeout=120,
        )
        parsed_logs = {
            k: [line for line in logs[k].read_text(encoding="utf-8").splitlines() if line.strip()]
            for k in ("dpkg", "dpkg_query", "apt", "sudo", "validate", "gio")
        }
        return res, parsed_logs, logs["installed_root"]

    def _populate_release_debs(self, artifacts: Path) -> tuple[Path, Path, Path]:
        x64_deb = build_deb_fixture(artifacts / "HNMO-linux-x64.deb", "amd64", "linux-x64", EM_X86_64)
        alias_deb = artifacts / "HNMO-linux.deb"
        shutil.copy2(x64_deb, alias_deb)
        arm64_deb = build_deb_fixture(artifacts / "HNMO-linux-arm64.deb", "arm64", "linux-arm64", EM_AARCH64)
        return x64_deb, alias_deb, arm64_deb

    def test_arm64_directory_mode_opens_arm64_deb_never_x64_alias(self) -> None:
        with tempfile.TemporaryDirectory(prefix="hnmo arm64 smoke ") as tmp:
            root = Path(tmp)
            artifacts = root / "artifacts"
            artifacts.mkdir()
            self._populate_release_debs(artifacts)

            res, logs, installed_root = self._run_smoke(root, "aarch64", "linux-arm64", [str(artifacts)])
            self.assertEqual(res.returncode, 0, res.stdout)
            self.assertIn("started on linux-arm64", res.stdout)
            self.assertTrue(
                any("HNMO-linux-arm64.deb" in c for c in logs["dpkg"]),
                f"Expected HNMO-linux-arm64.deb, got: {logs['dpkg']}",
            )
            self.assertFalse(
                any("HNMO-linux.deb" in c or "HNMO-linux-x64.deb" in c for c in logs["dpkg"]),
                f"ARM64 check must NEVER open x64 alias HNMO-linux.deb: {logs['dpkg']}",
            )
            self.assertFalse(
                any(c.startswith("-x ") for c in logs["dpkg"]),
                f"Should install via apt-get and launch installed paths, not unpack via dpkg-deb -x: {logs['dpkg']}",
            )
            self.assertTrue(any(c.startswith("install ") and "HNMO-linux-arm64.deb" in c for c in logs["apt"]), logs["apt"])
            expected_desktop = f"{installed_root}/usr/share/applications/hnmo.desktop".replace("\\", "/")
            self.assertIn(expected_desktop, [p.replace("\\", "/") for p in logs["validate"]])
            self.assertTrue(any(expected_desktop in line.replace("\\", "/") for line in logs["gio"]), logs["gio"])

    def test_arm64_directory_mode_fails_without_arm64_deb_never_falls_back_to_alias(self) -> None:
        with tempfile.TemporaryDirectory(prefix="hnmo arm64 nofallback ") as tmp:
            root = Path(tmp)
            artifacts = root / "artifacts"
            artifacts.mkdir()
            x64_deb = build_deb_fixture(artifacts / "HNMO-linux-x64.deb", "amd64", "linux-x64", EM_X86_64)
            shutil.copy2(x64_deb, artifacts / "HNMO-linux.deb")

            res, logs, _ = self._run_smoke(root, "aarch64", "linux-arm64", [str(artifacts)])
            self.assertNotEqual(res.returncode, 0, f"Expected failure without arm64 deb:\n{res.stdout}")
            self.assertIn("FAIL resolve-linux-package", res.stdout, res.stdout)
            self.assertFalse(
                any("HNMO-linux.deb" in c or "HNMO-linux-x64.deb" in c for c in logs["dpkg"]),
                f"ARM64 must not fall back to HNMO-linux.deb: {logs['dpkg']}",
            )

    def test_preinstalled_container_path_launches_installed_paths_without_sudo(self) -> None:
        for machine, rid, deb_name in (
            ("aarch64", "linux-arm64", "HNMO-linux-arm64.deb"),
            ("x86_64", "linux-x64", "HNMO-linux-x64.deb"),
        ):
            with self.subTest(machine=machine, deb=deb_name):
                with tempfile.TemporaryDirectory(prefix="hnmo preinstalled ") as tmp:
                    root = Path(tmp)
                    artifacts = root / "artifacts"
                    artifacts.mkdir()
                    self._populate_release_debs(artifacts)
                    target_deb = artifacts / deb_name

                    res, logs, installed_root = self._run_smoke(
                        root,
                        machine,
                        rid,
                        ["--deb", str(target_deb)],
                        preinstall_deb=target_deb,
                        allow_sudo=False,
                    )
                    self.assertEqual(res.returncode, 0, res.stdout)
                    self.assertIn(f"started on {rid}", res.stdout)
                    self.assertEqual(logs["apt"], [], "Pre-installed container path must not invoke apt-get install or remove")
                    self.assertFalse(any(c.startswith("-x ") for c in logs["dpkg"]), logs["dpkg"])
                    expected_desktop = f"{installed_root}/usr/share/applications/hnmo.desktop".replace("\\", "/")
                    self.assertEqual([p.replace("\\", "/") for p in logs["validate"]], [expected_desktop])
                    self.assertIn(f"launch {expected_desktop}", [p.replace("\\", "/") for p in logs["gio"]])
                    self.assertTrue(
                        any(line.replace("\\", "/").endswith("/installed/usr/bin/hnmo") for line in logs["gio"]),
                        logs["gio"],
                    )

    def test_stale_preinstalled_deb_fails_without_sudo(self) -> None:
        with tempfile.TemporaryDirectory(prefix="hnmo stale installed ") as tmp:
            root = Path(tmp)
            artifacts = root / "artifacts"
            artifacts.mkdir()
            x64_deb, _, arm64_deb = self._populate_release_debs(artifacts)

            res, logs, _ = self._run_smoke(
                root,
                "aarch64",
                "linux-arm64",
                ["--deb", str(arm64_deb)],
                preinstall_deb=x64_deb,
                allow_sudo=False,
            )
            self.assertNotEqual(res.returncode, 0, res.stdout)
            self.assertIn("FAIL ensure-linux-package-installed", res.stdout, res.stdout)
            self.assertEqual(logs["gio"], [], "Must never launch stale x64 installed package on arm64")

    def test_explicit_deb_flag_and_positional_deb_open_exact_installed_deb(self) -> None:
        for machine, rid, deb_name in (
            ("aarch64", "linux-arm64", "HNMO-linux-arm64.deb"),
            ("x86_64", "linux-x64", "HNMO-linux-x64.deb"),
        ):
            for use_flag in (True, False):
                with self.subTest(machine=machine, deb=deb_name, use_flag=use_flag):
                    with tempfile.TemporaryDirectory(prefix="hnmo exact deb ") as tmp:
                        root = Path(tmp)
                        artifacts = root / "artifacts"
                        artifacts.mkdir()
                        self._populate_release_debs(artifacts)
                        target_deb = artifacts / deb_name
                        args = ["--deb", str(target_deb)] if use_flag else [str(target_deb)]

                        res, logs, _ = self._run_smoke(root, machine, rid, args)
                        self.assertEqual(res.returncode, 0, res.stdout)
                        self.assertIn(f"started on {rid}", res.stdout)
                        self.assertTrue(
                            any(c.startswith("-f ") and deb_name in c for c in logs["dpkg"]),
                            f"Expected dpkg-deb -f Architecture check on {deb_name}, got: {logs['dpkg']}",
                        )
                        self.assertTrue(
                            any(c.startswith("--fsys-tarfile ") and deb_name in c for c in logs["dpkg"]),
                            f"Expected dpkg-deb --fsys-tarfile check on {deb_name}, got: {logs['dpkg']}",
                        )
                        self.assertFalse(
                            any("HNMO-linux.deb" in c for c in logs["dpkg"]),
                            f"Explicit deb mode must never open HNMO-linux.deb alias: {logs['dpkg']}",
                        )
                        self.assertTrue(
                            any(c.startswith("install ") and deb_name in c for c in logs["apt"]),
                            logs["apt"],
                        )
                        self.assertTrue(any(c.startswith("remove ") for c in logs["apt"]), logs["apt"])

    def test_missing_explicit_deb_fails_without_fallback_to_alias(self) -> None:
        with tempfile.TemporaryDirectory(prefix="hnmo missing deb ") as tmp:
            root = Path(tmp)
            artifacts = root / "artifacts"
            artifacts.mkdir()
            x64_deb = build_deb_fixture(artifacts / "HNMO-linux-x64.deb", "amd64", "linux-x64", EM_X86_64)
            shutil.copy2(x64_deb, artifacts / "HNMO-linux.deb")
            missing_deb = artifacts / "HNMO-linux-arm64.deb"

            res, logs, _ = self._run_smoke(root, "aarch64", "linux-arm64", ["--deb", str(missing_deb)])
            self.assertNotEqual(res.returncode, 0, res.stdout)
            self.assertIn("FAIL resolve-linux-package", res.stdout, res.stdout)
            self.assertEqual(logs["dpkg"], [], f"Missing explicit deb must fail before calling dpkg-deb: {logs['dpkg']}")

    def test_wrong_architecture_deb_fixtures_must_fail(self) -> None:
        cases = (
            ("x64-deb-on-arm64", "aarch64", "linux-arm64", "HNMO-linux-x64.deb", "amd64", "linux-x64", EM_X86_64, "verify-linux-package-arch"),
            ("arm64-deb-on-x64", "x86_64", "linux-x64", "HNMO-linux-arm64.deb", "arm64", "linux-arm64", EM_AARCH64, "verify-linux-package-arch"),
            ("mislabelled-amd64-as-arm64", "aarch64", "linux-arm64", "HNMO-linux-arm64.deb", "amd64", "linux-arm64", EM_AARCH64, "verify-linux-package-arch"),
            ("mislabelled-all-as-arm64", "aarch64", "linux-arm64", "HNMO-linux-arm64.deb", "all", "linux-arm64", EM_AARCH64, "verify-linux-package-arch"),
            ("arm64-control-but-x64-payload", "aarch64", "linux-arm64", "HNMO-linux-arm64.deb", "arm64", "linux-x64", EM_X86_64, "verify-linux-package-contents"),
        )
        for label, machine, rid, deb_name, deb_arch, inner_rid, elf_machine, expected_stage in cases:
            with self.subTest(case=label):
                with tempfile.TemporaryDirectory(prefix=f"hnmo bad {label} ") as tmp:
                    root = Path(tmp)
                    bad_deb = build_deb_fixture(
                        root / deb_name,
                        deb_arch=deb_arch,
                        rid=inner_rid,
                        elf_machine=elf_machine,
                    )
                    res, logs, _ = self._run_smoke(root, machine, rid, ["--deb", str(bad_deb)])
                    self.assertNotEqual(res.returncode, 0, f"{label} unexpectedly passed:\n{res.stdout}")
                    self.assertIn(f"FAIL {expected_stage}", res.stdout, res.stdout)
                    self.assertEqual(logs["apt"], [], f"Wrong-arch deb must fail before apt-get install: {logs['apt']}")
                    self.assertNotIn("PASS launch-desktop-file", res.stdout, res.stdout)
                    self.assertNotIn("bundled database started", res.stdout, res.stdout)

    def test_missing_or_non_elf_binaries_fail_in_deb_and_folder_modes(self) -> None:
        missing_targets = (
            "HNMO/web/HNMO",
            "HNMO/server/HNMO.Startup",
            "HNMO/postgres/linux-arm64/bin/postgres",
        )
        for rel in missing_targets:
            with self.subTest(mode="deb", missing=rel):
                with tempfile.TemporaryDirectory(prefix="hnmo missing elf deb ") as tmp:
                    root = Path(tmp)
                    bad_deb = build_deb_fixture(
                        root / "HNMO-linux-arm64.deb",
                        deb_arch="arm64",
                        rid="linux-arm64",
                        elf_machine=EM_AARCH64,
                        omit_zip_entries=(rel,),
                    )
                    res, logs, _ = self._run_smoke(root, "aarch64", "linux-arm64", ["--deb", str(bad_deb)])
                    self.assertNotEqual(res.returncode, 0, res.stdout)
                    self.assertIn("FAIL verify-linux-package-contents", res.stdout, res.stdout)
                    self.assertEqual(logs["apt"], [])

        with tempfile.TemporaryDirectory(prefix="hnmo nonelf deb ") as tmp:
            root = Path(tmp)
            bad_deb = build_deb_fixture(
                root / "HNMO-linux-arm64.deb",
                deb_arch="arm64",
                rid="linux-arm64",
                elf_machine=EM_AARCH64,
                corrupt_zip_entries={"HNMO/web/HNMO": b"#!/bin/sh\necho not-elf\n"},
            )
            res, _, _ = self._run_smoke(root, "aarch64", "linux-arm64", ["--deb", str(bad_deb)])
            self.assertNotEqual(res.returncode, 0, res.stdout)
            self.assertIn("FAIL verify-linux-package-contents", res.stdout, res.stdout)

        for omit_rel in ("web/HNMO", "server/HNMO.Startup", "postgres/linux-arm64/bin/postgres"):
            with self.subTest(mode="folder", missing=omit_rel):
                with tempfile.TemporaryDirectory(prefix="hnmo missing elf folder ") as tmp:
                    root = Path(tmp)
                    folder = self._make_folder_fixture(root, "linux-arm64", EM_AARCH64, omit=(omit_rel,))
                    res, _, _ = self._run_smoke(root, "aarch64", "linux-arm64", ["--folder", str(folder)])
                    self.assertNotEqual(res.returncode, 0, res.stdout)
                    self.assertIn("FAIL verify-linux-folder-arch", res.stdout, res.stdout)
                    self.assertNotIn("PASS launch-folder", res.stdout, res.stdout)

    def _make_folder_fixture(
        self,
        root: Path,
        rid: str,
        elf_machine: int,
        omit: tuple[str, ...] = (),
        tool_bin: Path | None = None,
    ) -> Path:
        folder = root / "HNMO"
        (folder / "web").mkdir(parents=True, exist_ok=True)
        (folder / "server").mkdir(parents=True, exist_ok=True)
        (folder / "postgres" / rid / "bin").mkdir(parents=True, exist_ok=True)
        arch_label = "arm64" if "arm64" in rid else "x64"
        (folder / "version.json").write_text(
            json.dumps(
                {
                    "version": "1.0.7",
                    "buildMetadata": {
                        "packageTarget": rid,
                        "platform": "linux",
                        "architecture": arch_label,
                    },
                }
            ),
            encoding="utf-8",
        )
        elf = make_elf_stub(elf_machine)
        for rel in ("web/HNMO", "server/HNMO.Startup", f"postgres/{rid}/bin/postgres"):
            if rel not in omit:
                (folder / rel).write_bytes(elf)
        start_script = folder / "start-hnmo.sh"
        start_script.write_text(FAKE_LINUX_TOOLS.replace("tool=${0##*/}", "tool=start-hnmo.sh"), encoding="utf-8")
        start_script.chmod(0o755)
        return folder

    def test_folder_mode_valid_passes_and_wrong_arch_fails(self) -> None:
        for machine, rid, elf_machine in (("aarch64", "linux-arm64", EM_AARCH64), ("x86_64", "linux-x64", EM_X86_64)):
            with self.subTest(valid=rid):
                with tempfile.TemporaryDirectory(prefix="hnmo good folder ") as tmp:
                    root = Path(tmp)
                    env, _ = self._setup_env(root, machine, rid)
                    env["FIXTURE_TOOL_BIN"] = str(root / "bin" / "uname")
                    folder = self._make_folder_fixture(root, rid, elf_machine)
                    res = subprocess.run(
                        [BASH, str(SMOKE_SCRIPT), "--folder", str(folder)],
                        env=env,
                        stdout=subprocess.PIPE,
                        stderr=subprocess.STDOUT,
                        text=True,
                        timeout=120,
                    )
                    self.assertEqual(res.returncode, 0, res.stdout)
                    self.assertIn(f"started on {rid}", res.stdout)

        with tempfile.TemporaryDirectory(prefix="hnmo bad folder ") as tmp:
            root = Path(tmp)
            env, _ = self._setup_env(root, "aarch64", "linux-arm64")
            env["FIXTURE_TOOL_BIN"] = str(root / "bin" / "uname")
            folder = self._make_folder_fixture(root, "linux-x64", EM_X86_64)
            res = subprocess.run(
                [BASH, str(SMOKE_SCRIPT), "--folder", str(folder)],
                env=env,
                stdout=subprocess.PIPE,
                stderr=subprocess.STDOUT,
                text=True,
                timeout=120,
            )
            self.assertNotEqual(res.returncode, 0, f"Wrong-arch folder unexpectedly passed:\n{res.stdout}")
            self.assertIn("FAIL verify-linux-folder-arch", res.stdout, res.stdout)
            self.assertNotIn("PASS launch-folder", res.stdout, res.stdout)
            self.assertNotIn("bundled database started", res.stdout, res.stdout)


class WorkflowContractTests(unittest.TestCase):
    def test_workflow_yaml_and_exact_deb_smoke_contract(self) -> None:
        text = WORKFLOW_PATH.read_text(encoding="utf-8")
        if yaml is not None:
            parsed = yaml.safe_load(text)
            jobs = parsed["jobs"]
            container_job = jobs["linux-container-start"]
            matrix_entries = container_job["strategy"]["matrix"]["include"]
            arm64_deb = [e for e in matrix_entries if e.get("arch") == "arm64" and e.get("mode") == "deb"]
            self.assertEqual(len(arm64_deb), 1, matrix_entries)
            self.assertEqual(arm64_deb[0]["runner"], "ubuntu-22.04-arm")
            no_tzdata = [e for e in matrix_entries if e.get("expect_tzdata") == "false"]
            self.assertEqual(len(no_tzdata), 1, matrix_entries)
            self.assertEqual(no_tzdata[0]["image"], "ubuntu:22.04")
            self.assertEqual(no_tzdata[0]["mode"], "targz")

        # Extract linux-container-start and linux-start job sections directly.
        container_match = re.search(r"(?ms)^  linux-container-start:\n(.*?)(?=^  [\w-]+:\n|\Z)", text)
        self.assertIsNotNone(container_match, "Missing linux-container-start job")
        container_body = container_match.group(1)

        # Must never invoke smoke-unix-package.sh against bare /workspace (which defaults to HNMO-linux.deb).
        self.assertNotRegex(
            container_body,
            r"smoke-unix-package\.sh\s+/workspace(?:\s|['\"]|$)",
            "linux-container-start must pass the exact installed HNMO-linux-${TARGET_ARCH}.deb, not bare /workspace",
        )
        # Must pass --deb with the exact TARGET_ARCH deb file and check Architecture + tzdata metadata.
        self.assertIn("HNMO-linux-${TARGET_ARCH}.deb", container_body)
        self.assertIn("dpkg-deb -f", container_body)
        self.assertIn("dpkg-query -W -f='${Status}\\n' tzdata", container_body)
        self.assertIn("expect_tzdata: 'false'", container_body)
        self.assertIn("EXPECT_TZDATA", container_body)
        self.assertIn("apt-get install -y", container_body)
        self.assertRegex(container_body, r"smoke-unix-package\.sh\s+--deb\b")

        package_deb_text = (TOOLS_DIR / "package-deb.sh").read_text(encoding="utf-8")
        self.assertRegex(package_deb_text, r"(?m)^Depends:.*\btzdata\b", "package-deb.sh must depend on tzdata")

        linux_start_match = re.search(r"(?ms)^  linux-start:\n(.*?)(?=^  [\w-]+:\n|\Z)", text)
        self.assertIsNotNone(linux_start_match, "Missing linux-start job")
        linux_start_body = linux_start_match.group(1)
        self.assertNotIn(
            "HNMO-linux.deb",
            linux_start_body,
            "linux-start must pass HNMO-linux-arm64.deb / HNMO-linux-x64.deb directly instead of copying to HNMO-linux.deb",
        )
        self.assertRegex(linux_start_body, r"smoke-unix-package\.sh\s+--deb\b")

        pack_match = re.search(r"(?ms)^  pack-per-os-archives:\n(.*?)(?=^  [\w-]+:\n|\Z)", text)
        self.assertIsNotNone(pack_match, "Missing pack-per-os-archives job")
        self.assertIn("test_linux_container_smoke.py", pack_match.group(1))
        self.assertIn("test-smoke-unix-package.py", pack_match.group(1))

        smoke_text = SMOKE_SCRIPT.read_text(encoding="utf-8")
        self.assertNotIn("dpkg-deb -x", smoke_text)
        self.assertIn("apt-get install -y", smoke_text)
        self.assertIn("/usr/share/applications/hnmo.desktop", smoke_text)


if __name__ == "__main__":
    unittest.main()
