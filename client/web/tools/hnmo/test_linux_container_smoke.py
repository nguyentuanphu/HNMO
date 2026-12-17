#!/usr/bin/env python3
"""Tests for Linux .deb architecture enforcement and container smoke workflow contracts."""
from __future__ import annotations

import io
import json
import os
import re
import shutil
import stat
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


def make_hnmo_zip(rid: str, elf_machine: int, package_target: str | None = None) -> bytes:
    target = package_target or rid
    arch_label = "arm64" if "arm64" in target else "x64"
    buf = io.BytesIO()
    elf = make_elf_stub(elf_machine)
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
    with zipfile.ZipFile(buf, "w") as zf:
        zf.writestr("HNMO/version.json", version_json)
        zf.writestr("HNMO/start-hnmo.sh", b"#!/usr/bin/env bash\nexit 0\n")
        zf.writestr("HNMO/web/HNMO", elf)
        zf.writestr("HNMO/server/HNMO.Startup", elf)
        zf.writestr(f"HNMO/postgres/{rid}/bin/postgres", elf)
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
    hnmo_zip = make_hnmo_zip(rid=rid, elf_machine=elf_machine, package_target=package_target)
    data_tar = _tar_gz_bytes(
        {
            "./usr/share/applications/hnmo.desktop": (desktop_bytes, 0o644),
            "./usr/bin/hnmo": (b"#!/usr/bin/env bash\nexit 0\n", 0o755),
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
import io, os, sys, tarfile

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

cmd = sys.argv[1]
if cmd == "field":
    deb_path, field = sys.argv[2], sys.argv[3]
    members = read_ar(deb_path)
    ctrl_name = next(k for k in members if k.startswith("control.tar"))
    with tarfile.open(fileobj=io.BytesIO(members[ctrl_name]), mode="r:*") as tf:
        for m in tf.getmembers():
            if m.name.lstrip("./") == "control":
                text = tf.extractfile(m).read().decode("utf-8")
                for line in text.splitlines():
                    if line.startswith(f"{field}:"):
                        print(line.split(":", 1)[1].strip())
                        sys.exit(0)
    sys.exit(1)
elif cmd == "extract":
    deb_path, dest = sys.argv[2], sys.argv[3]
    members = read_ar(deb_path)
    data_name = next(k for k in members if k.startswith("data.tar"))
    os.makedirs(dest, exist_ok=True)
    with tarfile.open(fileobj=io.BytesIO(members[data_name]), mode="r:*") as tf:
        try:
            tf.extractall(dest, filter="tar")
        except TypeError:
            tf.extractall(dest)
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
      *)
        exit 2
        ;;
    esac
    ;;
  desktop-file-validate)
    test -f "$1"
    ;;
  sleep)
    ;;
  gio)
    [ "$1" = launch ]
    desktop="$2"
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
    cp "$0" "$bin/pg_ctl"
    cp "$0" "$bin/pg_dump"
    cp "$0" "$folder/stop-hnmo.sh"
    ;;
  ps)
    if [ "${3:-}" = -o ] && [ "${4:-}" = "command=" ]; then
      echo "$XDG_DATA_HOME/HNMO/postgres/$FIXTURE_RID/bin/postgres -D x"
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
    def _setup_env(self, root: Path, machine: str, rid: str) -> tuple[dict[str, str], Path]:
        fake_bin = root / "bin"
        fake_bin.mkdir(parents=True, exist_ok=True)
        deb_helper = root / "deb_helper.py"
        deb_helper.write_text(DEB_HELPER_PY, encoding="utf-8")
        dpkg_log = root / "dpkg-deb.log"
        dpkg_log.write_text("", encoding="utf-8")
        real_dpkg = shutil.which("dpkg-deb") or ""

        for tool in ("uname", "dpkg-deb", "desktop-file-validate", "gio", "ps", "curl", "sleep"):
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
                "FIXTURE_MACHINE": machine,
                "FIXTURE_RID": rid,
                "FIXTURE_PYTHON": sys.executable,
                "FIXTURE_DEB_HELPER": str(deb_helper),
                "FIXTURE_DPKG_LOG": str(dpkg_log),
                "REAL_DPKG_DEB": real_dpkg,
            }
        )
        return env, dpkg_log

    def _run_smoke(self, root: Path, machine: str, rid: str, args: list[str]) -> tuple[subprocess.CompletedProcess[str], list[str]]:
        env, dpkg_log = self._setup_env(root, machine, rid)
        res = subprocess.run(
            [BASH, str(SMOKE_SCRIPT), *args],
            env=env,
            stdout=subprocess.PIPE,
            stderr=subprocess.STDOUT,
            text=True,
            timeout=30,
        )
        calls = [line for line in dpkg_log.read_text(encoding="utf-8").splitlines() if line.strip()]
        return res, calls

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

            res, calls = self._run_smoke(root, "aarch64", "linux-arm64", [str(artifacts)])
            self.assertEqual(res.returncode, 0, res.stdout)
            self.assertIn("started on linux-arm64", res.stdout)
            self.assertTrue(calls, "Expected dpkg-deb to be invoked")
            self.assertTrue(
                any("HNMO-linux-arm64.deb" in c for c in calls),
                f"Expected HNMO-linux-arm64.deb to be opened, got: {calls}",
            )
            self.assertFalse(
                any("HNMO-linux.deb" in c or "HNMO-linux-x64.deb" in c for c in calls),
                f"ARM64 check must NEVER open x64 alias HNMO-linux.deb: {calls}",
            )

    def test_arm64_directory_mode_fails_without_arm64_deb_never_falls_back_to_alias(self) -> None:
        with tempfile.TemporaryDirectory(prefix="hnmo arm64 nofallback ") as tmp:
            root = Path(tmp)
            artifacts = root / "artifacts"
            artifacts.mkdir()
            x64_deb = build_deb_fixture(artifacts / "HNMO-linux-x64.deb", "amd64", "linux-x64", EM_X86_64)
            shutil.copy2(x64_deb, artifacts / "HNMO-linux.deb")

            res, calls = self._run_smoke(root, "aarch64", "linux-arm64", [str(artifacts)])
            self.assertNotEqual(res.returncode, 0, f"Expected failure without arm64 deb:\n{res.stdout}")
            self.assertIn("FAIL resolve-linux-package", res.stdout, res.stdout)
            self.assertFalse(
                any("HNMO-linux.deb" in c or "HNMO-linux-x64.deb" in c for c in calls),
                f"ARM64 must not fall back to HNMO-linux.deb: {calls}",
            )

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

                        res, calls = self._run_smoke(root, machine, rid, args)
                        self.assertEqual(res.returncode, 0, res.stdout)
                        self.assertIn(f"started on {rid}", res.stdout)
                        self.assertTrue(
                            any(c.startswith("-f ") and deb_name in c for c in calls),
                            f"Expected dpkg-deb -f Architecture check on {deb_name}, got: {calls}",
                        )
                        self.assertTrue(
                            any(c.startswith("-x ") and deb_name in c for c in calls),
                            f"Expected dpkg-deb -x on {deb_name}, got: {calls}",
                        )
                        self.assertFalse(
                            any("HNMO-linux.deb" in c for c in calls),
                            f"Explicit deb mode must never open HNMO-linux.deb alias: {calls}",
                        )

    def test_missing_explicit_deb_fails_without_fallback_to_alias(self) -> None:
        with tempfile.TemporaryDirectory(prefix="hnmo missing deb ") as tmp:
            root = Path(tmp)
            artifacts = root / "artifacts"
            artifacts.mkdir()
            x64_deb = build_deb_fixture(artifacts / "HNMO-linux-x64.deb", "amd64", "linux-x64", EM_X86_64)
            shutil.copy2(x64_deb, artifacts / "HNMO-linux.deb")
            missing_deb = artifacts / "HNMO-linux-arm64.deb"

            res, calls = self._run_smoke(root, "aarch64", "linux-arm64", ["--deb", str(missing_deb)])
            self.assertNotEqual(res.returncode, 0, res.stdout)
            self.assertIn("FAIL resolve-linux-package", res.stdout, res.stdout)
            self.assertEqual(calls, [], f"Missing explicit deb must fail before calling dpkg-deb: {calls}")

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
                    res, _ = self._run_smoke(root, machine, rid, ["--deb", str(bad_deb)])
                    self.assertNotEqual(res.returncode, 0, f"{label} unexpectedly passed:\n{res.stdout}")
                    self.assertIn(f"FAIL {expected_stage}", res.stdout, res.stdout)
                    self.assertNotIn("PASS launch-desktop-file", res.stdout, res.stdout)
                    self.assertNotIn("bundled database started", res.stdout, res.stdout)

    def test_folder_mode_rejects_wrong_architecture_fixture(self) -> None:
        with tempfile.TemporaryDirectory(prefix="hnmo bad folder ") as tmp:
            root = Path(tmp)
            folder = root / "HNMO"
            (folder / "web").mkdir(parents=True)
            (folder / "postgres" / "linux-x64" / "bin").mkdir(parents=True)
            (folder / "version.json").write_text(
                json.dumps(
                    {
                        "version": "1.0.7",
                        "buildMetadata": {
                            "packageTarget": "linux-x64",
                            "platform": "linux",
                            "architecture": "x64",
                        },
                    }
                ),
                encoding="utf-8",
            )
            (folder / "web" / "HNMO").write_bytes(make_elf_stub(EM_X86_64))
            start_script = folder / "start-hnmo.sh"
            start_script.write_text(FAKE_LINUX_TOOLS.replace("tool=${0##*/}", "tool=start-hnmo.sh"), encoding="utf-8")
            start_script.chmod(0o755)

            env, _ = self._setup_env(root, "aarch64", "linux-arm64")
            env["FIXTURE_TOOL_BIN"] = str(root / "bin" / "uname")
            res = subprocess.run(
                [BASH, str(SMOKE_SCRIPT), "--folder", str(folder)],
                env=env,
                stdout=subprocess.PIPE,
                stderr=subprocess.STDOUT,
                text=True,
                timeout=30,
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
        # Must pass --deb with the exact TARGET_ARCH deb file and check Architecture metadata.
        self.assertIn("HNMO-linux-${TARGET_ARCH}.deb", container_body)
        self.assertIn("dpkg-deb -f", container_body)
        self.assertRegex(container_body, r"smoke-unix-package\.sh\s+--deb\b")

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


if __name__ == "__main__":
    unittest.main()
