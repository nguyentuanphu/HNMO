#!/usr/bin/env python3
"""Repeatable #10b smoke harness for obfuscated + Ed25519-signed 3-realm HNMO builds.

Verifies end-to-end under isolated temporary ports and directories (auto-cleaned on exit):
  1. Isolated HNMO.Integrity and HNMO.Security.Core builds embedding disposable Ed25519 public keys (repo .pem & bin untouched).
  2. Obfuscar obfuscation of server assemblies (obfuscar.xml.in) + web bridge (obfuscar-bridge.xml.in).
  3. Signed package assembly & verification via write-update-manifest.py + package-signing.py (v1.0.6).
  4. Real MachineId probe + no-license 10-player cap on obfuscated S6.
  5. Simultaneous obfuscated + signed 3-realm boot (S6 + S9 + Arena) with valid signed v2 license (120 players).
  6. Tampered license signature & wrong-season ("classic"-only) license rejection on obfuscated S6.
  7. Tampered obfuscated binary (#10a: --Integrity:OnMismatch=refuse keeps S6 online capped at 10 + EN/VI warning)
     and tampered HNMO.integrity.sig (the same; refused with HNMO_REQUIRE_SIGNED=1).
  8. Live obfuscated HNMO.exe update check & policy sync:
       - Tampered manifest signature refused.
       - Valid signed v1.0.9 manifest + signed featurePolicy persisted to save/developer-hub.json.
       - Tampered downloaded update asset SHA-256 refused before backup.
       - Valid v1.0.9 download + real obfuscated runner (--apply-update) swaps 1.0.6 -> 1.0.9 & passes verify.
"""
from __future__ import annotations

import argparse
import base64
from contextlib import contextmanager
import datetime as _dt
import hashlib
import http.client
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import json
import os
from pathlib import Path
import platform
import re
import shutil
import socket
import subprocess
import sys
import tempfile
import threading
import time
import urllib.error
import urllib.parse
import urllib.request

REPO_ROOT = Path(__file__).resolve().parents[4]
TOOLS_DIR = REPO_ROOT / "client" / "web" / "tools"
HNMO_TOOLS_DIR = TOOLS_DIR / "hnmo"
SERVER_STARTUP_PROJ = REPO_ROOT / "server" / "src" / "Startup" / "HNMO.Startup.csproj"
WEB_BRIDGE_PROJ = REPO_ROOT / "client" / "web" / "bridge" / "HNMO.Web.csproj"
INTEGRITY_SRC_DIR = REPO_ROOT / "server" / "src" / "Integrity"
SECURITY_CORE_SRC_DIR = REPO_ROOT / "server" / "src" / "Security" / "HNMO.Security.Core"
PROJECT_ID_FILE = REPO_ROOT / "PROJECT_ID.txt"
FORBIDDEN_PORTS = {56530, 20530}


def log(msg: str) -> None:
    print(f"[smoke-obf {time.strftime('%H:%M:%S')}] {msg}", flush=True)


@contextmanager
def timed_phase(timings: list[tuple[str, float, str]], name: str):
    state = {"note": ""}
    started = time.monotonic()
    log(f"[phase:start] {name}")
    try:
        yield state
    finally:
        elapsed = time.monotonic() - started
        note = state.get("note", "").strip()
        timings.append((name, elapsed, note))
        suffix = f" ({note})" if note else ""
        log(f"[phase:done] {name} elapsed={elapsed:.2f}s{suffix}")


def run_cmd(cmd: list[str], *, cwd: Path | None = None, env: dict[str, str] | None = None,
            check: bool = True, capture: bool = False) -> subprocess.CompletedProcess[str]:
    merged_env = os.environ.copy()
    if env:
        merged_env.update(env)
    return subprocess.run(
        cmd,
        cwd=str(cwd) if cwd else None,
        env=merged_env,
        text=True,
        encoding="utf-8",
        errors="replace",
        capture_output=capture,
        check=check,
    )


def run_cmd_streaming(cmd: list[str], *, cwd: Path | None = None, env: dict[str, str] | None = None,
                      check: bool = True, prefix: str = "") -> str:
    merged_env = os.environ.copy()
    if env:
        merged_env.update(env)
    proc = subprocess.Popen(
        cmd,
        cwd=str(cwd) if cwd else None,
        env=merged_env,
        stdin=subprocess.DEVNULL,
        stdout=subprocess.PIPE,
        stderr=subprocess.STDOUT,
        text=True,
        encoding="utf-8",
        errors="replace",
        bufsize=1,
    )
    lines: list[str] = []
    assert proc.stdout is not None
    for raw in proc.stdout:
        line = raw.rstrip("\r\n")
        lines.append(line)
        print(f"{prefix}{line}" if prefix else line, flush=True)
    rc = proc.wait()
    output = "\n".join(lines)
    if check and rc != 0:
        raise subprocess.CalledProcessError(rc, cmd, output=output)
    return output


def detect_target() -> str:
    machine = platform.machine().lower()
    is_arm = machine in ("arm64", "aarch64")
    if os.name == "nt":
        return "win-arm64" if is_arm else "win-x64"
    if sys.platform == "darwin":
        return "osx-arm64" if is_arm else "osx-x64"
    return "linux-arm64" if is_arm else "linux-x64"


def gen_ed25519_keypair(openssl_bin: str, keys_dir: Path, name: str) -> tuple[Path, Path]:
    priv = keys_dir / f"{name}-priv.pem"
    pub = keys_dir / f"{name}-pub.pem"
    run_cmd([openssl_bin, "genpkey", "-algorithm", "ed25519", "-out", str(priv)], capture=True)
    run_cmd([openssl_bin, "pkey", "-in", str(priv), "-pubout", "-out", str(pub)], capture=True)
    return priv, pub


def sign_ed25519(openssl_bin: str, priv_pem: Path, data: bytes) -> bytes:
    with tempfile.NamedTemporaryFile(delete=False) as tf:
        tf.write(data)
        in_path = tf.name
    out_path = in_path + ".sig"
    try:
        run_cmd([openssl_bin, "pkeyutl", "-sign", "-inkey", str(priv_pem), "-rawin", "-in", in_path, "-out", out_path], capture=True)
        return Path(out_path).read_bytes()
    finally:
        for p in (in_path, out_path):
            try:
                os.unlink(p)
            except OSError:
                pass


def build_signed_v2_license(openssl_bin: str, priv_pem: Path, machine_id: str,
                            seasons: list[str], max_players: int = 120) -> bytes:
    expires = (_dt.datetime.now(_dt.timezone.utc).date() + _dt.timedelta(days=30)).strftime("%Y-%m-%d")
    payload_obj = {
        "maxPlayers": max_players,
        "expires": expires,
        "licensee": "Obfuscated Smoke Host",
        "machine": machine_id,
        "seasons": seasons,
        "folders": 1,
    }
    payload_bytes = json.dumps(payload_obj, separators=(",", ":")).encode("utf-8")
    sig_bytes = sign_ed25519(openssl_bin, priv_pem, payload_bytes)
    envelope = {
        "payload": base64.b64encode(payload_bytes).decode("ascii"),
        "signature": base64.b64encode(sig_bytes).decode("ascii"),
    }
    return json.dumps(envelope, indent=2).encode("utf-8")


def build_signed_feature_policy(openssl_bin: str, priv_pem: Path, machine_id: str,
                                revision: int, global_disable: list[str]) -> dict:
    now = _dt.datetime.now(_dt.timezone.utc)
    issued = now.strftime("%Y-%m-%dT%H:%M:%SZ")
    expires = (now + _dt.timedelta(days=7)).strftime("%Y-%m-%dT%H:%M:%SZ")
    claims = {
        "version": 1,
        "machine": machine_id,
        "enforceFeatureGates": False,
        "globalDisable": global_disable,
        "enabledFeatures": ["bots"],
        "disabledFeatures": [],
        "revision": revision,
        "issuedAt": issued,
        "expiresAt": expires,
    }
    payload_bytes = json.dumps(claims, separators=(",", ":")).encode("utf-8")
    signing_input = b"HNMO-FEATURE-POLICY-V1\n" + payload_bytes
    sig_bytes = sign_ed25519(openssl_bin, priv_pem, signing_input)
    return {
        **claims,
        "payload": base64.b64encode(payload_bytes).decode("ascii"),
        "signature": base64.b64encode(sig_bytes).decode("ascii"),
    }


def build_signed_host_link_state(openssl_bin: str, priv_pem: Path, machine_id: str,
                                 *, account_id: str = "smoke-host-1", revision: int = 1) -> dict:
    now = _dt.datetime.now(_dt.timezone.utc)
    issued = now.strftime("%Y-%m-%dT%H:%M:%SZ")
    expires = (now + _dt.timedelta(days=7)).strftime("%Y-%m-%dT%H:%M:%SZ")
    claims = {
        "v": 1,
        "iss": "hnmo-hub",
        "accountId": account_id,
        "maskedEmail": "s***@example.test",
        "authMethods": ["account"],
        "unlimitedSeasons": True,
        "machine": machine_id,
        "rev": revision,
        "issuedAtUtc": issued,
        "expiresAtUtc": expires,
        "purpose": "account",
        "authMethod": "account",
    }
    payload_bytes = json.dumps(claims, separators=(",", ":")).encode("utf-8")
    signing_input = b"HNMO-HOST-LINK-V1\n" + payload_bytes
    sig_bytes = sign_ed25519(openssl_bin, priv_pem, signing_input)
    link_state = {
        "Payload": base64.b64encode(payload_bytes).decode("ascii"),
        "Signature": base64.b64encode(sig_bytes).decode("ascii"),
        "AccountId": account_id,
        "MaskedEmail": claims["maskedEmail"],
        "AuthMethods": claims["authMethods"],
        "Machine": machine_id,
        "AuthMethod": claims["authMethod"],
        "Purpose": claims["purpose"],
        "Revision": revision,
        "IssuedAtUtc": issued,
        "ExpiresAtUtc": expires,
        "LinkedAtUtc": issued,
        "ClockHighWaterUtc": issued,
    }
    return {
        "HostAccountLink": link_state,
        "HostAccountLinkMinRevision": revision,
    }


def license_grants_cap(log_txt: str, cap: int) -> bool:
    """Return True only when an ``HNMO license:`` log line grants ``cap`` players (ignoring timestamps)."""
    return bool(re.search(rf"HNMO license:[^\r\n]*\b{cap}\b", log_txt))


def alloc_free_port(exclude: set[int]) -> int:
    for _ in range(50):
        with socket.socket(socket.AF_INET, socket.SOCK_STREAM) as s:
            s.bind(("127.0.0.1", 0))
            port = int(s.getsockname()[1])
        if port not in FORBIDDEN_PORTS and port not in exclude and port >= 10000:
            return port
    raise RuntimeError("Could not allocate isolated ephemeral port.")


def can_bind_tcp(port: int) -> bool:
    if port in FORBIDDEN_PORTS:
        return False
    try:
        with socket.socket(socket.AF_INET, socket.SOCK_STREAM) as s:
            s.bind(("127.0.0.1", port))
            return True
    except OSError:
        return False


def alloc_port_offset(forbidden: set[int]) -> int:
    for base in range(3100, 9200, 300):
        candidate_ports: list[int] = []
        for season_offset in (0, 100, 200):
            candidate_ports.extend([
                44405 + base + season_offset,
                44406 + base + season_offset,
                55901 + base + season_offset,
                55902 + base + season_offset,
                55980 + base + season_offset,
            ])
        if any(p in forbidden or p in FORBIDDEN_PORTS or p >= 65500 for p in candidate_ports):
            continue
        if all(can_bind_tcp(p) for p in candidate_ports):
            return base
    raise RuntimeError("Could not find a free port offset block for S6+S9+Arena.")


def copy_runtime_folder(src: Path, dst: Path) -> None:
    skip_dirs = {
        "logs", "save", "Data", "Data_S9", "ref",
        "win-x64", "win-arm64", "linux-x64", "linux-arm64", "osx-x64", "osx-arm64", "publish",
        "cs", "de", "es", "fr", "it", "ja", "ko", "pl", "pt", "pt-BR", "ru", "tr", "vi", "zh-CN", "zh-Hans", "zh-Hant",
    }
    dst.mkdir(parents=True, exist_ok=True)
    for root, dirs, files in os.walk(src):
        rel = Path(root).relative_to(src)
        if rel == Path("."):
            dirs[:] = [d for d in dirs if d not in skip_dirs]
        elif rel.parts[0] != "runtimes":
            dirs[:] = [d for d in dirs if d not in skip_dirs]
        target_dir = dst / rel
        target_dir.mkdir(parents=True, exist_ok=True)
        for name in files:
            low = name.lower()
            if low.endswith(".pdb") or low == "license.hnmo":
                continue
            if name.startswith("HNMO.") and low.endswith(".xml"):
                continue
            shutil.copy2(Path(root) / name, target_dir / name)


def write_version_source(proj_dir: Path, hnmo_version: str, packaged_build: bool) -> Path:
    packaged_flag = "true" if packaged_build else "false"
    version_g_cs = proj_dir / "HnmoVersion.g.cs"
    version_g_cs.write_text(
        f'[assembly: System.Reflection.AssemblyVersion("{hnmo_version}.0")]\n'
        f'[assembly: System.Reflection.AssemblyFileVersion("{hnmo_version}.0")]\n'
        f'[assembly: System.Reflection.AssemblyInformationalVersion("{hnmo_version}")]\n'
        f'[assembly: System.Reflection.AssemblyMetadata("HNMO.PackagedBuild", "{packaged_flag}")]\n',
        encoding="utf-8",
    )
    return version_g_cs


def build_isolated_security_core_dll(work_dir: Path, integrity_pub: Path, licence_pub: Path, hnmo_version: str,
                                     *, packaged_build: bool = False) -> Path:
    """The security library checks every licence a second time with keys of its own, so it needs the disposable keys too."""
    proj_dir = work_dir / "core-build"
    out_dir = work_dir / "core-out"
    proj_dir.mkdir(parents=True, exist_ok=True)
    out_dir.mkdir(parents=True, exist_ok=True)

    cs_files = sorted(
        p for p in SECURITY_CORE_SRC_DIR.rglob("*.cs")
        if "obj" not in p.parts and "bin" not in p.parts
    )
    if not cs_files:
        raise RuntimeError(f"No .cs files in {SECURITY_CORE_SRC_DIR}")

    # No native library belongs to this build: a native one always has the release keys.
    native_g_cs = proj_dir / "NativeRequirement.g.cs"
    native_g_cs.write_text(
        'namespace HNMO.Security.Core;\ninternal static class NativeRequirementList { internal const string Rids = ""; }\n',
        encoding="utf-8",
    )
    cs_files.extend([
        REPO_ROOT / "server" / "src" / "SharedAssemblyInfo.cs",
        REPO_ROOT / "server" / "src" / "SharedGlobalUsings.cs",
        write_version_source(proj_dir, hnmo_version, packaged_build),
        native_g_cs,
    ])

    compile_items = "\n    ".join(f'<Compile Include="{p}" />' for p in cs_files)
    csproj = f"""<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <AssemblyName>HNMO.Security.Core</AssemblyName>
    <RootNamespace>HNMO.Security.Core</RootNamespace>
    <AppendTargetFrameworkToOutputPath>false</AppendTargetFrameworkToOutputPath>
    <GenerateAssemblyInfo>false</GenerateAssemblyInfo>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <Deterministic>true</Deterministic>
    <RunAnalyzers>false</RunAnalyzers>
    <AllowUnsafeBlocks>true</AllowUnsafeBlocks>
    <EnableDefaultCompileItems>false</EnableDefaultCompileItems>
  </PropertyGroup>
  <ItemGroup>
    {compile_items}
  </ItemGroup>
  <ItemGroup>
    <EmbeddedResource Include="{integrity_pub}" LogicalName="HNMO.Security.Core.integrity-pub.pem" />
    <EmbeddedResource Include="{licence_pub}" LogicalName="HNMO.Security.Core.licence-pub.pem" />
    <EmbeddedResource Include="{HNMO_TOOLS_DIR / 'legacy-build-pub.pem'}" LogicalName="HNMO.Security.Core.legacy-build-pub.pem" />
  </ItemGroup>
</Project>
"""
    csproj_path = proj_dir / "HNMO.Security.Core.csproj"
    csproj_path.write_text(csproj, encoding="utf-8")
    res = run_cmd([
        "dotnet", "build", str(csproj_path), "-c", "Release",
        "-p:ci=true", "-nodeReuse:false", "-o", str(out_dir), "-v", "quiet",
    ], capture=True, check=False)
    if res.returncode != 0:
        raise RuntimeError(f"Isolated HNMO.Security.Core build failed:\n{res.stdout}\n{res.stderr}")
    dll_path = out_dir / "HNMO.Security.Core.dll"
    if not dll_path.is_file():
        raise RuntimeError("Isolated build did not produce HNMO.Security.Core.dll")
    return dll_path


def build_isolated_integrity_dll(work_dir: Path, ref_dir: Path,
                                 integrity_pub: Path, licence_pub: Path, hub_link_pub: Path, hnmo_version: str,
                                 *, packaged_build: bool = False) -> Path:
    proj_dir = work_dir / "int-build"
    out_dir = work_dir / "int-out"
    proj_dir.mkdir(parents=True, exist_ok=True)
    out_dir.mkdir(parents=True, exist_ok=True)

    cs_files = sorted(
        p for p in INTEGRITY_SRC_DIR.rglob("*.cs")
        if "obj" not in p.parts and "bin" not in p.parts
    )
    if not cs_files:
        raise RuntimeError(f"No .cs files in {INTEGRITY_SRC_DIR}")

    cs_files.extend([
        REPO_ROOT / "server" / "src" / "SharedAssemblyInfo.cs",
        REPO_ROOT / "server" / "src" / "SharedGlobalUsings.cs",
        write_version_source(proj_dir, hnmo_version, packaged_build),
    ])

    compile_items = "\n    ".join(f'<Compile Include="{p}" />' for p in cs_files)
    legacy_pub = HNMO_TOOLS_DIR / "legacy-build-pub.pem"
    csproj = f"""<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <AssemblyName>HNMO.Integrity</AssemblyName>
    <RootNamespace>HNMO.Integrity</RootNamespace>
    <AppendTargetFrameworkToOutputPath>false</AppendTargetFrameworkToOutputPath>
    <GenerateAssemblyInfo>false</GenerateAssemblyInfo>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <Deterministic>true</Deterministic>
    <RunAnalyzers>false</RunAnalyzers>
    <EnableDefaultCompileItems>false</EnableDefaultCompileItems>
  </PropertyGroup>
  <ItemGroup>
    {compile_items}
  </ItemGroup>
  <ItemGroup>
    <Reference Include="{ref_dir / 'HNMO.Interfaces.dll'}" />
    <Reference Include="{ref_dir / 'HNMO.Security.Core.dll'}" />
  </ItemGroup>
  <ItemGroup>
    <EmbeddedResource Include="{integrity_pub}" LogicalName="HNMO.Integrity.integrity-pub.pem" />
    <EmbeddedResource Include="{licence_pub}" LogicalName="HNMO.Integrity.licence-pub.pem" />
    <EmbeddedResource Include="{legacy_pub}" LogicalName="HNMO.Integrity.legacy-build-pub.pem" />
    <EmbeddedResource Include="{hub_link_pub}" LogicalName="HNMO.Integrity.hub-link-pub.pem" />
    <EmbeddedResource Include="{HNMO_TOOLS_DIR / 'admin-auth-pub.pem'}" LogicalName="HNMO.Integrity.admin-auth-pub.pem" />
  </ItemGroup>
</Project>
"""
    csproj_path = proj_dir / "HNMO.Integrity.csproj"
    csproj_path.write_text(csproj, encoding="utf-8")
    res = run_cmd([
        "dotnet", "build", str(csproj_path), "-c", "Release",
        "-p:ci=true", "-nodeReuse:false", "-o", str(out_dir), "-v", "quiet",
    ], capture=True, check=False)
    if res.returncode != 0:
        raise RuntimeError(f"Isolated HNMO.Integrity build failed:\n{res.stdout}\n{res.stderr}")
    dll_path = out_dir / "HNMO.Integrity.dll"
    if not dll_path.is_file():
        raise RuntimeError("Isolated build did not produce HNMO.Integrity.dll")
    return dll_path


def http_json(url: str, *, method: str = "GET", headers: dict[str, str] | None = None,
              body: bytes | None = None, timeout: float = 5.0) -> tuple[int, dict | None, str]:
    req = urllib.request.Request(url, data=body, method=method, headers=headers or {})
    try:
        with urllib.request.urlopen(req, timeout=timeout) as resp:
            text = resp.read().decode("utf-8", "replace")
            try:
                return resp.status, json.loads(text) if text.strip() else None, text
            except json.JSONDecodeError:
                return resp.status, None, text
    except urllib.error.HTTPError as e:
        text = e.read().decode("utf-8", "replace") if e.fp else ""
        try:
            return e.code, json.loads(text) if text.strip() else None, text
        except json.JSONDecodeError:
            return e.code, None, text


def http_status(url: str, timeout: float = 5.0, retries: int = 10) -> int | None:
    parsed = urllib.parse.urlparse(url)
    host = parsed.hostname or "127.0.0.1"
    port = parsed.port or 80
    path = parsed.path or "/"
    if parsed.query:
        path = f"{path}?{parsed.query}"
    for _ in range(retries):
        conn = None
        try:
            conn = http.client.HTTPConnection(host, port, timeout=timeout)
            conn.request("GET", path, headers={"Connection": "close"})
            resp = conn.getresponse()
            resp.read()
            return resp.status
        except OSError:
            time.sleep(0.2)
        finally:
            if conn is not None:
                try:
                    conn.close()
                except OSError:
                    pass
    return None


def wait_for_tcp(port: int, deadline: float) -> bool:
    while time.monotonic() < deadline:
        try:
            with socket.create_connection(("127.0.0.1", port), timeout=1.0):
                return True
        except OSError:
            time.sleep(0.25)
    return False


class ProcessTracker:
    def __init__(self, temp_root: Path) -> None:
        self.temp_root = temp_root
        self.procs: list[subprocess.Popen[str]] = []
        self.log_handles: list = []

    def spawn(self, cmd: list[str], *, cwd: Path, env: dict[str, str] | None, log_path: Path) -> subprocess.Popen[str]:
        log_path.parent.mkdir(parents=True, exist_ok=True)
        fh = open(log_path, "w", encoding="utf-8", errors="replace")
        self.log_handles.append(fh)
        merged_env = os.environ.copy()
        if env:
            merged_env.update(env)
        p = subprocess.Popen(
            cmd,
            cwd=str(cwd),
            env=merged_env,
            stdin=subprocess.DEVNULL,
            stdout=fh,
            stderr=subprocess.STDOUT,
            text=True,
        )
        self.procs.append(p)
        return p

    def stop(self, proc: subprocess.Popen[str]) -> None:
        if proc.poll() is not None:
            return
        try:
            proc.terminate()
            proc.wait(timeout=8)
        except Exception:
            try:
                proc.kill()
                proc.wait(timeout=5)
            except Exception:
                pass

    def kill_pid(self, pid: int) -> None:
        if pid <= 0 or pid == os.getpid():
            return
        if os.name == "nt":
            subprocess.run(["taskkill", "/F", "/PID", str(pid), "/T"], capture_output=True, check=False)
        else:
            try:
                os.kill(pid, 9)
            except OSError:
                pass

    def cleanup_all(self) -> None:
        for p in list(self.procs):
            self.stop(p)
        relaunch_pids = self.temp_root / "HNMO" / "save" / "relaunch.pids"
        if relaunch_pids.is_file():
            for line in relaunch_pids.read_text(encoding="utf-8", errors="replace").splitlines():
                line = line.strip()
                if line.isdigit():
                    self.kill_pid(int(line))
        for fh in self.log_handles:
            try:
                fh.close()
            except OSError:
                pass


class MockHubState:
    def __init__(self, pkg_109_dir: Path, manifest_109_bytes: bytes, manifest_109_sig_bytes: bytes,
                 files_109: list[dict], feature_policy: dict, build_metadata: dict, next_version: str) -> None:
        self.pkg_109_dir = pkg_109_dir
        self.manifest_109_bytes = manifest_109_bytes
        self.manifest_109_sig_bytes = manifest_109_sig_bytes
        self.files_109 = files_109
        self.feature_policy = feature_policy
        self.build_metadata = build_metadata
        self.next_version = next_version
        self.tamper_manifest_sig = False
        self.tamper_asset_path: str | None = None
        self.update_checks = 0
        self.downloads = 0


def start_mock_hub(port: int, state: MockHubState) -> tuple[ThreadingHTTPServer, threading.Thread]:
    class Handler(BaseHTTPRequestHandler):
        protocol_version = "HTTP/1.1"

        def log_message(self, format, *args):
            return

        def _send_json(self, code: int, obj: dict) -> None:
            raw = json.dumps(obj).encode("utf-8")
            self.send_response(code)
            self.send_header("Content-Type", "application/json")
            self.send_header("Content-Length", str(len(raw)))
            self.end_headers()
            self.wfile.write(raw)

        def do_POST(self):
            length = int(self.headers.get("Content-Length") or "0")
            if length > 0:
                self.rfile.read(length)
            if self.path == "/api/update-check":
                state.update_checks += 1
                sig_bytes = bytearray(state.manifest_109_sig_bytes)
                if state.tamper_manifest_sig:
                    sig_obj = json.loads(bytes(sig_bytes).decode("utf-8"))
                    s = sig_obj["signature"]
                    sig_obj["signature"] = ("A" if s[0] != "A" else "B") + s[1:]
                    sig_bytes = bytearray(json.dumps(sig_obj).encode("utf-8"))
                resp_obj = {
                    "manifestVersion": state.next_version,
                    "downloadBase": f"http://127.0.0.1:{port}/api/update-file",
                    "token": "smoke-update-token",
                    "files": state.files_109,
                    "buildMetadata": state.build_metadata,
                    "signedManifest": base64.b64encode(state.manifest_109_bytes).decode("ascii"),
                    "manifestSignature": base64.b64encode(bytes(sig_bytes)).decode("ascii"),
                }
                if not state.tamper_manifest_sig:
                    resp_obj["featurePolicy"] = state.feature_policy
                self._send_json(200, resp_obj)
                return
            self._send_json(200, {"ok": True, "featurePolicy": state.feature_policy})

        def do_GET(self):
            parsed = urllib.parse.urlparse(self.path)
            if parsed.path != "/api/update-file":
                self.send_response(404)
                self.send_header("Content-Length", "0")
                self.end_headers()
                return
            qs = urllib.parse.parse_qs(parsed.query)
            rel = (qs.get("path") or [""])[0].replace("\\", "/")
            if not rel or rel.startswith("/") or ".." in rel.split("/"):
                self.send_response(400)
                self.send_header("Content-Length", "0")
                self.end_headers()
                return
            target = state.pkg_109_dir / rel
            if not target.is_file():
                self.send_response(404)
                self.send_header("Content-Length", "0")
                self.end_headers()
                return
            data = bytearray(target.read_bytes())
            if state.tamper_asset_path and rel == state.tamper_asset_path:
                data[0] ^= 0xFF
            state.downloads += 1
            self.send_response(200)
            self.send_header("Content-Type", "application/octet-stream")
            self.send_header("Content-Length", str(len(data)))
            self.end_headers()
            self.wfile.write(bytes(data))

    class QuietServer(ThreadingHTTPServer):
        def handle_error(self, request, client_address):
            return

    srv = QuietServer(("127.0.0.1", port), Handler)
    t = threading.Thread(target=srv.serve_forever, daemon=True)
    t.start()
    return srv, t


def wait_log_match(log_path: Path, pattern: str, proc: subprocess.Popen[str] | None, timeout_s: float) -> str:
    deadline = time.monotonic() + timeout_s
    rx = re.compile(pattern, re.IGNORECASE)
    last_text = ""
    while time.monotonic() < deadline:
        if log_path.is_file():
            last_text = log_path.read_text(encoding="utf-8", errors="replace")
            if rx.search(last_text):
                return last_text
        if proc is not None and proc.poll() is not None:
            if log_path.is_file():
                last_text = log_path.read_text(encoding="utf-8", errors="replace")
            if rx.search(last_text):
                return last_text
            raise AssertionError(f"Process exited early (rc={proc.returncode}) before matching /{pattern}/.\nLog tail:\n{last_text[-2000:]}")
        time.sleep(0.2)
    raise AssertionError(f"Timed out after {timeout_s}s waiting for /{pattern}/ in {log_path}.\nLog tail:\n{last_text[-2000:]}")


def server_command(server_dir: Path) -> list[str]:
    if os.name == "nt":
        exe = server_dir / "HNMO.Startup.exe"
        if exe.is_file():
            return [str(exe)]
    else:
        native_bin = server_dir / "HNMO.Startup"
        if native_bin.is_file():
            return [str(native_bin)]
    return ["dotnet", str(server_dir / "HNMO.Startup.dll")]


def web_command(web_dir: Path) -> list[str]:
    if os.name == "nt":
        exe = web_dir / "HNMO.exe"
        if exe.is_file():
            return [str(exe)]
    else:
        native_bin = web_dir / "HNMO"
        if native_bin.is_file():
            return [str(native_bin)]
    return ["dotnet", str(web_dir / "HNMO.dll")]


def newest_mtime(dirs: list[Path], exts: tuple[str, ...] = (".cs", ".csproj")) -> float:
    newest = 0.0
    for root_dir in dirs:
        if not root_dir.is_dir():
            continue
        for p in root_dir.rglob("*"):
            if p.suffix in exts and "obj" not in p.parts and "bin" not in p.parts:
                try:
                    t = p.stat().st_mtime
                    if t > newest:
                        newest = t
                except OSError:
                    pass
    return newest


def ensure_prebuilt_binaries(rebuild: bool) -> tuple[Path, Path, str]:
    server_bin = REPO_ROOT / "server" / "src" / "Startup" / "bin" / "Release"
    web_bin = REPO_ROOT / "client" / "web" / "bridge" / "bin" / "Release" / "net10.0"
    server_dll = server_bin / "HNMO.Startup.dll"
    web_dll = web_bin / "HNMO.dll"

    server_src_mtime = newest_mtime([REPO_ROOT / "server" / "src"])
    web_src_mtime = newest_mtime([
        REPO_ROOT / "client" / "web" / "bridge",
        REPO_ROOT / "server" / "src" / "Interfaces",
        REPO_ROOT / "server" / "src" / "Network",
        REPO_ROOT / "server" / "src" / "Integrity",
        REPO_ROOT / "server" / "src" / "Security",
    ])
    server_exe_ok = server_dll.is_file() and server_dll.stat().st_mtime >= server_src_mtime and (
        os.name != "nt" or (server_bin / "HNMO.Startup.exe").is_file()
    )
    web_exe_ok = web_dll.is_file() and web_dll.stat().st_mtime >= web_src_mtime and (
        os.name != "nt" or (web_bin / "HNMO.exe").is_file()
    )
    built_parts: list[str] = []
    if rebuild or not server_exe_ok:
        log("Building HNMO.Startup (Release, Analyzers off)...")
        cmd = ["dotnet", "build", str(SERVER_STARTUP_PROJ), "-c", "Release"]
        if (SERVER_STARTUP_PROJ.parent / "obj" / "project.assets.json").is_file():
            cmd.append("--no-restore")
        cmd.extend(["-p:ci=true", "-p:RunAnalyzers=false", "-nodeReuse:false", "-v", "minimal"])
        run_cmd_streaming(cmd, prefix="  [msbuild] ")
        built_parts.append("server=built")
    else:
        built_parts.append("server=prebuilt")

    if rebuild or not web_exe_ok:
        log("Building HNMO.Web (Release, Analyzers off)...")
        cmd = ["dotnet", "build", str(WEB_BRIDGE_PROJ), "-c", "Release"]
        if (WEB_BRIDGE_PROJ.parent / "obj" / "project.assets.json").is_file():
            cmd.append("--no-restore")
        cmd.extend(["-p:ci=true", "-p:RunAnalyzers=false", "-nodeReuse:false", "-v", "minimal"])
        run_cmd_streaming(cmd, prefix="  [msbuild] ")
        built_parts.append("web=built")
    else:
        built_parts.append("web=prebuilt")

    return server_bin, web_bin, ", ".join(built_parts)


def build_package_metadata(target: str) -> dict:
    if target == "portable":
        plat, arch = "portable", "multi"
    elif target == "macos":
        plat, arch = "macos", "multi"
    else:
        sys_part, _, arch_part = target.partition("-")
        plat = {"win": "windows", "linux": "linux", "osx": "macos"}.get(sys_part, sys_part)
        arch = arch_part or "unknown"

    head = None
    try:
        res = run_cmd(["git", "-C", str(REPO_ROOT), "rev-parse", "HEAD"], capture=True, check=False)
        cand = res.stdout.strip().lower()
        if res.returncode == 0 and re.fullmatch(r"[0-9a-f]{40}", cand):
            head = cand
    except OSError:
        head = None

    short_sha = head[:12] if head else None
    dirty = True if head else None
    rev_state = "dirty" if head else "unverified"
    now = _dt.datetime.now(_dt.timezone.utc)
    rand_hex = hashlib.sha256(os.urandom(16)).hexdigest()[:8]
    build_id = f"{now.strftime('%Y%m%dT%H%M%SZ')}-{short_sha or 'nogit'}-{rand_hex}"
    return {
        "schemaVersion": 1,
        "buildId": build_id,
        "commitSha": head,
        "shortSha": short_sha,
        "builtAtUtc": now.strftime("%Y-%m-%dT%H:%M:%SZ"),
        "dirty": dirty,
        "revisionState": rev_state,
        "source": "local",
        "packageTarget": target,
        "platform": plat,
        "architecture": arch,
        "ciRunId": None,
        "ciRunAttempt": None,
    }


def sign_and_verify_folder(pkg_dir: Path, target: str, version: str, stamp: str,
                           priv_pem: Path, pub_pem: Path, metadata_path: Path,
                           *, extra_verify: bool = False) -> None:
    run_cmd([
        sys.executable, str(TOOLS_DIR / "write-update-manifest.py"),
        str(pkg_dir), version, stamp, "--build-metadata", str(metadata_path), "--version-only",
    ], capture=True)
    # Note: package-signing.py sign internally runs verify_folder() before returning.
    run_cmd(
        [sys.executable, str(TOOLS_DIR / "package-signing.py"), "sign",
         "--folder", str(pkg_dir), "--target", target, "--trusted-public-key", str(pub_pem)],
        env={"HNMO_SIGNING_KEY_FILE": str(priv_pem)},
        capture=True,
    )
    if extra_verify:
        run_cmd(
            [sys.executable, str(TOOLS_DIR / "package-signing.py"), "verify",
             "--folder", str(pkg_dir), "--target", target, "--public-key", str(pub_pem)],
            capture=True,
        )


def find_tool(names: list[str], extra_paths: list[Path]) -> str:
    for name in names:
        hit = shutil.which(name)
        if hit:
            return hit
    for cand in extra_paths:
        if cand.is_file():
            return str(cand)
    return ""


STATIC_OBF_SERVER_MODULES = (
    "HNMO.Persistence.dll",
    "HNMO.Network.dll",
    "HNMO.Startup.dll",
    "HNMO.GameLogic.dll",
    "HNMO.GameServer.dll",
    "HNMO.Web.AdminPanel.dll",
)


def server_cache_key(server_dir: Path) -> str:
    h = hashlib.sha256()
    for p in (HNMO_TOOLS_DIR / "obfuscar.xml.in", *(server_dir / m for m in STATIC_OBF_SERVER_MODULES)):
        h.update(p.name.encode("utf-8"))
        h.update(p.read_bytes())
    return h.hexdigest()[:24]


def web_cache_key(web_dir: Path) -> str:
    h = hashlib.sha256()
    for p in (HNMO_TOOLS_DIR / "obfuscar-bridge.xml.in", web_dir / "HNMO.dll"):
        h.update(p.name.encode("utf-8"))
        h.update(p.read_bytes())
    return h.hexdigest()[:24]


def obfuscate_assemblies(tmp_root: Path, server_dir: Path, web_dir: Path, node_bin: str,
                         no_cache: bool, timings: list[tuple[str, float, str]]) -> None:
    cache_env = os.environ.get("HNMO_OBF_SMOKE_CACHE_DIR", "").strip()
    cache_base = Path(cache_env) if cache_env else (Path(tempfile.gettempdir()) / "hnmo-obf-smoke-cache")
    srv_cache = cache_base / f"srv-{server_cache_key(server_dir)}"
    web_cache = cache_base / f"web-{web_cache_key(web_dir)}"

    tool_dir_env = os.environ.get("HNMO_OBFUSCAR_TOOL_DIR", "").strip()
    shared_tool_dir = tool_dir_env or str((tmp_root / "obfuscar-tool") if no_cache else (cache_base / "obfuscar-tool"))
    obf_env = {"HNMO_OBFUSCAR_TOOL_DIR": shared_tool_dir}

    srv_cached = not no_cache and all((srv_cache / m).is_file() for m in STATIC_OBF_SERVER_MODULES)
    with timed_phase(timings, "obfuscate-server") as ph:
        ph["note"] = "cached" if srv_cached else "cold"
        if srv_cached:
            log(f"Reusing cached obfuscated server DLLs ({srv_cache.name}); live-obfuscating the DLLs with fresh keys...")
            for m in STATIC_OBF_SERVER_MODULES:
                shutil.copy2(srv_cache / m, server_dir / m)
            int_tpl = tmp_root / "obfuscar-integrity.xml.in"
            int_tpl.write_text(
                "<?xml version='1.0'?>\n<Obfuscator>\n"
                '  <Var name="InPath" value="__IN_PATH__" />\n'
                '  <Var name="OutPath" value="__OUT_PATH__" />\n'
                '  <Var name="KeepPublicApi" value="true" />\n'
                '  <Var name="HidePrivateApi" value="true" />\n'
                '  <Var name="RenameProperties" value="true" />\n'
                '  <Var name="RenameEvents" value="true" />\n'
                '  <Var name="RenameFields" value="true" />\n'
                '  <Var name="HideStrings" value="true" />\n'
                '  <Var name="UseUnicodeNames" value="false" />\n'
                '  <Var name="ReuseNames" value="true" />\n'
                '  <Var name="OptimizeMethods" value="false" />\n'
                '  <Var name="XmlMapping" value="false" />\n'
                '  <Var name="SuppressIldasm" value="true" />\n'
                "__SEARCH_PATHS__\n"
                '  <Module file="$(InPath)/HNMO.Integrity.dll">\n'
                '    <SkipType name="*AnonymousType*" skipMethods="true" skipProperties="true" skipFields="true" />\n'
                "  </Module>\n"
                '  <Module file="$(InPath)/HNMO.Security.Core.dll">\n'
                '    <SkipType name="*AnonymousType*" skipMethods="true" skipProperties="true" skipFields="true" />\n'
                '    <SkipType name="*NativeMethods*" skipMethods="true" skipProperties="true" skipFields="true" />\n'
                "  </Module>\n</Obfuscator>\n",
                encoding="utf-8",
            )
            obf_int_out = run_cmd_streaming(
                [node_bin, str(HNMO_TOOLS_DIR / "run-obfuscar.mjs"), "--config", str(int_tpl), "--in-dir", str(server_dir)],
                env=obf_env,
                prefix="  [obfuscar-int] ",
            )
            assert "Obfuscated HNMO.Integrity.dll" in obf_int_out and "Obfuscated HNMO.Security.Core.dll" in obf_int_out, obf_int_out
        else:
            log("Running full Obfuscar on 8 server assemblies (cold server cache)...")
            obf_srv_out = run_cmd_streaming(
                [node_bin, str(HNMO_TOOLS_DIR / "run-obfuscar.mjs"), "--config", str(HNMO_TOOLS_DIR / "obfuscar.xml.in"), "--in-dir", str(server_dir)],
                env=obf_env,
                prefix="  [obfuscar-srv] ",
            )
            assert "Obfuscated HNMO.GameLogic.dll" in obf_srv_out and "Obfuscated HNMO.Startup.dll" in obf_srv_out, obf_srv_out
            if not no_cache:
                srv_cache.mkdir(parents=True, exist_ok=True)
                for m in STATIC_OBF_SERVER_MODULES:
                    shutil.copy2(server_dir / m, srv_cache / m)

    web_cached = not no_cache and (web_cache / "HNMO.dll").is_file()
    with timed_phase(timings, "obfuscate-web") as ph:
        ph["note"] = "cached" if web_cached else "cold"
        if web_cached:
            log(f"Reusing cached obfuscated HNMO.dll ({web_cache.name})...")
            shutil.copy2(web_cache / "HNMO.dll", web_dir / "HNMO.dll")
        else:
            log("Running Obfuscar on web bridge (HNMO.dll)...")
            obf_web_out = run_cmd_streaming(
                [node_bin, str(HNMO_TOOLS_DIR / "run-obfuscar.mjs"), "--config", str(HNMO_TOOLS_DIR / "obfuscar-bridge.xml.in"), "--in-dir", str(web_dir)],
                env=obf_env,
                prefix="  [obfuscar-web] ",
            )
            assert "Obfuscated HNMO.dll" in obf_web_out, obf_web_out
            if not no_cache:
                web_cache.mkdir(parents=True, exist_ok=True)
                shutil.copy2(web_dir / "HNMO.dll", web_cache / "HNMO.dll")

        shutil.copy2(server_dir / "HNMO.Integrity.dll", web_dir / "HNMO.Integrity.dll")
        shutil.copy2(server_dir / "HNMO.Security.Core.dll", web_dir / "HNMO.Security.Core.dll")


def run_smoke(args: argparse.Namespace) -> None:
    t_start = time.monotonic()
    timings: list[tuple[str, float, str]] = []
    target = detect_target()
    openssl_bin = find_tool(
        ["openssl"],
        [
            Path(r"C:\Program Files\Git\usr\bin\openssl.exe"),
            Path(r"C:\Program Files\Git\mingw64\bin\openssl.exe"),
        ],
    )
    node_bin = find_tool(
        ["node"],
        [Path(r"C:\Program Files\nodejs\node.exe")],
    )
    if not openssl_bin or not node_bin:
        raise RuntimeError(f"Required tools missing: openssl={openssl_bin!r}, node={node_bin!r}")

    # Ensure child scripts (e.g. package-signing.py, run-obfuscar.mjs) can resolve openssl/node on PATH.
    extra_dirs = [str(Path(openssl_bin).parent), str(Path(node_bin).parent)]
    os.environ["PATH"] = os.pathsep.join(extra_dirs + [os.environ.get("PATH", "")])

    with timed_phase(timings, "build") as ph:
        server_src_bin, web_src_bin, build_note = ensure_prebuilt_binaries(args.rebuild)
        ph["note"] = build_note

    project_id = PROJECT_ID_FILE.read_text(encoding="utf-8").strip()
    stamp = f"HNMO-{project_id}-20261114"

    tmp_obj = tempfile.TemporaryDirectory(prefix="hnmo-sec-obf-")
    tmp_root = Path(tmp_obj.name)
    tracker = ProcessTracker(tmp_root)
    hub_server: ThreadingHTTPServer | None = None

    try:
        log(f"Workspace: {tmp_root} (target={target})")
        pkg_dir = tmp_root / "HNMO"
        server_dir = pkg_dir / "server"
        web_dir = pkg_dir / "web"
        save_dir = pkg_dir / "save"
        save_dir.mkdir(parents=True, exist_ok=True)
        (pkg_dir / "Data").mkdir(parents=True, exist_ok=True)
        (pkg_dir / "Data" / "packs" / "s9").mkdir(parents=True, exist_ok=True)

        with timed_phase(timings, "integrity-build"):
            keys_dir = tmp_root / "keys"
            keys_dir.mkdir(parents=True, exist_ok=True)
            int_priv, int_pub = gen_ed25519_keypair(openssl_bin, keys_dir, "integrity")
            lic_priv, lic_pub = gen_ed25519_keypair(openssl_bin, keys_dir, "licence")
            hub_priv, hub_pub = gen_ed25519_keypair(openssl_bin, keys_dir, "hub-link")

            copy_runtime_folder(server_src_bin, server_dir)
            copy_runtime_folder(web_src_bin, web_dir)

            hnmo_version = (REPO_ROOT / "VERSION").read_text(encoding="utf-8").strip() or "1.0.6"
            packaged_mode = os.environ.get("HNMO_SMOKE_PACKAGED", "1").strip() != "0"
            custom_core = build_isolated_security_core_dll(tmp_root, int_pub, lic_pub, hnmo_version, packaged_build=packaged_mode)
            shutil.copy2(custom_core, server_dir / "HNMO.Security.Core.dll")
            shutil.copy2(custom_core, web_dir / "HNMO.Security.Core.dll")
            # Build isolated HNMO.Integrity.dll embedding disposable keys without touching repo outputs.
            custom_integrity = build_isolated_integrity_dll(
                tmp_root, server_dir, int_pub, lic_pub, hub_pub, hnmo_version, packaged_build=packaged_mode,
            )
            shutil.copy2(custom_integrity, server_dir / "HNMO.Integrity.dll")
            shutil.copy2(custom_integrity, web_dir / "HNMO.Integrity.dll")
            log("Isolated HNMO.Security.Core.dll and HNMO.Integrity.dll compiled.")

        # Obfuscate server assemblies and web bridge (reuses input-hashed cache unless --no-cache).
        obfuscate_assemblies(tmp_root, server_dir, web_dir, node_bin, args.no_cache, timings)
        log("Obfuscated binaries ready.")

        # Minimal web assets + launcher entrypoint required by package-signing.py & UpdateApplier.
        with timed_phase(timings, "sign-v106") as ph:
            ph["note"] = f"v{hnmo_version}"
            wwwroot = web_dir / "wwwroot"
            (wwwroot / "js").mkdir(parents=True, exist_ok=True)
            (wwwroot / "index.html").write_text("<!doctype html><html><body>HNMO Smoke</body></html>\n", encoding="utf-8")
            (wwwroot / "website-themes.css").write_text(
                "body[data-website-theme='ember'] { --site-accent: #ffb17a; }\n#hnmo-dev-credit { display: flex !important; }\n",
                encoding="utf-8",
            )
            (wwwroot / "website-shell.css").write_text("#hnmo-dev-credit { display: flex !important; }\n", encoding="utf-8")
            (wwwroot / "js" / "main.js").write_text('console.log("hnmo-smoke-1.0.6");\n', encoding="utf-8")

            if os.name == "nt":
                launcher_dir = pkg_dir / "launcher"
                launcher_dir.mkdir(parents=True, exist_ok=True)
                (launcher_dir / "start-hidden.vbs").write_text(
                    'Set fso = CreateObject("Scripting.FileSystemObject")\r\n'
                    'root = fso.GetParentFolderName(fso.GetParentFolderName(WScript.ScriptFullName))\r\n'
                    'cmd = fso.BuildPath(fso.BuildPath(root, "save"), "relaunch.cmd")\r\n'
                    'CreateObject("WScript.Shell").Run "cmd.exe /d /c """ & cmd & """", 0, False\r\n',
                    encoding="utf-8",
                )
            else:
                start_sh = pkg_dir / "start-hnmo.sh"
                start_sh.write_text('#!/usr/bin/env bash\nDIR="$(cd "$(dirname "$0")" && pwd)"\nexec "$DIR/save/relaunch.sh"\n', encoding="utf-8")
                os.chmod(start_sh, 0o755)

            package_target = "portable"
            build_meta = build_package_metadata(package_target)
            meta_path = tmp_root / "build-meta.json"
            meta_path.write_text(json.dumps(build_meta), encoding="utf-8")

            sign_and_verify_folder(pkg_dir, package_target, hnmo_version, stamp, int_priv, int_pub, meta_path)
            log(f"Package {hnmo_version} signed and verified (Ed25519).")

        # Build signed next-version artifacts in-place (avoid copying 150 DLLs), then restore base version.
        parts = hnmo_version.split(".")
        next_version = f"{parts[0]}.{parts[1]}.{int(parts[2]) + 3}" if len(parts) == 3 and parts[2].isdigit() else "1.0.9"
        main_js_rel = Path("web") / "wwwroot" / "js" / "main.js"
        with timed_phase(timings, "sign-v109") as ph:
            ph["note"] = f"v{next_version}"
            saved_files: dict[str, bytes] = {}
            for rel_str in ("version.json", "manifest.json", "manifest.json.sig",
                            "server/HNMO.integrity.json", "server/HNMO.integrity.sig",
                            "web/wwwroot/js/main.js"):
                saved_files[rel_str] = (pkg_dir / rel_str).read_bytes()

            (pkg_dir / main_js_rel).write_text(f'console.log("hnmo-smoke-{next_version}");\n', encoding="utf-8")
            sign_and_verify_folder(pkg_dir, package_target, next_version, stamp, int_priv, int_pub, meta_path)

            manifest_109_bytes = (pkg_dir / "manifest.json").read_bytes()
            manifest_109 = json.loads(manifest_109_bytes.decode("utf-8"))
            manifest_109_sig_bytes = (pkg_dir / "manifest.json.sig").read_bytes()
            pkg_109_dir = tmp_root / "pkg109"
            for rel_str in ("version.json", "server/HNMO.integrity.json", "server/HNMO.integrity.sig", "web/wwwroot/js/main.js"):
                dest = pkg_109_dir / rel_str
                dest.parent.mkdir(parents=True, exist_ok=True)
                shutil.copy2(pkg_dir / rel_str, dest)

            for rel_str, content in saved_files.items():
                (pkg_dir / rel_str).write_bytes(content)
            manifest_106 = json.loads(saved_files["manifest.json"].decode("utf-8"))

        # Allocate completely isolated ports avoiding 56530/20530.
        used_ports: set[int] = set()
        s6_admin = alloc_free_port(used_ports); used_ports.add(s6_admin)
        s9_admin = alloc_free_port(used_ports); used_ports.add(s9_admin)
        arena_admin = alloc_free_port(used_ports); used_ports.add(arena_admin)
        web_port = alloc_free_port(used_ports); used_ports.add(web_port)
        hub_port = alloc_free_port(used_ports); used_ports.add(hub_port)
        port_offset = alloc_port_offset(used_ports)

        settings_path = save_dir / "hnmo-settings.json"
        host_settings = {
            "AdminPort": s6_admin,
            "ConnectServerPort": 44405 + port_offset,
            "LicenseFilePath": "save/license.hnmo",
            "SeasonNineEnabled": True,
            "ArenaEnabled": True,
        }
        settings_path.write_text(json.dumps(host_settings, indent=2), encoding="utf-8")

        base_args = ["-demo", "-autostart", "-resolveIP:127.0.0.1"]
        startup_cmd = server_command(server_dir) + base_args

        # Step 1: Probe real MachineId + verify no-license default cap (10 players) + verified integrity.
        with timed_phase(timings, "phase1-probe"):
            log("Phase 1: Probing obfuscated S6 without license (verifies integrity + 10-player cap + MachineId)...")
            probe_log = tmp_root / "logs" / "probe-s6.log"
            probe_proc = tracker.spawn(
                startup_cmd,
                cwd=server_dir,
                env={
                    "HNMO_SEASON": "s6",
                    "HNMO_PORT_OFFSET": str(port_offset),
                    "HNMO_SETTINGS_FILE": str(settings_path),
                    "HNMO_DEVELOPER_HUB": "off",
                    "ASPNETCORE_URLS": f"http://127.0.0.1:{s6_admin}",
                },
                log_path=probe_log,
            )
            probe_text = wait_log_match(probe_log, r"Creating host\.\.\.", probe_proc, 60)
            assert "HNMO integrity: verified" in probe_text, f"Expected verified integrity in probe log:\n{probe_text[-1500:]}"
            m_id = re.search(r"this computer's id:\s*\"?([0-9a-fA-F]+)\"?", probe_text)
            assert m_id, f"Could not extract MachineId from probe log:\n{probe_text[-1500:]}"
            machine_id = m_id.group(1)
            assert "10 players" in probe_text, probe_text
            tracker.stop(probe_proc)
            log(f"MachineId={machine_id}; no-license 10-player cap & build integrity confirmed.")

        # Step 2: Simultaneous obfuscated + signed 3-realm boot (S6 + S9 + Arena).
        valid_license = build_signed_v2_license(openssl_bin, lic_priv, machine_id, ["s6", "s9", "arena"], max_players=120)
        license_path = save_dir / "license.hnmo"
        license_path.write_bytes(valid_license)
        hub_link_state = build_signed_host_link_state(openssl_bin, hub_priv, machine_id)
        (save_dir / "developer-hub.json").write_text(json.dumps(hub_link_state, indent=2), encoding="utf-8")

        with timed_phase(timings, "phase2-3realm-boot"):
            log("Phase 2: Booting obfuscated + signed 3-realm (S6 + S9 + Arena)...")
            realms = [
                ("s6", s6_admin, 0),
                ("s9", s9_admin, 100),
                ("arena", arena_admin, 200),
            ]
            realm_procs: list[tuple[str, int, int, subprocess.Popen[str], Path]] = []
            for season, a_port, s_off in realms:
                r_log = tmp_root / "logs" / f"realm-{season}.log"
                p = tracker.spawn(
                    startup_cmd,
                    cwd=server_dir,
                    env={
                        "HNMO_SEASON": season,
                        "HNMO_PORT_OFFSET": str(port_offset),
                        "HNMO_SETTINGS_FILE": str(settings_path),
                        "HNMO_S9_DATA_AVAILABLE": "1",
                        "HNMO_DEVELOPER_HUB": "off",
                        "ASPNETCORE_URLS": f"http://127.0.0.1:{a_port}",
                    },
                    log_path=r_log,
                )
                realm_procs.append((season, a_port, 44405 + port_offset + s_off, p, r_log))

            for season, a_port, cs_port, p, r_log in realm_procs:
                txt = wait_log_match(r_log, r"Admin Panel bound to urls:", p, 120)
                assert "HNMO integrity: verified" in txt, f"[{season}] missing integrity OK:\n{txt[-1500:]}"
                assert license_grants_cap(txt, 120), f"[{season}] expected 120-player license:\n{txt}"
                st = http_status(f"http://127.0.0.1:{a_port}/")
                if st is None or st >= 500:
                    tail = r_log.read_text(encoding="utf-8", errors="replace")[-3000:] if r_log.exists() else "<missing log>"
                    raise AssertionError(f"[{season}] AdminPanel HTTP status unexpected: {st}\n--- {season} log tail ---\n{tail}")
                assert wait_for_tcp(cs_port, time.monotonic() + 10), f"[{season}] ConnectServer port {cs_port} not listening"
                log(f"  Realm {season.upper()} healthy (Admin={a_port} HTTP {st}, Connect={cs_port}, Licensed=120).")

            for _, _, _, p, _ in realm_procs:
                tracker.stop(p)

        # Step 2b: Live obfuscated HNMO.exe policy sync & signed update manifest/asset checks.
        with timed_phase(timings, "phase2b-policy-update"):
            log("Phase 2b: Running live signed policy, Data_S9 conflict cache, & signed update tamper/download smoke on obfuscated HNMO.exe...")
            s9_packs_dir = pkg_dir / "Data" / "packs" / "s9"
            s9_packs_dir.mkdir(parents=True, exist_ok=True)
            legacy_s9_dir = pkg_dir / "Data_S9"
            (legacy_s9_dir / "packs").mkdir(parents=True, exist_ok=True)
            smoke_pack_src_root = tmp_root / "s9-conflict-smoke-src"
            v2_src = smoke_pack_src_root / "v2"
            v1_src = smoke_pack_src_root / "v1"
            (v2_src / "World92").mkdir(parents=True, exist_ok=True)
            (v1_src / "World92").mkdir(parents=True, exist_ok=True)
            (v2_src / "World92" / "conflict.bmd").write_bytes(b"shipped-pack-v2-payload-data")
            (v1_src / "World92" / "conflict.bmd").write_bytes(b"legacy-pack-v1-different-payload")
            run_cmd(web_command(web_dir) + ["--pack", str(v2_src), str(s9_packs_dir)], cwd=web_dir, capture=True)
            run_cmd(web_command(web_dir) + ["--pack", str(v1_src), str(legacy_s9_dir / "packs")], cwd=web_dir, capture=True)
            shutil.rmtree(smoke_pack_src_root, ignore_errors=True)
            conflict_dst = s9_packs_dir / "world92.hpk"
            conflict_src = legacy_s9_dir / "packs" / "world92.hpk"
            conflict_dst_bytes = conflict_dst.read_bytes()
            conflict_src_bytes = conflict_src.read_bytes()
            assert conflict_dst_bytes != conflict_src_bytes
            (legacy_s9_dir / "custom-smoke.txt").write_bytes(b"custom-loose-smoke")

            policy = build_signed_feature_policy(openssl_bin, lic_priv, machine_id, revision=1, global_disable=["scale-bots"])
            hub_state = MockHubState(pkg_109_dir, manifest_109_bytes, manifest_109_sig_bytes, manifest_109["files"], policy, build_meta, next_version)
            hub_server, _ = start_mock_hub(hub_port, hub_state)

            web_args = [
                "--Launcher:Enabled=false",
                f"--urls=http://127.0.0.1:{web_port}",
                f"--Launcher:WebPort={web_port}",
                f"--Launcher:SavePath={save_dir}",
                "--no-browser",
            ]
            web_cmd = web_command(web_dir) + web_args
            web_log = tmp_root / "logs" / "web-106.log"
            web_env = {"HNMO_DEVELOPER_HUB": f"http://127.0.0.1:{hub_port}", "HNMO_SETTINGS_FILE": str(settings_path)}
            web_proc = tracker.spawn(web_cmd, cwd=web_dir, env=web_env, log_path=web_log)

            deadline = time.monotonic() + 60
            while time.monotonic() < deadline:
                if web_proc.poll() is not None:
                    raise AssertionError(f"Obfuscated HNMO.exe exited early ({web_proc.returncode}):\n{web_log.read_text(encoding='utf-8', errors='replace')[-2000:]}")
                if http_status(f"http://127.0.0.1:{web_port}/health") == 200:
                    break
                time.sleep(0.2)
            else:
                raise AssertionError(f"Obfuscated HNMO.exe did not answer /health:\n{web_log.read_text(encoding='utf-8', errors='replace')[-2000:]}")

            conflict_cache_file = pkg_dir / "save" / "updates" / "data-layout-conflicts.json"
            assert conflict_cache_file.is_file(), "Expected obfuscated Data_S9 PartialConflict to persist data-layout-conflicts.json"
            conflict_cache = json.loads(conflict_cache_file.read_text(encoding="utf-8"))
            assert any(
                (entry.get("relPath") or entry.get("RelPath")) == "packs/world92.hpk"
                for entry in (conflict_cache.get("conflicts") or conflict_cache.get("Conflicts") or [])
            ), f"Unexpected conflict cache payload: {conflict_cache}"
            assert conflict_src.is_file() and conflict_src.read_bytes() == conflict_src_bytes
            assert conflict_dst.is_file() and conflict_dst.read_bytes() == conflict_dst_bytes
            assert (pkg_dir / "Data" / "s9" / "custom-smoke.txt").is_file()

            host_token = (save_dir / "host-setup.token").read_text(encoding="utf-8").strip()
            host_headers = {"X-HNMO-Host-Token": host_token}

            hub_state.tamper_manifest_sig = True
            code, st_json, raw = http_json(f"http://127.0.0.1:{web_port}/api/control/update?check=1", headers=host_headers)
            if code != 200 or st_json is None:
                wlog = web_log.read_text(encoding="utf-8", errors="replace") if web_log.is_file() else ""
                raise AssertionError(f"update check failed: {code} {raw}\n--- web-106.log ---\n{wlog[-3000:]}")
            assert st_json.get("available") is False and st_json.get("offerProblem"), f"Tampered manifest sig was not refused: {st_json}"

            hub_state.tamper_manifest_sig = False
            code, st_json, raw = http_json(f"http://127.0.0.1:{web_port}/api/control/update?check=1", headers=host_headers)
            assert code == 200 and st_json is not None, f"valid update check failed: {code} {raw}"
            assert st_json.get("available") is True and st_json.get("latest") == next_version and st_json.get("offerSigned") is True, st_json

            hub_json_path = save_dir / "developer-hub.json"
            assert hub_json_path.is_file(), "Expected save/developer-hub.json to persist signed FeaturePolicy"
            hub_state_file = json.loads(hub_json_path.read_text(encoding="utf-8"))
            assert hub_state_file.get("FeaturePolicyRevision") == 1, hub_state_file
            assert "scale-bots" in (hub_state_file.get("FeaturePolicy") or {}).get("globalDisable", []), hub_state_file
            assert hub_state_file.get("HostAccountLinkMinRevision") == 1, hub_state_file
            assert (hub_state_file.get("HostAccountLink") or {}).get("AccountId") == "smoke-host-1", hub_state_file

            hub_state.tamper_asset_path = "web/wwwroot/js/main.js"
            code, _, raw = http_json(f"http://127.0.0.1:{web_port}/api/control/update", method="POST", headers=host_headers)
            assert code == 200, f"POST /api/control/update failed: {code} {raw}"
            dl_deadline = time.monotonic() + 20
            final_st = None
            while time.monotonic() < dl_deadline:
                _, cur, _ = http_json(f"http://127.0.0.1:{web_port}/api/control/update", headers=host_headers)
                if cur and cur.get("state") == "failed":
                    final_st = cur
                    break
                time.sleep(0.15)
            assert final_st is not None and "hash" in (final_st.get("message") or "").lower(), f"Tampered asset not rejected by hash: {final_st}"
            assert json.loads((pkg_dir / "version.json").read_text(encoding="utf-8"))["version"] == hnmo_version

            hub_state.tamper_asset_path = None
            code, st_json, _ = http_json(f"http://127.0.0.1:{web_port}/api/control/update?check=1", headers=host_headers)
            assert code == 200 and st_json and st_json.get("available") is True, st_json
            code, _, raw = http_json(f"http://127.0.0.1:{web_port}/api/control/update", method="POST", headers=host_headers)
            assert code == 200, f"POST /api/control/update (valid) failed: {code} {raw}"

            have_106 = {f["path"]: f for f in manifest_106["files"]}
            copies = [
                f for f in manifest_109["files"]
                if f["path"] not in have_106
                or have_106[f["path"]]["sha256"].lower() != f["sha256"].lower()
                or have_106[f["path"]]["size"] != f["size"]
                or have_106[f["path"]]["exec"] != f["exec"]
            ]
            wanted_names = {f["path"] for f in manifest_109["files"]}
            removes = [f["path"] for f in manifest_106["files"] if f["path"] not in wanted_names]
            staging_dir = save_dir / "updates" / next_version / "files"
            wait_dl = time.monotonic() + 20
            while time.monotonic() < wait_dl:
                if all((staging_dir / f["sha256"].lower()).is_file() for f in copies):
                    break
                time.sleep(0.15)
            for f in copies:
                staged_file = staging_dir / f["sha256"].lower()
                assert staged_file.is_file(), f"Missing downloaded staged file {staged_file} for {f['path']}"
                assert hashlib.sha256(staged_file.read_bytes()).hexdigest() == f["sha256"].lower()

            http_json(f"http://127.0.0.1:{web_port}/api/control/shutdown", method="POST", headers=host_headers)
            try:
                web_proc.wait(timeout=10)
            except subprocess.TimeoutExpired:
                tracker.stop(web_proc)
            # Only now: on Windows the running web program keeps the packs of both folders open.
            shutil.rmtree(legacy_s9_dir)
            shutil.rmtree(pkg_dir / "Data" / "s9")
            conflict_dst.unlink()
            conflict_cache_file.unlink(missing_ok=True)
            log("Live signed featurePolicy, tampered manifest/asset refusals, and valid download staging confirmed.")

        # Step 3: Tampered license signature + wrong-season ("classic") license rejection in parallel on obfuscated S6.
        with timed_phase(timings, "phase3-tamper-lic"):
            log("Phase 3: Verifying tampered license & wrong-season ('classic'-only) license rejection on obfuscated S6...")
            tampered_lic = json.loads(valid_license.decode("utf-8"))
            sig_str = tampered_lic["signature"]
            tampered_lic["signature"] = ("A" if sig_str[0] != "A" else "B") + sig_str[1:]
            tamp_lic_file = save_dir / "license-tamper.hnmo"
            tamp_lic_file.write_text(json.dumps(tampered_lic), encoding="utf-8")
            tamp_settings = save_dir / "settings-tamper.json"
            tamp_settings.write_text(json.dumps({**host_settings, "AdminPort": s6_admin, "LicenseFilePath": "save/license-tamper.hnmo"}), encoding="utf-8")

            classic_lic = build_signed_v2_license(openssl_bin, lic_priv, machine_id, ["classic"], max_players=120)
            classic_lic_file = save_dir / "license-classic.hnmo"
            classic_lic_file.write_bytes(classic_lic)
            classic_settings = save_dir / "settings-classic.json"
            classic_settings.write_text(json.dumps({**host_settings, "AdminPort": s9_admin, "LicenseFilePath": "save/license-classic.hnmo"}), encoding="utf-8")

            tamp_lic_log = tmp_root / "logs" / "tampered-lic.log"
            classic_log = tmp_root / "logs" / "classic-on-s6.log"
            tamp_lic_proc = tracker.spawn(
                startup_cmd, cwd=server_dir,
                env={"HNMO_SEASON": "s6", "HNMO_PORT_OFFSET": str(port_offset), "HNMO_SETTINGS_FILE": str(tamp_settings), "HNMO_DEVELOPER_HUB": "off", "ASPNETCORE_URLS": f"http://127.0.0.1:{s6_admin}"},
                log_path=tamp_lic_log,
            )
            classic_proc = tracker.spawn(
                startup_cmd, cwd=server_dir,
                env={"HNMO_SEASON": "s6", "HNMO_PORT_OFFSET": str(port_offset + 50), "HNMO_SETTINGS_FILE": str(classic_settings), "HNMO_DEVELOPER_HUB": "off", "ASPNETCORE_URLS": f"http://127.0.0.1:{s9_admin}"},
                log_path=classic_log,
            )
            tamp_txt = wait_log_match(tamp_lic_log, r"Creating host\.\.\.", tamp_lic_proc, 60)
            assert re.search(r"HNMO license:.*10 players", tamp_txt), f"Tampered license did not clamp to 10:\n{tamp_txt[:2000]}"
            classic_txt = wait_log_match(classic_log, r"Creating host\.\.\.", classic_proc, 60)
            assert re.search(r"HNMO license:.*(10 players|season|S6)", classic_txt, re.IGNORECASE) and not license_grants_cap(classic_txt, 120), f"Classic license wrongly granted 120 players on S6:\n{classic_txt[:2000]}"
            tracker.stop(tamp_lic_proc)
            tracker.stop(classic_proc)

        # Step 4: Tampered binary (#10a keep online capped at 10 even with --Integrity:OnMismatch=refuse) + tampered manifest.
        with timed_phase(timings, "phase4-tamper-bin-sig"):
            log("Phase 4: Verifying tampered obfuscated binary (#10a cap+warn) & tampered integrity signature (cap+warn, refused with RequireSigned)...")
            net_dll = server_dir / "HNMO.Network.dll"
            net_orig = net_dll.read_bytes()
            net_dll.write_bytes(net_orig + b"\x00")
            tamp_bin_log = tmp_root / "logs" / "tampered-bin.log"
            tamp_bin_proc = tracker.spawn(
                startup_cmd + ["--Integrity:OnMismatch=refuse"],
                cwd=server_dir,
                env={"HNMO_SEASON": "s6", "HNMO_PORT_OFFSET": str(port_offset), "HNMO_SETTINGS_FILE": str(settings_path), "HNMO_DEVELOPER_HUB": "off", "ASPNETCORE_URLS": f"http://127.0.0.1:{s6_admin}"},
                log_path=tamp_bin_log,
            )
            txt = wait_log_match(tamp_bin_log, r"Admin Panel bound to urls:", tamp_bin_proc, 90)
            assert "Keeping the server online with players capped at 10" in txt, f"Expected #10a cap+warn message:\n{txt[:2000]}"
            assert tamp_bin_proc.poll() is None, f"Tampered-binary server exited unexpectedly ({tamp_bin_proc.returncode})"
            st = http_status(f"http://127.0.0.1:{s6_admin}/")
            assert st is not None and st < 500, f"Tampered-binary server did not keep HTTP endpoint online: {st}"
            assert wait_for_tcp(44405 + port_offset, time.monotonic() + 10), "Tampered-binary ConnectServer port not listening"
            tracker.stop(tamp_bin_proc)
            net_dll.write_bytes(net_orig)

            # Step 4b (#10b): Host theme/save overrides start cleanly in packaged mode.
            (save_dir / "website-host-theme.json").write_text(
                json.dumps({"Theme": "Parchment", "AccentColor": "#ff0066", "Name": "Host Realms"}),
                encoding="utf-8",
            )
            (save_dir / "custom-theme.css").write_text(":root { --custom-host: 1; }\n", encoding="utf-8")
            host_ok_log = tmp_root / "logs" / "host-theme-ok.log"
            host_ok_proc = tracker.spawn(
                startup_cmd + ["--Integrity:OnMismatch=warn"],
                cwd=server_dir,
                env={
                    "HNMO_SEASON": "s6",
                    "HNMO_PORT_OFFSET": str(port_offset),
                    "HNMO_SETTINGS_FILE": str(settings_path),
                    "HNMO_DEVELOPER_HUB": "off",
                    "ASPNETCORE_URLS": urllib.parse.urlunsplit(("http", f"127.0.0.1:{s6_admin}", "", "", "")),
                },
                log_path=host_ok_log,
            )
            host_ok_txt = wait_log_match(host_ok_log, r"Admin Panel bound to urls:", host_ok_proc, 90)
            assert "HNMO integrity: verified" in host_ok_txt, f"Host save/theme change failed packaged verify:\n{host_ok_txt[-2000:]}"
            tracker.stop(host_ok_proc)

            # Step 4c (#10b): Modifying credit files refuses startup in packaged mode even with OnMismatch=warn, printing EN/VI messages.
            def assert_credit_tamper_refuses(label: str, target_path: Path, mutated_bytes: bytes) -> None:
                orig_bytes = target_path.read_bytes()
                tamp_log = tmp_root / "logs" / f"tampered-{label}.log"
                try:
                    target_path.write_bytes(mutated_bytes)
                    tamp_proc = tracker.spawn(
                        startup_cmd + ["--Integrity:OnMismatch=warn"],
                        cwd=server_dir,
                        env={
                            "HNMO_SEASON": "s6",
                            "HNMO_PORT_OFFSET": str(port_offset),
                            "HNMO_SETTINGS_FILE": str(settings_path),
                            "HNMO_DEVELOPER_HUB": "off",
                            "ASPNETCORE_URLS": urllib.parse.urlunsplit(("http", f"127.0.0.1:{s6_admin}", "", "", "")),
                        },
                        log_path=tamp_log,
                    )
                    try:
                        rc = tamp_proc.wait(timeout=45)
                    except subprocess.TimeoutExpired as exc:
                        tracker.stop(tamp_proc)
                        log_tail = tamp_log.read_text(encoding="utf-8", errors="replace")[-2000:] if tamp_log.is_file() else ""
                        raise AssertionError(
                            f"Expected tampered {target_path.name} in packaged mode to refuse startup within 45s:\n{log_tail}"
                        ) from exc
                    log_txt = tamp_log.read_text(encoding="utf-8", errors="replace") if tamp_log.is_file() else ""
                    assert rc != 0, f"Expected tampered {target_path.name} in packaged mode to refuse startup (rc={rc}):\n{log_txt[-2000:]}"
                    assert target_path.name in log_txt, log_txt[-2000:]
                    assert "required developer credit or fixed theme files were modified or removed; startup refused" in log_txt, log_txt[-2000:]
                    assert "từ chối khởi động" in log_txt, log_txt[-2000:]
                finally:
                    target_path.write_bytes(orig_bytes)

            assert_credit_tamper_refuses(
                "website-themes",
                web_dir / "wwwroot" / "website-themes.css",
                b"/* tampered */ #hnmo-dev-credit { display: none !important; }\n",
            )
            admin_dll = server_dir / "HNMO.Web.AdminPanel.dll"
            assert_credit_tamper_refuses("admin-credit", admin_dll, admin_dll.read_bytes() + b"\x00")

            # Step 4d: Detached client folder integrity (Data/hnmo.client.integrity.json + themes/s9 + credit RML) verification & tamper refusal.
            client_smoke_dir = tmp_root / "client-smoke"
            rml_smoke_dir = client_smoke_dir / "Data" / "Interface" / "RmlUi"
            (client_smoke_dir / "game").mkdir(parents=True, exist_ok=True)
            (rml_smoke_dir / "themes" / "modern").mkdir(parents=True, exist_ok=True)
            (rml_smoke_dir / "themes" / "s9").mkdir(parents=True, exist_ok=True)
            (client_smoke_dir / "HNMO.exe").write_bytes(b"MZ-SMOKE-LAUNCHER")
            (client_smoke_dir / "game" / "HNMO-game.exe").write_bytes(b"MZ-SMOKE-GAME")
            for pack_name in ("hnmo", "hnmo-monster", "hnmo-character", "hnmo-map", "hnmo-sound", "hnmo-season9"):
                (client_smoke_dir / "Data" / f"{pack_name}.pak").write_bytes(b"HPAK-SMOKE")
            (client_smoke_dir / "Data" / "hnmo.pak.manifest.json").write_text('{"entries":[]}\n', encoding="utf-8")
            (client_smoke_dir / "Data" / "hnmo.pak.manifest.json.sig").write_text("sig\n", encoding="utf-8")
            (rml_smoke_dir / "credit_win.rml").write_text("<rml>credit</rml>\n", encoding="utf-8")
            (rml_smoke_dir / "login.rml").write_text("<rml>login</rml>\n", encoding="utf-8")
            (rml_smoke_dir / "server_select.rml").write_text("<rml>server</rml>\n", encoding="utf-8")
            (rml_smoke_dir / "themes" / "modern" / "credit_win.rcss").write_text(".credit {}\n", encoding="utf-8")
            (rml_smoke_dir / "themes" / "s9" / "theme.ini").write_text("[Theme]\nBase=modern\n", encoding="utf-8")
            (rml_smoke_dir / "themes" / "s9" / "tokens.ini").write_text("[Tokens]\n", encoding="utf-8")
            sign_client_res = run_cmd(
                [sys.executable, str(TOOLS_DIR / "package-signing.py"), "sign-client-integrity",
                 "--client-dir", str(client_smoke_dir), "--version", hnmo_version, "--commit", build_meta.get("commitSha") or ("0" * 40),
                 "--trusted-public-key", str(int_pub)],
                env={"HNMO_SIGNING_KEY_FILE": str(int_priv)},
                capture=True,
                check=False,
            )
            assert sign_client_res.returncode == 0, f"sign-client-integrity failed:\n{sign_client_res.stdout}\n{sign_client_res.stderr}"
            client_int_doc = json.loads((client_smoke_dir / "Data" / "hnmo.client.integrity.json").read_text(encoding="utf-8"))
            client_roles = {e["path"]: e.get("role") for e in client_int_doc["files"]}
            assert client_roles.get("Data/hnmo.pak") == "credit" and client_roles.get("game/HNMO-game.exe") == "credit", client_roles
            verify_client_res = run_cmd(
                [sys.executable, str(TOOLS_DIR / "package-signing.py"), "verify-client-integrity",
                 "--client-dir", str(client_smoke_dir), "--version", hnmo_version, "--public-key", str(int_pub)],
                capture=True,
                check=False,
            )
            assert verify_client_res.returncode == 0, f"verify-client-integrity failed:\n{verify_client_res.stdout}\n{verify_client_res.stderr}"
            (rml_smoke_dir / "themes" / "s9" / "theme.ini").write_text("[Theme]\nBase=tampered\n", encoding="utf-8")
            bad_client_res = run_cmd(
                [sys.executable, str(TOOLS_DIR / "package-signing.py"), "verify-client-integrity",
                 "--client-dir", str(client_smoke_dir), "--version", hnmo_version, "--public-key", str(int_pub)],
                capture=True,
                check=False,
            )
            assert bad_client_res.returncode != 0, "Tampered themes/s9/theme.ini must fail verify-client-integrity"

            sig_file = server_dir / "HNMO.integrity.sig"
            sig_orig = sig_file.read_bytes()
            sig_file.write_text(base64.b64encode(b"\x00" * 64).decode("ascii"), encoding="utf-8")
            tamp_sig_env = {"HNMO_SEASON": "s6", "HNMO_PORT_OFFSET": str(port_offset), "HNMO_SETTINGS_FILE": str(settings_path), "HNMO_DEVELOPER_HUB": "off", "ASPNETCORE_URLS": f"http://127.0.0.1:{s6_admin}"}
            # Since 1.0.9 a wrong signature means the free server, like a changed program (PROTECTION.md).
            tamp_sig_log = tmp_root / "logs" / "tampered-sig.log"
            tamp_sig_proc = tracker.spawn(startup_cmd, cwd=server_dir, env=tamp_sig_env, log_path=tamp_sig_log)
            txt = wait_log_match(tamp_sig_log, r"Admin Panel bound to urls:", tamp_sig_proc, 90)
            assert "the manifest signature is INVALID" in txt and "Keeping the server online with players capped at 10" in txt, (
                f"Expected the warning and the 10-player cap for a wrong signature:\n{txt[:2000]}")
            tracker.stop(tamp_sig_proc)

            # A host who wants signed builds only is refused one.
            refused_log = tmp_root / "logs" / "tampered-sig-required.log"
            refused_proc = tracker.spawn(startup_cmd, cwd=server_dir, env={**tamp_sig_env, "HNMO_REQUIRE_SIGNED": "1"}, log_path=refused_log)
            rc = refused_proc.wait(timeout=60)
            assert rc != 0, f"Expected RequireSigned to refuse a wrong signature, exited {rc}"
            sig_file.write_bytes(sig_orig)
            log("Tampered binary (#10a) & tampered integrity signature verified.")

        # Step 5: Apply signed update via obfuscated --apply-update runner + final verify!
        with timed_phase(timings, "phase5-apply-update"):
            log(f"Phase 5: Applying signed {hnmo_version} -> {next_version} update via obfuscated --apply-update runner...")
            runner_dir = save_dir / "updates" / "runner"
            if runner_dir.exists():
                shutil.rmtree(runner_dir)
            shutil.copytree(web_dir, runner_dir)
            upd_dir = save_dir / "updates" / next_version
            upd_manifest = upd_dir / "manifest.json"
            upd_sig = upd_dir / "manifest.json.sig"
            upd_manifest.write_bytes(manifest_109_bytes)
            upd_sig.write_bytes(manifest_109_sig_bytes)

            plan_file = upd_dir / "plan.json"
            plan = {
                "Root": str(pkg_dir),
                "FromVersion": hnmo_version,
                "ToVersion": next_version,
                "StagingFolder": str(staging_dir),
                "BackupFolder": str(upd_dir / "backup"),
                "Copies": copies,
                "Removes": removes,
                "BackupZip": None,
                "WebPort": web_port,
                "AdminPort": s6_admin,
                "NewManifest": str(upd_manifest),
                "NewManifestSignature": str(upd_sig),
            }
            plan_file.write_text(json.dumps(plan, indent=2), encoding="utf-8")

            relaunch_pids_file = save_dir / "relaunch.pids"
            if os.name == "nt":
                relaunch_ps1 = save_dir / "relaunch.ps1"
                relaunch_ps1.write_text(
                    f"$ErrorActionPreference = 'Stop'\n"
                    f"$env:HNMO_DEVELOPER_HUB = 'http://127.0.0.1:{hub_port}'\n"
                    f"$env:HNMO_SETTINGS_FILE = '{settings_path}'\n"
                    f"$w = Start-Process -FilePath '{web_dir / 'HNMO.exe'}' -ArgumentList @('--Launcher:Enabled=false','--urls=http://127.0.0.1:{web_port}','--Launcher:WebPort={web_port}','--Launcher:SavePath={save_dir}','--no-browser') -WorkingDirectory '{web_dir}' -WindowStyle Hidden -PassThru\n"
                    f"$env:HNMO_SEASON = 's6'\n"
                    f"$env:HNMO_PORT_OFFSET = '{port_offset}'\n"
                    f"$env:HNMO_DEVELOPER_HUB = 'off'\n"
                    f"$env:ASPNETCORE_URLS = 'http://127.0.0.1:{s6_admin}'\n"
                    f"$s = Start-Process -FilePath '{server_dir / 'HNMO.Startup.exe'}' -ArgumentList @('-demo','-autostart','-resolveIP:127.0.0.1') -WorkingDirectory '{server_dir}' -WindowStyle Hidden -PassThru\n"
                    f"@($w.Id, $s.Id) | Set-Content -Path '{relaunch_pids_file}' -Encoding ASCII\n",
                    encoding="utf-8",
                )
                (save_dir / "relaunch.cmd").write_text(
                    f'@echo off\r\npowershell -NoProfile -NonInteractive -ExecutionPolicy Bypass -File "{relaunch_ps1}"\r\n',
                    encoding="utf-8",
                )
            else:
                relaunch_sh = save_dir / "relaunch.sh"
                relaunch_sh.write_text(
                    f"#!/usr/bin/env bash\n"
                    f"set -eu\n"
                    f"HNMO_DEVELOPER_HUB='http://127.0.0.1:{hub_port}' HNMO_SETTINGS_FILE='{settings_path}' {' '.join(web_command(web_dir))} --Launcher:Enabled=false --urls=http://127.0.0.1:{web_port} --Launcher:WebPort={web_port} --Launcher:SavePath={save_dir} --no-browser >/dev/null 2>&1 &\n"
                    f"WP=$!\n"
                    f"HNMO_SEASON=s6 HNMO_PORT_OFFSET={port_offset} HNMO_SETTINGS_FILE='{settings_path}' HNMO_DEVELOPER_HUB=off ASPNETCORE_URLS=http://127.0.0.1:{s6_admin} {' '.join(server_command(server_dir))} -demo -autostart -resolveIP:127.0.0.1 >/dev/null 2>&1 &\n"
                    f"SP=$!\n"
                    f"printf '%s\\n%s\\n' \"$WP\" \"$SP\" > '{relaunch_pids_file}'\n",
                    encoding="utf-8",
                )
                os.chmod(relaunch_sh, 0o755)

            runner_exe = runner_dir / ("HNMO.exe" if os.name == "nt" else "HNMO")
            runner_cmd = [str(runner_exe)] if runner_exe.is_file() else ["dotnet", str(runner_dir / "HNMO.dll")]
            apply_res = run_cmd(
                runner_cmd + ["--apply-update", str(plan_file)],
                cwd=runner_dir,
                env={"HNMO_UPDATE_START_MINUTES": "2", "HNMO_DEVELOPER_HUB": "off"},
                capture=True,
                check=False,
            )
            assert apply_res.returncode == 0, f"--apply-update failed (rc={apply_res.returncode}):\n{apply_res.stdout}\n{apply_res.stderr}"
            assert json.loads((pkg_dir / "version.json").read_text(encoding="utf-8"))["version"] == next_version
            last_res = json.loads((save_dir / "updates" / "last.json").read_text(encoding="utf-8"))
            assert last_res.get("state") == "done", last_res
            assert f'hnmo-smoke-{next_version}' in (pkg_dir / main_js_rel).read_text(encoding="utf-8")

            # Ensure relaunch script finishes writing both PIDs before killing relaunched processes.
            pid_wait_deadline = time.monotonic() + 10.0
            while time.monotonic() < pid_wait_deadline:
                if relaunch_pids_file.is_file():
                    pid_lines = [ln.strip() for ln in relaunch_pids_file.read_text(encoding="utf-8", errors="replace").splitlines() if ln.strip().isdigit()]
                    if len(pid_lines) >= 2:
                        break
                time.sleep(0.1)

            # Kill relaunched processes BEFORE running final verify/cleanup so no log or binary handles linger.
            tracker.cleanup_all()
            for attempt in range(15):
                remaining = [p for p in (server_dir / "logs", web_dir / "logs", pkg_dir / "logs") if p.exists()]
                if not remaining:
                    break
                for stray_logs in remaining:
                    shutil.rmtree(str(stray_logs), ignore_errors=(attempt < 14))
                time.sleep(0.2)

        with timed_phase(timings, "final-verify"):
            verify_res = run_cmd(
                [sys.executable, str(TOOLS_DIR / "package-signing.py"), "verify",
                 "--folder", str(pkg_dir), "--target", package_target, "--public-key", str(int_pub)],
                capture=True,
                check=False,
            )
            assert verify_res.returncode == 0, (
                f"final-verify failed (rc={verify_res.returncode}):\n"
                f"STDOUT:\n{verify_res.stdout}\nSTDERR:\n{verify_res.stderr}"
            )

        elapsed = time.monotonic() - t_start
        log("Phase timings summary:")
        for pname, pelapsed, pnote in timings:
            suffix = f"  [{pnote}]" if pnote else ""
            log(f"  {pname:<24s} {pelapsed:7.2f}s{suffix}")
        log(f"ALL #10b OBFUSCATED + SIGNED CHECKS PASSED in {elapsed:.1f}s (version {hnmo_version} -> {next_version} verified).")
    finally:
        if hub_server is not None:
            hub_server.shutdown()
            hub_server.server_close()
        tracker.cleanup_all()
        if args.keep_temp:
            log(f"Preserving temporary directory per --keep-temp: {tmp_root}")
        else:
            for attempt in range(5):
                try:
                    tmp_obj.cleanup()
                    break
                except OSError:
                    if attempt == 4:
                        shutil.rmtree(tmp_root, ignore_errors=True)
                    else:
                        time.sleep(0.4)


def main() -> int:
    parser = argparse.ArgumentParser(description="Repeatable #10b obfuscated + signed 3-realm smoke test")
    parser.add_argument("--rebuild", action="store_true", help="Force rebuild of HNMO.Startup and HNMO.Web before packaging")
    parser.add_argument("--no-cache", action="store_true", help="Bypass cached obfuscated DLLs and run full 9-module Obfuscar")
    parser.add_argument("--keep-temp", action="store_true", help="Keep temporary workspace after exit for debugging")
    args = parser.parse_args()
    run_smoke(args)
    return 0


if __name__ == "__main__":
    sys.exit(main())
