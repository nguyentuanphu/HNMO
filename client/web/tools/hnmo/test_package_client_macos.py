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
        (main_macos / "Data_S9" / "Interface" / "GFx" / "fonts").mkdir(parents=True)
        (main_macos / "Data_S9" / "Interface" / "GFx" / "fonts" / "fonts_eng.swf").write_bytes(b"swf")
        (main_macos / "Data_S9" / "Interface" / "GFx" / "MainFrame.ozg").write_bytes(b"ozg")
        (main_macos / "Data_S9.same-as-Data.txt").write_text("marker\n", encoding="utf-8")
        (main_macos / "fonts" / "DejaVuSans.ttf").write_bytes(b"TTF-DUMMY")
        (main_macos / "fonts" / "DejaVuSans-LICENSE").write_text("DejaVu license\n", encoding="utf-8")
        (main_macos / "fonts" / "MuMapName-NOTICE").write_text("MapName notice\n", encoding="utf-8")
        (main_macos / "HNMOIcon.png").write_bytes(b"PNG-DUMMY")
        (main_macos / "shaders" / "sprite.frag.msl").write_text("// metal\n", encoding="utf-8")
        # CMake POST_BUILD runs SeedConfigIfMissing.cmake beside Main; package-client-macos.sh drops only this single file.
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
        self._write_lipo()

    def tearDown(self) -> None:
        self._tmp.cleanup()

    def _write_shim(self, name: str, body: str) -> None:
        shim = self.fake_bin / name
        with shim.open("w", encoding="utf-8", newline="\n") as fh:
            fh.write(f"#!/usr/bin/env bash\n{body}\n")
        shim.chmod(0o755)

    def _write_otool(
        self,
        game_library: str = "/usr/lib/libSystem.B.dylib",
        main_minos: str = "15.0",
        launcher_min_macosx: str = "12.0",
        dylib_minos: str = "13.0",
        fat_slices: bool = False,
    ) -> None:
        """A stand-in for Xcode's otool: the fixtures are not real Mach-O files."""
        if fat_slices:
            l_body = """case "$file" in
  */Main)
    printf 'Mach header\\n  cmd LC_BUILD_VERSION\\n    minos 14.0\\n'
    printf 'Mach header (architecture x86_64)\\n  cmd LC_BUILD_VERSION\\n    minos 15.2\\n' ;;
  *.dylib)
    printf '  cmd LC_BUILD_VERSION\\n    minos %s\\n' \"""" + dylib_minos + """\" ;;
  *)
    printf '  cmd LC_VERSION_MIN_MACOSX\\n  cmdsize 16\\n  version %s\\n' \"""" + launcher_min_macosx + """\" ;;
esac"""
        else:
            l_body = f"""case "$file" in
  */Main) printf '  cmd LC_BUILD_VERSION\\n    minos {main_minos}\\n' ;;
  *.dylib) printf '  cmd LC_BUILD_VERSION\\n    minos {dylib_minos}\\n' ;;
  *) printf '  cmd LC_VERSION_MIN_MACOSX\\n  cmdsize 16\\n  version {launcher_min_macosx}\\n' ;;
esac"""
        self._write_shim("otool", f"""file="$2"
case "$1" in
  -l)
{l_body} ;;
  -D) echo "$file:"; case "$file" in *.dylib) echo "/build/out/$(basename "$file")" ;; esac ;;
  -L) echo "$file:"
      case "$file" in *.dylib) printf '\\t/build/out/%s (compatibility version 0.0.0)\\n' "$(basename "$file")" ;; esac
      printf '\\t/usr/lib/libc++.1.dylib (compatibility version 1.0.0)\\n'
      case "$file" in */Main) printf '\\t%s (compatibility version 1.0.0)\\n' "{game_library}" ;; esac ;;
esac""")

    def _write_lipo(self, launcher_arch: str = "x86_64", game_arch: str = "x86_64", dylib_arch: str = "x86_64") -> None:
        self._write_shim("lipo", f"""if [ "$1" = "-archs" ]; then
  case "$2" in
    *.dylib) echo "{dylib_arch}" ;;
    */Main) echo "{game_arch}" ;;
    *) echo "{launcher_arch}" ;;
  esac
  exit 0
fi
exit 1""")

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
        zip_path = out_dir / "HNMO-client-macos-x64.zip"
        sha_path = out_dir / "HNMO-client-macos-x64.zip.sha256"

        self.assertTrue(app_dir.is_dir())
        self.assertTrue(zip_path.is_file())
        self.assertTrue(sha_path.is_file())

        # Verify SHA-256 matches actual zip bytes.
        expected_hash = hashlib.sha256(zip_path.read_bytes()).hexdigest()
        sha_line = sha_path.read_text(encoding="utf-8").strip()
        self.assertTrue(sha_line.startswith(expected_hash), msg=sha_line)
        self.assertTrue(sha_line.endswith("HNMO-client-macos-x64.zip"), msg=sha_line)

        # Verify outer Info.plist hnmo:// URL scheme.
        with (app_dir / "Contents" / "Info.plist").open("rb") as fh:
            plist = plistlib.load(fh)
        self.assertEqual(plist["CFBundleExecutable"], "HNMO")
        self.assertEqual(plist["CFBundleIdentifier"], "org.hnmo.launcher")
        self.assertEqual(plist["CFBundleShortVersionString"], "1.0.8")
        self.assertEqual(plist["LSMinimumSystemVersion"], "15.0", "the newest of what the launcher, game, and dylibs need")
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

        # Verify the data packs + manifest + licenses + shaders + version markers + README (no loose config.ini, fonts, or icons).
        res = app_dir / "Contents" / "Resources"
        packs = ["hnmo.pak", "hnmo-monster.pak", "hnmo-character.pak", "hnmo-map.pak", "hnmo-sound.pak", "hnmo-season9.pak"]
        self.assertEqual(sorted(p.name for p in (res / "Data").glob("*.pak")), sorted(packs))
        self.assertTrue((res / "Data" / "hnmo.pak.manifest.json").is_file())
        self.assertFalse((res / "fonts").exists())
        self.assertFalse((res / "Data_S9").exists(), "Season 9's files belong into their pack only")
        self.assertTrue((res / "licenses" / "DejaVuSans-LICENSE").is_file())
        self.assertTrue((res / "licenses" / "MuMapName-NOTICE").is_file())
        self.assertTrue((res / "shaders" / "sprite.frag.msl").is_file())
        self.assertFalse((res / "config.ini").exists())
        self.assertEqual((res / "version.txt").read_text(encoding="utf-8").strip(), "1.0.8")
        self.assertEqual((res / "release-version.txt").read_text(encoding="utf-8").strip(), "1.0.8")
        readme = (res / "README.txt").read_text(encoding="utf-8")
        self.assertIn("Season 6.3, Season 9, Arena, or Classic 0.97d", readme)
        self.assertIn("Season 6.3, Season 9, Arena hoặc Classic 0.97d", readme)
        self.assertIn("System Settings -> Privacy & Security", readme)
        self.assertIn("Cài đặt hệ thống -> Quyền riêng tư & Bảo mật", readme)
        self.assertIn("Intel Mac (x64)", readme)
        self.assertIn("macOS 15 or newer", readme)
        self.assertIn("outside HNMO.app", readme)
        self.assertIn("~/Library/Application Support/HNMO/logs/", readme)
        self.assertIn("~/Pictures/HNMO/", readme)
        self.assertIn("~/Library/Application Support/HNMO-client/", readme)
        self.assertIn('click "Done"', readme)
        self.assertIn('bấm "Xong" (Done)', readme)
        self.assertIn("password or Touch ID", readme)
        self.assertIn("mật khẩu hoặc Touch ID", readme)
        self.assertIn('"Vào game"', readme)
        self.assertNotIn("Chơi ngay", readme)
        self.assertIn("Hỗ trợ & Bảo trì", readme)
        self.assertIn("- Settings:", readme)
        self.assertNotIn("@MIN_MACOS@", readme)
        self.assertNotRegex(readme.lower(), r"right-click|control-click|github")

        # Verify fonts/dejavusans.ttf IS inside a pack and licences are NOT.
        import struct
        entry_struct = struct.Struct("<BBHQQQ32s")
        pak_keys = set()
        for pack_name in packs:
            pak_bytes = (res / "Data" / pack_name).read_bytes()
            _magic, _ver, count, pos = struct.unpack_from("<8sIIQ", pak_bytes, 0)
            for _ in range(count):
                layer, _flags, plen, _off, _csz, _rsz, _sha = entry_struct.unpack_from(pak_bytes, pos)
                pos += entry_struct.size
                pak_keys.add((layer, pak_bytes[pos : pos + plen].decode("utf-8")))
                pos += plen
        self.assertIn((0, "fonts/dejavusans.ttf"), pak_keys)
        self.assertIn((1, "data/gate.bmd"), pak_keys)
        self.assertIn((1, "data/interface/gfx/fonts/fonts_eng.swf"), pak_keys)
        self.assertFalse(any("license" in k or "notice" in k for _, k in pak_keys))

        # Verify zero hnmo-server.json, config.ini, loose fonts, or loose icons anywhere inside zip.
        with zipfile.ZipFile(zip_path) as zf:
            names = [info.filename for info in zf.infolist()]
            self.assertFalse(any("hnmo-server.json" in n.lower() for n in names))
            self.assertFalse(any(n.lower().endswith("/config.ini") or n.lower() == "config.ini" for n in names))
            self.assertFalse(any("/fonts/" in n.lower() or n.lower().endswith((".ttf", ".otf")) for n in names))
            self.assertFalse(any(Path(n).name.lower() in ("hnmoicon.png", "hnmo.ico") for n in names))
            self.assertIn("HNMO.app/Contents/MacOS/HNMO", names)
            self.assertIn("HNMO.app/Contents/Resources/Data/hnmo.pak", names)
            self.assertIn("HNMO.app/Contents/Resources/licenses/DejaVuSans-LICENSE", names)

            # Verify Unix executable attribute on Contents/MacOS binaries inside zip.
            for exe_name in (
                "HNMO.app/Contents/MacOS/HNMO",
                "HNMO.app/Contents/Resources/HNMO-game.app/Contents/MacOS/Main",
            ):
                info = zf.getinfo(exe_name)
                unix_mode = (info.external_attr >> 16) & 0o777
                if os.name != "nt":
                    self.assertNotEqual(unix_mode & stat.S_IXUSR, 0, msg=f"{exe_name} missing +x mode")

        # Verify inside-out ad-hoc codesign (NO --deep on signing; --deep only on --verify).
        if os.name != "nt" and self.log_file.is_file():
            calls = self.log_file.read_text(encoding="utf-8").splitlines()
            sign_calls = [c for c in calls if c.startswith("codesign --force --sign -")]
            self.assertTrue(sign_calls, msg=calls)
            self.assertFalse(any("--deep" in c for c in sign_calls), msg=sign_calls)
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

    def test_refuses_bundled_updates_and_runtime_state(self) -> None:
        for rel_dir in ("updates", "save", "logs"):
            target = self.build_dir / "Main.app" / "Contents" / "Resources" / rel_dir
            target.mkdir(parents=True, exist_ok=True)
            (target / "stale.txt").write_text("x", encoding="utf-8")
            proc = self._run_packager(self.root / f"out-bad-{rel_dir}")
            self.assertNotEqual(proc.returncode, 0, msg=rel_dir)
            shutil.rmtree(target)
        upd = self.build_dir / "Main.app" / "Contents" / "Resources" / "patch.update"
        upd.write_text("x", encoding="utf-8")
        proc = self._run_packager(self.root / "out-bad-update-file")
        self.assertNotEqual(proc.returncode, 0)
        self.assertIn("updates", proc.stderr)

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

    def test_min_macos_covers_dylib_fat_slices_and_legacy_version_min_macosx(self) -> None:
        self._write_otool(main_minos="13.0", dylib_minos="15.4", launcher_min_macosx="14.0")
        out_dylib = self.root / "out-min-dylib"
        proc = self._run_packager(out_dylib)
        self.assertEqual(proc.returncode, 0, msg=proc.stderr)
        with (out_dylib / "HNMO.app" / "Contents" / "Info.plist").open("rb") as fh:
            self.assertEqual(plistlib.load(fh)["LSMinimumSystemVersion"], "15.4")

        self._write_otool(fat_slices=True, dylib_minos="14.0", launcher_min_macosx="13.0")
        out_fat = self.root / "out-min-fat"
        proc = self._run_packager(out_fat)
        self.assertEqual(proc.returncode, 0, msg=proc.stderr)
        with (out_fat / "HNMO.app" / "Contents" / "Info.plist").open("rb") as fh:
            self.assertEqual(plistlib.load(fh)["LSMinimumSystemVersion"], "15.2")

        self._write_otool(main_minos="12.0", dylib_minos="12.0", launcher_min_macosx="14.5")
        out_legacy = self.root / "out-min-legacy"
        proc = self._run_packager(out_legacy)
        self.assertEqual(proc.returncode, 0, msg=proc.stderr)
        with (out_legacy / "HNMO.app" / "Contents" / "Info.plist").open("rb") as fh:
            self.assertEqual(plistlib.load(fh)["LSMinimumSystemVersion"], "14.5")

    def test_arm64_arch_names_zip_and_rejects_mismatched_arches(self) -> None:
        self._write_lipo(launcher_arch="arm64", game_arch="arm64", dylib_arch="arm64")
        out_arm = self.root / "out-arm64"
        proc = self._run_packager(out_arm, extra_args=["-a", "arm64"])
        self.assertEqual(proc.returncode, 0, msg=proc.stderr)
        self.assertTrue((out_arm / "HNMO-client-macos-arm64.zip").is_file())
        readme = (out_arm / "HNMO.app" / "Contents" / "Resources" / "README.txt").read_text(encoding="utf-8")
        self.assertIn("Apple silicon", readme)

        proc_req_mismatch = self._run_packager(self.root / "out-req-bad", extra_args=["-a", "x64"])
        self.assertNotEqual(proc_req_mismatch.returncode, 0)
        self.assertIn("does not match binary arch", proc_req_mismatch.stderr)

        self._write_lipo(launcher_arch="x86_64", game_arch="arm64", dylib_arch="arm64")
        proc_mix = self._run_packager(self.root / "out-mix")
        self.assertNotEqual(proc_mix.returncode, 0)
        self.assertIn("Architecture mismatch", proc_mix.stderr)

    def test_non_single_file_launcher_stages_dlls_in_resources_with_wrapper(self) -> None:
        (self.launcher_dir / "HNMO.dll").write_bytes(b"managed-dll")
        (self.launcher_dir / "HNMO.deps.json").write_text("{}", encoding="utf-8")
        (self.launcher_dir / "HNMO.runtimeconfig.json").write_text("{}", encoding="utf-8")
        out_dir = self.root / "out-nonsingle"
        proc = self._run_packager(out_dir)
        self.assertEqual(proc.returncode, 0, msg=proc.stderr)
        contents = out_dir / "HNMO.app" / "Contents"
        self.assertFalse((contents / "MacOS" / "HNMO.dll").exists())
        self.assertFalse((contents / "MacOS" / "HNMO.deps.json").exists())
        self.assertFalse((contents / "MacOS" / "HNMO.runtimeconfig.json").exists())
        self.assertTrue((contents / "Resources" / "launcher" / "HNMO").is_file())
        self.assertTrue((contents / "Resources" / "launcher" / "HNMO.dll").is_file())
        self.assertTrue((contents / "Resources" / "launcher" / "HNMO.deps.json").is_file())
        self.assertTrue((contents / "Resources" / "launcher" / "HNMO.runtimeconfig.json").is_file())
        wrapper = (contents / "MacOS" / "HNMO").read_text(encoding="utf-8")
        self.assertIn("Resources/launcher/HNMO", wrapper)

    def test_leak_scanner_checks_all_drive_letters_and_inner_plist(self) -> None:
        inner_plist = self.build_dir / "Main.app" / "Contents" / "Info.plist"
        with inner_plist.open("wb") as fh:
            fake_drive_path = "E" + ":" + "\\" + "builds" + "\\" + "hnmo"
            plistlib.dump({"CFBundleName": "Legacy Game", "CFBundleExecutable": "Main", "CustomPath": fake_drive_path}, fh)
        proc = self._run_packager(self.root / "out-leak-drive")
        self.assertNotEqual(proc.returncode, 0)
        self.assertIn("Local path leak", proc.stderr)
        with inner_plist.open("wb") as fh:
            plistlib.dump({"CFBundleName": "Legacy Game", "CFBundleExecutable": "Main", "Homepage": "https://hnmo.au/play"}, fh)
        proc_ok = self._run_packager(self.root / "out-url-ok")
        self.assertEqual(proc_ok.returncode, 0, msg=proc_ok.stderr)

    def test_refuses_bundled_config_ini(self) -> None:
        (self.build_dir / "Main.app" / "Contents" / "Resources" / "config.ini").write_text("[Window]\nWidth=1024\n", encoding="utf-8")
        proc = self._run_packager(self.root / "out-bad-config")
        self.assertNotEqual(proc.returncode, 0)
        self.assertIn("config.ini", proc.stderr)

    def test_refuses_config_ini_in_data_before_packing(self) -> None:
        (self.build_dir / "Main.app" / "Contents" / "MacOS" / "Data" / "config.ini").write_text("[LOGIN]\nID=x\n", encoding="utf-8")
        out_dir = self.root / "out-bad-data-config"
        proc = self._run_packager(out_dir)
        self.assertNotEqual(proc.returncode, 0)
        self.assertIn("must not exist in Data/", proc.stderr)
        self.assertFalse((out_dir / "HNMO.app" / "Contents" / "Resources" / "Data" / "hnmo.pak").exists())

    def test_refuses_config_ini_in_data_s9_before_packing(self) -> None:
        (self.build_dir / "Main.app" / "Contents" / "MacOS" / "Data_S9" / "config.ini").write_text("[LOGIN]\nPW=y\n", encoding="utf-8")
        out_dir = self.root / "out-bad-s9-config"
        proc = self._run_packager(out_dir)
        self.assertNotEqual(proc.returncode, 0)
        self.assertIn("must not exist in Data/", proc.stderr)
        self.assertFalse((out_dir / "HNMO.app" / "Contents" / "Resources" / "Data" / "hnmo.pak").exists())

    def test_refuses_config_ini_in_contents_macos_subtree(self) -> None:
        sub = self.build_dir / "Main.app" / "Contents" / "MacOS" / "nested"
        sub.mkdir(parents=True)
        (sub / "config.ini").write_text("[Window]\nWidth=1280\n", encoding="utf-8")
        out_dir = self.root / "out-bad-macos-sub-config"
        proc = self._run_packager(out_dir)
        self.assertNotEqual(proc.returncode, 0)
        self.assertIn("Contents/MacOS/", proc.stderr)
        self.assertFalse((out_dir / "HNMO.app").exists())

    def test_refuses_client_ini_in_contents_macos(self) -> None:
        (self.build_dir / "Main.app" / "Contents" / "MacOS" / "client.ini").write_text("[Window]\nWidth=1280\n", encoding="utf-8")
        out_dir = self.root / "out-bad-macos-client-ini"
        proc = self._run_packager(out_dir)
        self.assertNotEqual(proc.returncode, 0)
        self.assertIn("client.ini", proc.stderr)
        self.assertFalse((out_dir / "HNMO.app").exists())

    def test_refuses_client_ini_in_data_before_packing(self) -> None:
        (self.build_dir / "Main.app" / "Contents" / "MacOS" / "Data" / "client.ini").write_text("[LOGIN]\nID=x\n", encoding="utf-8")
        out_dir = self.root / "out-bad-data-client-ini"
        proc = self._run_packager(out_dir)
        self.assertNotEqual(proc.returncode, 0)
        self.assertIn("must not exist in Data/", proc.stderr)
        self.assertFalse((out_dir / "HNMO.app" / "Contents" / "Resources" / "Data" / "hnmo.pak").exists())

    def test_refuses_missing_font_licenses(self) -> None:
        fonts_dir = self.build_dir / "Main.app" / "Contents" / "MacOS" / "fonts"
        (fonts_dir / "DejaVuSans-LICENSE").unlink()
        (fonts_dir / "MuMapName-NOTICE").unlink()
        proc = self._run_packager(self.root / "out-no-licenses")
        self.assertNotEqual(proc.returncode, 0)
        self.assertIn("licenses", proc.stderr.lower())

    def test_refuses_missing_fonts_dir_without_repo_fallback(self) -> None:
        # Stage the script outside the repo checkout so REPO_ROOT/client/src/bin/fonts does not mask missing FONT_SRC.
        isolated_tools = self.root / "isolated" / "client" / "web" / "tools" / "hnmo"
        isolated_tools.mkdir(parents=True)
        shutil.copy2(SCRIPT, isolated_tools / SCRIPT.name)
        shutil.copy2(TOOLS_DIR / "pack-client-data.py", isolated_tools / "pack-client-data.py")
        shutil.rmtree(self.build_dir / "Main.app" / "Contents" / "MacOS" / "fonts")

        env = os.environ.copy()
        env["PYTHON_BIN"] = sys.executable
        proc = subprocess.run(
            [
                self.bash,
                str(isolated_tools / SCRIPT.name),
                "-b", str(self.build_dir),
                "-l", str(self.launcher_dir),
                "-v", "1.0.8",
                "-o", str(self.root / "out-no-fonts"),
            ],
            env=env,
            text=True,
            capture_output=True,
        )
        self.assertNotEqual(proc.returncode, 0)
        self.assertIn("fonts/", proc.stderr)

    def test_preserves_nested_license_paths_and_excludes_cjk_from_pyftsubset(self) -> None:
        fonts_dir = self.build_dir / "Main.app" / "Contents" / "MacOS" / "fonts"
        (fonts_dir / "subA").mkdir()
        (fonts_dir / "subB").mkdir()
        (fonts_dir / "subA" / "OFL.txt").write_text("license A\n", encoding="utf-8")
        (fonts_dir / "subB" / "OFL.txt").write_text("license B\n", encoding="utf-8")
        for cjk_font in (
            "NanumGothic-Regular.ttf",
            "NotoSansJP-Regular.otf",
            "NotoSansSC-Regular.otf",
            "NotoSansTC-Regular.otf",
        ):
            (fonts_dir / cjk_font).write_bytes(b"CJK-FONT")

        subset_log = self.root / "pyftsubset.log"
        shim = self.fake_bin / "pyftsubset"
        shim.write_text(
            "#!/usr/bin/env bash\n"
            f"echo \"$1\" >> \"{subset_log.as_posix()}\"\n"
            "for arg in \"$@\"; do\n"
            "  case \"$arg\" in\n"
            "    --output-file=*) cp \"$1\" \"${arg#--output-file=}\" ;;\n"
            "  esac\n"
            "done\n",
            encoding="utf-8",
        )
        shim.chmod(0o755)
        for tool in ("codesign", "xattr"):
            tshim = self.fake_bin / tool
            tshim.write_text("#!/usr/bin/env bash\nexit 0\n", encoding="utf-8")
            tshim.chmod(0o755)

        out_dir = self.root / "out-licenses-cjk"
        sep = ";" if os.name == "nt" else ":"
        proc = self._run_packager(out_dir, env_extra={"PATH": f"{self.fake_bin}{sep}{os.environ.get('PATH', '')}"})
        self.assertEqual(proc.returncode, 0, msg=f"STDOUT:\n{proc.stdout}\nSTDERR:\n{proc.stderr}")

        res = out_dir / "HNMO.app" / "Contents" / "Resources"
        self.assertEqual((res / "licenses" / "subA" / "OFL.txt").read_text(encoding="utf-8"), "license A\n")
        self.assertEqual((res / "licenses" / "subB" / "OFL.txt").read_text(encoding="utf-8"), "license B\n")

        if subset_log.is_file():
            subset_calls = [Path(line.strip()).name for line in subset_log.read_text(encoding="utf-8").splitlines() if line.strip()]
            self.assertIn("DejaVuSans.ttf", subset_calls)
            for cjk_font in (
                "NanumGothic-Regular.ttf",
                "NotoSansJP-Regular.otf",
                "NotoSansSC-Regular.otf",
                "NotoSansTC-Regular.otf",
            ):
                self.assertNotIn(cjk_font, subset_calls)
        else:
            self.fail("Expected pyftsubset shim to be invoked for DejaVuSans.ttf")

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
