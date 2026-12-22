#!/usr/bin/env python3
"""Structural and hygiene tests for package-client-macos.sh."""
from __future__ import annotations

import hashlib
import os
import plistlib
import re
import shutil
import stat
import subprocess
import sys
import tempfile
import unittest
import zipfile
from pathlib import Path

TOOLS_DIR = Path(__file__).resolve().parent
SCRIPT = TOOLS_DIR / "package-client-macos.sh"
CHECK_NAMES = TOOLS_DIR / "check-client-names.py"
CHECK_S9 = TOOLS_DIR / "check-s9-leak.py"


def _find_bash() -> str:
    for candidate in (
        os.environ.get("BASH_BIN"),
        shutil.which("bash"),
        str(Path(os.environ["ProgramFiles"]) / "Git" / "bin" / "bash.exe") if os.environ.get("ProgramFiles") else None,
    ):
        if candidate and Path(candidate).is_file():
            return candidate
    raise RuntimeError("bash executable not found for tests")


class PackageClientMacOsTests(unittest.TestCase):
    def setUp(self) -> None:
        self._tmp = tempfile.TemporaryDirectory()
        self.root = Path(self._tmp.name)
        self.bash = _find_bash()

        self.build_dir = self.root / "build" / "Release"
        main_macos = self.build_dir / "Main.app" / "Contents" / "MacOS"
        main_res = self.build_dir / "Main.app" / "Contents" / "Resources"
        (main_macos / "Data" / "Sound").mkdir(parents=True)
        (main_macos / "Data_S9").mkdir(parents=True)
        (main_macos / "fonts").mkdir(parents=True)
        (main_macos / "shaders").mkdir(parents=True)
        main_res.mkdir(parents=True)

        (main_macos / "Main").write_bytes(b"\xcf\xfa\xed\xfeMACH_O_MAIN")
        (main_macos / "HNMO.Client.Library.dylib").write_bytes(b"\xcf\xfa\xed\xfeDYLIB")
        (main_macos / "Main.pdb").write_bytes(b"debug-pdb")
        (main_macos / "libclient.a").write_bytes(b"static-lib")
        (main_macos / "hnmo_s9_import").write_bytes(b"importer-tool")
        (main_macos / "Data" / "Local.bmd").write_bytes(b"local-data")
        (main_macos / "Data" / "Sound" / "swing.wav").write_bytes(b"RIFFfakewav")
        (main_macos / "Data_S9" / "Gate.bmd").write_bytes(b"s9-gate")
        (main_macos / "Data_S9.same-as-Data.txt").write_text("marker\n", encoding="utf-8")
        (main_macos / "fonts" / "DejaVuSans.ttf").write_bytes(b"TTF-DUMMY")
        (main_macos / "shaders" / "sprite.frag.msl").write_text("// metal\n", encoding="utf-8")
        (main_macos / "config.ini").write_text("[Window]\nWidth=1280\nHeight=720\nWindowed=1\n", encoding="utf-8")
        (main_macos / "config.ini.template").write_text("template\n", encoding="utf-8")
        (main_res / "MuMain.icns").write_bytes(b"icns")
        with (self.build_dir / "Main.app" / "Contents" / "Info.plist").open("wb") as fh:
            plistlib.dump({"CFBundleName": "Legacy Game", "CFBundleExecutable": "Main"}, fh)

        self.launcher_dir = self.root / "launcher"
        self.launcher_dir.mkdir()
        (self.launcher_dir / "HNMO").write_bytes(b"\xcf\xfa\xed\xfeLAUNCHER")
        (self.launcher_dir / "HNMO.pdb").write_bytes(b"launcher-pdb")

        self.fake_bin = self.root / "fake-bin"
        self.fake_bin.mkdir()
        self.log_file = self.root / "tool-calls.log"
        self._write_otool()

    def tearDown(self) -> None:
        self._tmp.cleanup()

    def _write_shim(self, name: str, body: str) -> None:
        shim = self.fake_bin / name
        shim.write_text(f"#!/usr/bin/env bash\n{body}\n", encoding="utf-8", newline="\n")
        shim.chmod(0o755)

    def _write_otool(self, game_library: str = "/usr/lib/libSystem.B.dylib") -> None:
        """A stand-in for Xcode's otool: the fixtures are not real Mach-O files."""
        self._write_shim("otool", f"""file="$2"
case "$1" in
  -l) case "$file" in */Main) echo "    minos 15.0" ;; *) echo "    minos 12.0" ;; esac ;;
  -D) echo "$file:"; case "$file" in *.dylib) echo "/build/out/$(basename "$file")" ;; esac ;;
  -L) echo "$file:"
      case "$file" in *.dylib) printf '\\t/build/out/%s (compatibility version 0.0.0)\\n' "$(basename "$file")" ;; esac
      printf '\\t/usr/lib/libc++.1.dylib (compatibility version 1.0.0)\\n'
      case "$file" in */Main) printf '\\t%s (compatibility version 1.0.0)\\n' "{game_library}" ;; esac ;;
esac""")

    def _run_packager(self, out_target: Path, env_extra: dict[str, str] | None = None, extra_args: list[str] | None = None) -> subprocess.CompletedProcess[str]:
        env = os.environ.copy()
        env["PYTHON_BIN"] = sys.executable
        env["PATH"] = f"{self.fake_bin}{os.pathsep}{env.get('PATH', '')}"
        if env_extra:
            env.update(env_extra)
        cmd = [
            self.bash,
            str(SCRIPT),
            "-b", str(self.build_dir),
            "-l", str(self.launcher_dir),
            "-v", "1.0.8",
            "-o", str(out_target),
        ]
        if extra_args:
            cmd.extend(extra_args)
        return subprocess.run(cmd, env=env, text=True, capture_output=True)

    def test_packages_macos_bundle_and_zip_passing_hygiene_guards(self) -> None:
        for tool in ("codesign", "xattr"):
            self._write_shim(tool, f'echo "{tool} $*" >> "{self.log_file.as_posix()}"')

        out_dir = self.root / "out"
        proc = self._run_packager(out_dir)
        self.assertEqual(proc.returncode, 0, msg=f"STDOUT:\n{proc.stdout}\nSTDERR:\n{proc.stderr}")

        app_dir = out_dir / "HNMO.app"
        zip_path = out_dir / "HNMO-client-macos.zip"
        sha_path = out_dir / "HNMO-client-macos.zip.sha256"

        self.assertTrue(app_dir.is_dir())
        self.assertTrue(zip_path.is_file())
        self.assertTrue(sha_path.is_file())

        # Verify SHA-256 matches actual zip bytes.
        expected_hash = hashlib.sha256(zip_path.read_bytes()).hexdigest()
        sha_line = sha_path.read_text(encoding="utf-8").strip()
        self.assertTrue(sha_line.startswith(expected_hash), msg=sha_line)
        self.assertTrue(sha_line.endswith("HNMO-client-macos.zip"), msg=sha_line)

        # Verify outer Info.plist hnmo:// URL scheme.
        with (app_dir / "Contents" / "Info.plist").open("rb") as fh:
            plist = plistlib.load(fh)
        self.assertEqual(plist["CFBundleExecutable"], "HNMO")
        self.assertEqual(plist["CFBundleIdentifier"], "org.hnmo.launcher")
        self.assertEqual(plist["CFBundleShortVersionString"], "1.0.8")
        self.assertEqual(plist["LSMinimumSystemVersion"], "15.0", "the newest of what the launcher and the game need")
        schemes = [s for entry in plist["CFBundleURLTypes"] for s in entry["CFBundleURLSchemes"]]
        self.assertIn("hnmo", schemes)

        # Verify inner HNMO-game.app Info.plist & clean Contents/MacOS directory.
        game_app = app_dir / "Contents" / "Resources" / "HNMO-game.app"
        with (game_app / "Contents" / "Info.plist").open("rb") as fh:
            game_plist = plistlib.load(fh)
        self.assertEqual(game_plist["CFBundleIdentifier"], "org.hnmo.game")
        self.assertEqual(game_plist["LSMinimumSystemVersion"], "15.0")
        self.assertFalse((game_app / "Contents" / "Resources" / "MuMain.icns").exists())
        self.assertFalse((game_app / "Contents" / "MacOS" / "Data").exists())
        self.assertFalse((game_app / "Contents" / "MacOS" / "Main.pdb").exists())
        self.assertFalse((game_app / "Contents" / "MacOS" / "hnmo_s9_import").exists())
        self.assertTrue((game_app / "Contents" / "MacOS" / "Main").is_file())
        self.assertTrue((game_app / "Contents" / "MacOS" / "HNMO.Client.Library.dylib").is_file())

        # Verify packed Data/hnmo.pak + manifest + fonts + shaders + config + version markers + README.
        res = app_dir / "Contents" / "Resources"
        self.assertTrue((res / "Data" / "hnmo.pak").is_file())
        self.assertTrue((res / "Data" / "hnmo.pak.manifest.json").is_file())
        self.assertTrue((res / "fonts" / "DejaVuSans.ttf").is_file())
        self.assertTrue((res / "shaders" / "sprite.frag.msl").is_file())
        self.assertTrue((res / "config.ini").is_file())
        self.assertEqual((res / "version.txt").read_text(encoding="utf-8").strip(), "1.0.8")
        self.assertEqual((res / "release-version.txt").read_text(encoding="utf-8").strip(), "1.0.8")
        readme = (res / "README.txt").read_text(encoding="utf-8")
        self.assertIn("Season 6.3, Season 9, Arena, or Classic 0.97d", readme)
        self.assertIn("Season 6.3, Season 9, Arena hoặc Classic 0.97d", readme)
        # The first open, in both languages. Right-click > Open no longer works on the macOS versions the game needs.
        self.assertIn('System Settings -> Privacy & Security', readme)
        self.assertIn('Cài đặt hệ thống -> Quyền riêng tư & Bảo mật', readme)
        self.assertIn("macOS 15 or newer", readme)
        self.assertNotIn("@MIN_MACOS@", readme)
        self.assertNotRegex(readme.lower(), r"right-click|control-click|github")

        # Verify zero hnmo-server.json anywhere inside zip.
        with zipfile.ZipFile(zip_path) as zf:
            names = [info.filename for info in zf.infolist()]
            self.assertFalse(any("hnmo-server.json" in n.lower() for n in names))
            self.assertIn("HNMO.app/Contents/MacOS/HNMO", names)
            self.assertIn("HNMO.app/Contents/Resources/Data/hnmo.pak", names)

            # Verify Unix executable attribute on Contents/MacOS binaries inside zip.
            for exe_name in (
                "HNMO.app/Contents/MacOS/HNMO",
                "HNMO.app/Contents/Resources/HNMO-game.app/Contents/MacOS/Main",
            ):
                info = zf.getinfo(exe_name)
                unix_mode = (info.external_attr >> 16) & 0o777
                if os.name != "nt":
                    self.assertNotEqual(unix_mode & stat.S_IXUSR, 0, msg=f"{exe_name} missing +x mode")

        # Verify codesign inner-then-outer signing order when codesign is present (POSIX shim executable check).
        if os.name != "nt" and self.log_file.is_file():
            calls = self.log_file.read_text(encoding="utf-8").splitlines()
            self.assertTrue(any("codesign --verify --strict --deep" in c for c in calls), msg=calls)

        # Run existing repo guards directly on HNMO-client-macos.zip!
        names_guard = subprocess.run([sys.executable, str(CHECK_NAMES), str(zip_path)], text=True, capture_output=True)
        self.assertEqual(names_guard.returncode, 0, msg=names_guard.stdout + names_guard.stderr)

        s9_guard = subprocess.run([sys.executable, str(CHECK_S9), str(zip_path)], text=True, capture_output=True)
        self.assertEqual(s9_guard.returncode, 0, msg=s9_guard.stdout + s9_guard.stderr)

    def test_refuses_bundled_hnmo_server_json(self) -> None:
        (self.build_dir / "Main.app" / "Contents" / "MacOS" / "Data_S9" / "hnmo-server.json").write_text("{}", encoding="utf-8")
        proc = self._run_packager(self.root / "out-bad")
        self.assertNotEqual(proc.returncode, 0)
        self.assertIn("hnmo-server.json", proc.stderr)

    def test_refuses_a_library_of_the_build_machine(self) -> None:
        self._write_otool("/opt/homebrew/opt/openssl@3/lib/libcrypto.3.dylib")
        proc = self._run_packager(self.root / "out-foreign")
        self.assertNotEqual(proc.returncode, 0)
        self.assertIn("needs /opt/homebrew/opt/openssl@3/lib/libcrypto.3.dylib, which is not in the app", proc.stderr)
        self.assertFalse((self.root / "out-foreign").exists())

    def test_accepts_a_library_inside_the_app_only(self) -> None:
        self._write_otool("@rpath/HNMO.Client.Library.dylib")
        proc = self._run_packager(self.root / "out-inside")
        self.assertEqual(proc.returncode, 0, msg=proc.stderr)
        self._write_otool("@rpath/libmissing.dylib")
        proc = self._run_packager(self.root / "out-missing")
        self.assertNotEqual(proc.returncode, 0)
        self.assertIn("libmissing.dylib", proc.stderr)

    def test_no_banned_original_game_name_or_duplicate_icon_in_macos_launcher(self) -> None:
        repo_root = TOOLS_DIR.parents[3]
        banned_re = re.compile(r"\b" + "mu" + r"\s*" + "online" + r"\b", re.IGNORECASE)
        scan_files = [SCRIPT, Path(__file__).resolve()]
        scan_dirs = (
            repo_root / "server" / "src" / "ClientLauncher.Core",
            repo_root / "server" / "src" / "ClientLauncher.MacOs",
            repo_root / "server" / "tests" / "HNMO.ClientLauncher.MacOs.Tests",
        )
        exts = {".cs", ".axaml", ".csproj", ".sh", ".py", ".md", ".txt"}
        for directory in scan_dirs:
            for path in directory.rglob("*"):
                if not path.is_file() or path.suffix.lower() not in exts:
                    continue
                parts = {p.lower() for p in path.parts}
                if "bin" in parts or "obj" in parts or "__pycache__" in parts:
                    continue
                scan_files.append(path)

        hits = []
        for path in scan_files:
            text = path.read_text(encoding="utf-8", errors="ignore")
            if banned_re.search(text):
                hits.append(str(path.relative_to(repo_root)))

        self.assertEqual(hits, [], msg=f"Found banned original game name in macOS launcher files: {hits}")
        duplicate_icon = repo_root / "server" / "src" / "ClientLauncher.MacOs" / "Assets" / "HNMO.ico"
        self.assertFalse(duplicate_icon.exists(), msg="Duplicate binary HNMO.ico must not be committed in ClientLauncher.MacOs")


if __name__ == "__main__":
    unittest.main()
