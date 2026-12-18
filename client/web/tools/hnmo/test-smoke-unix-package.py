"""Exercise the real smoke script against a fake Finder package and HTTP endpoints."""
import ast
import os
from pathlib import Path
import re
import shutil
import subprocess
import tempfile
import unittest

SMOKE = Path(__file__).with_name("smoke-unix-package.sh")


def find_bash():
    if os.name != "nt":
        return shutil.which("bash")
    git = shutil.which("git")
    if git:
        for parent in Path(git).resolve().parents[:3]:
            for candidate in (parent / "usr" / "bin" / "bash.exe", parent / "bin" / "bash.exe"):
                if candidate.is_file():
                    return str(candidate)
    return None


BASH = find_bash()

FAKE_TOOL = r"""#!/usr/bin/env bash
set -eu
tool=${0##*/}
case "$tool" in
  uname)
    case "$1" in
      -s) echo Darwin ;;
      -m) echo "$FIXTURE_MACHINE" ;;
    esac
    ;;
  ditto|lipo|codesign|launchctl|sleep) ;;
  ps)
    if [ "$3" = -o ] && [ "$4" = "command=" ]; then
      case "$FIXTURE_FAILURE" in
        wrong-process) echo "$HOME/Library/Application Support/HNMO/postgres/osx-other/bin/postgres -D x" ;;
        ps-fails) exit 1 ;;
        *) echo "$HOME/Library/Application Support/HNMO/postgres/$FIXTURE_RID/bin/postgres -D x" ;;
      esac
    else
      echo "$2 1 S fake-hnmo"
    fi
    ;;
  open)
    folder="$HOME/Library/Application Support/HNMO"
    db="$folder/save/database"
    logs="$folder/save/logs"
    bin="$folder/postgres/$FIXTURE_RID/bin"
    mkdir -p "$db" "$logs" "$bin"
    printf '%s\n' "$FIXTURE_MAJOR" > "$db/PG_VERSION"
    printf '%s\n' 1234 > "$folder/save/hnmo.pid"
    printf '%s\n' 1235 > "$folder/save/server.pid"
    printf '%s\n' 1236 > "$db/postmaster.pid"
    if [ "$FIXTURE_FAILURE" = rolled-log ]; then
      # After Sydney midnight the active launcher.log has no start-up line.
      printf '%s\n' "2026-12-03 00:00:09 [Information] GameLauncher: Still starting the game server" > "$logs/launcher.log"
    elif [ "$FIXTURE_FAILURE" != missing-log ]; then
      printf '%s\n' "PostgreSQL: $bin" > "$logs/launcher.log"
    fi
    cp "$0" "$bin/pg_ctl"
    cp "$0" "$bin/pg_dump"
    cp "$0" "$folder/stop-hnmo.sh"
    ;;
  pg_ctl)
    [ "$1" = status ] && [ "$2" = -D ] && [ -f "$3/PG_VERSION" ]
    if [ "$FIXTURE_FAILURE" = pg-ctl ]; then exit 3; fi
    echo 'pg_ctl: server is running (PID: 1236)'
    ;;
  pg_dump)
    [ "$1" = --version ]
    if [ "$FIXTURE_FAILURE" = pg-dump ]; then exit 126; fi
    echo 'pg_dump (PostgreSQL) 16.16'
    ;;
  stop-hnmo.sh)
    echo 'fixture cleanup invoked'
    exit "$FIXTURE_STOP_RC"
    ;;
  curl)
    for arg in "$@"; do
      case "$arg" in
        http://127.0.0.1:8095/)
          if [ "$FIXTURE_FAILURE" = admin-retry ] && [ ! -f "$RUNNER_TEMP/admin-probed" ]; then
            touch "$RUNNER_TEMP/admin-probed"
            printf 000
            exit 7
          fi
          printf 302
          exit 0
          ;;
        */World75/TerrainHeight.OZB)
          case "$FIXTURE_FAILURE" in
            asset-404) printf 404; exit 22 ;;
            asset-redirect) printf 302; exit 0 ;;
            asset-timeout) printf 000; exit 28 ;;
          esac
          ;;
      esac
    done
    printf 200
    ;;
  *) exit 99 ;;
esac
"""


@unittest.skipUnless(BASH, "bash is required")
class SmokeScriptTest(unittest.TestCase):
    def run_smoke(self, failure="", machine="x86_64", major="16", stop_rc=0):
        with tempfile.TemporaryDirectory(prefix="hnmo smoke ") as directory:
            root = Path(directory)
            fake_bin = root / "bin"
            fake_bin.mkdir()
            fixture_home = root / "fixture home"
            fixture_home.mkdir()
            for tool in ("uname", "ditto", "lipo", "codesign", "launchctl", "ps", "open", "curl", "sleep"):
                path = fake_bin / tool
                path.write_text(FAKE_TOOL)
                path.chmod(0o755)
            path_parts = [str(fake_bin)]
            if os.name == "nt" and BASH:
                path_parts.append(str(Path(BASH).resolve().parent))
            path_parts.append(os.environ.get("PATH", os.defpath))
            env = dict(os.environ)
            env.update(
                {
                    "PATH": os.pathsep.join(path_parts),
                    "HOME": str(fixture_home),
                    "RUNNER_TEMP": str(root),
                    "HNMO_DEVELOPER_HUB": "off",
                    "FIXTURE_FAILURE": failure,
                    "FIXTURE_MACHINE": machine,
                    "FIXTURE_RID": "osx-arm64" if machine == "arm64" else "osx-x64",
                    "FIXTURE_MAJOR": major,
                    "FIXTURE_STOP_RC": str(stop_rc),
                }
            )
            return subprocess.run(
                [BASH, str(SMOKE), str(root)],
                env=env,
                stdout=subprocess.PIPE,
                stderr=subprocess.STDOUT,
                text=True,
                timeout=120,
            )

    def test_both_native_architectures_accept_admin_redirect(self):
        for machine, rid in (("x86_64", "osx-x64"), ("arm64", "osx-arm64")):
            with self.subTest(machine=machine):
                result = self.run_smoke(machine=machine)
                self.assertEqual(result.returncode, 0, result.stdout)
                self.assertIn("status=302 curl_rc=0", result.stdout)
                self.assertIn(f"started on {rid}", result.stdout)
                self.assertEqual(result.stdout.count("PASS web-asset "), 13)
                self.assertEqual(result.stdout.count("fixture cleanup invoked"), 1)

    def test_admin_connection_refusal_is_retried_before_assertions(self):
        result = self.run_smoke(failure="admin-retry")
        self.assertEqual(result.returncode, 0, result.stdout)
        self.assertIn("status=000 curl_rc=7", result.stdout)
        self.assertLess(
            result.stdout.index("status=000 curl_rc=7"),
            result.stdout.index("PASS readiness rc=0"),
        )

    def test_first_failure_and_original_exit_code_survive_cleanup_failure(self):
        for failure, major, check, rc in (
            ("", "17", "assert-pg-major", 1),
            ("wrong-process", "16", "bundled-postgres-process", 1),
            ("ps-fails", "16", "bundled-postgres-process", 1),
            ("pg-ctl", "16", "bundled-pg-ctl-status", 3),
            ("pg-dump", "16", "bundled-pg-dump-version", 126),
            ("asset-404", "16", "web-asset /data/World75/TerrainHeight.OZB", 22),
            ("asset-redirect", "16", "web-asset /data/World75/TerrainHeight.OZB", 1),
            ("asset-timeout", "16", "web-asset /data/World75/TerrainHeight.OZB", 28),
        ):
            with self.subTest(failure=failure, major=major):
                result = self.run_smoke(failure=failure, major=major, stop_rc=9)
                self.assertEqual(result.returncode, rc, result.stdout)
                self.assertIn(f"FAIL {check} rc={rc}", result.stdout)
                self.assertIn(f"pre-cleanup stage={check} rc={rc}", result.stdout)
                self.assertIn("cleanup stop rc=9", result.stdout)
                self.assertNotIn("bundled database started", result.stdout)
                self.assertLess(
                    result.stdout.index("pid=1236"),
                    result.stdout.index("fixture cleanup invoked"),
                )

    def test_rolled_or_missing_launcher_log_does_not_fail_the_smoke(self):
        # Regression: run 46882384539 crossed Sydney midnight, launcher.log rolled to .gz and the old grep failed.
        for failure in ("rolled-log", "missing-log"):
            with self.subTest(failure=failure):
                result = self.run_smoke(failure=failure)
                self.assertEqual(result.returncode, 0, result.stdout)
                self.assertIn("PASS bundled-postgres-process", result.stdout)

    def test_cleanup_failure_after_success_still_fails(self):
        result = self.run_smoke(stop_rc=9)
        self.assertEqual(result.returncode, 9, result.stdout)
        self.assertIn("cleanup stop rc=9", result.stdout)

    def test_python_snippets_and_tools_are_python_39_compatible(self):
        def check_source(label: str, src: str) -> None:
            tree = ast.parse(src, filename=label, feature_version=(3, 9))
            has_future = any(
                isinstance(n, ast.ImportFrom)
                and n.module == "__future__"
                and any(a.name == "annotations" for a in n.names)
                for n in tree.body
            )
            if has_future:
                return
            for node in ast.walk(tree):
                anns = []
                if isinstance(node, (ast.FunctionDef, ast.AsyncFunctionDef)):
                    if node.returns:
                        anns.append(node.returns)
                    args = list(node.args.posonlyargs) + list(node.args.args) + list(node.args.kwonlyargs)
                    if node.args.vararg:
                        args.append(node.args.vararg)
                    if node.args.kwarg:
                        args.append(node.args.kwarg)
                    anns.extend(a.annotation for a in args if a.annotation)
                elif isinstance(node, ast.AnnAssign):
                    anns.append(node.annotation)
                for ann in anns:
                    for sub in ast.walk(ann):
                        if isinstance(sub, ast.BinOp) and isinstance(sub.op, ast.BitOr):
                            self.fail(
                                f"{label}:{ann.lineno} uses PEP 604 '|' union type without "
                                "'from __future__ import annotations' (breaks Python 3.9)"
                            )

        smoke_text = SMOKE.read_text(encoding="utf-8")
        heredocs = re.findall(r"<<'PY'\r?\n(.*?)\r?\nPY", smoke_text, flags=re.DOTALL)
        self.assertTrue(heredocs, "Expected inline Python block in smoke-unix-package.sh")
        for idx, snippet in enumerate(heredocs):
            with self.subTest(snippet=idx):
                check_source(f"{SMOKE.name}#PY{idx}", snippet)

        for py_file in sorted(SMOKE.parent.glob("*.py")):
            with self.subTest(file=py_file.name):
                check_source(py_file.name, py_file.read_text(encoding="utf-8"))


if __name__ == "__main__":
    unittest.main()
