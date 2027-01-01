#!/usr/bin/env python3
"""Tests for the Windows one-touch installer script and Inno Setup definition (Row 97)."""

from __future__ import annotations

import os
import shutil
import subprocess
import tempfile
import unittest
from pathlib import Path

WIN_DIR = Path(__file__).resolve().parent
SCRIPT = WIN_DIR / "build-windows-installer.ps1"
ISS = WIN_DIR / "hnmo-server.iss"


class WindowsInstallerTests(unittest.TestCase):
    def test_iss_enforces_one_touch_and_preserves_host_data(self) -> None:
        text = ISS.read_text(encoding="utf-8")
        self.assertIn("PrivilegesRequired=lowest", text)
        self.assertIn("OutputBaseFilename=HNMO-Server-Setup", text)
        self.assertIn('Source: "{#SourceDir}\\HNMO Server.exe"', text)
        self.assertIn('Source: "{#SourceDir}\\HNMO Server.dll"', text)
        self.assertIn('Source: "{#SourceDir}\\HNMO Server.runtimeconfig.json"', text)
        self.assertIn('Source: "{#SourceDir}\\HNMO Server.deps.json"', text)
        self.assertIn('Source: "{#SourceDir}\\app\\*"', text)
        self.assertIn("CurUninstallStepChanged", text)
        self.assertNotIn("DelTree", text)
        self.assertIn("MB_OK", text)
        self.assertIn("Your server saves and database were kept and were not deleted:", text)
        self.assertIn("Do not install HNMO Server inside the HNMO Desktop Client folder", text)
        self.assertIn("Tạo biểu tượng trên màn hình nền", text)
        self.assertIn("Cho phép kết nối LAN / trực tiếp", text)
        self.assertIn("Khởi động HNMO Server ngay", text)
        self.assertIn("Không cài đặt HNMO Server bên trong thư mục HNMO Desktop Client", text)
        self.assertIn("Dữ liệu lưu và cơ sở dữ liệu server của bạn đã được giữ lại và không bị xóa:", text)

    def test_script_rejects_incomplete_source_dir(self) -> None:
        tmp = Path(tempfile.mkdtemp(prefix="hnmo-win-inst-bad-"))
        try:
            out = tmp / "out"
            res = subprocess.run(
                [
                    "powershell",
                    "-NoProfile",
                    "-ExecutionPolicy",
                    "Bypass",
                    "-File",
                    str(SCRIPT),
                    "-SourceDir",
                    str(tmp),
                    "-OutDir",
                    str(out),
                    "-DryRun",
                ],
                capture_output=True,
                text=True,
            )
            self.assertNotEqual(res.returncode, 0)
            self.assertIn("SourceDir must contain", res.stderr + res.stdout)
        finally:
            shutil.rmtree(tmp, ignore_errors=True)

    def test_script_rejects_missing_launcher_sidecar(self) -> None:
        tmp = Path(tempfile.mkdtemp(prefix="hnmo-win-inst-sidecar-"))
        try:
            src = tmp / "HNMO-win-x64"
            (src / "app").mkdir(parents=True)
            (src / "HNMO Server.exe").write_bytes(b"stub")
            (src / "HNMO Server.dll").write_bytes(b"dll")
            (src / "HNMO Server.runtimeconfig.json").write_text("{}", encoding="utf-8")
            # Intentionally omit HNMO Server.deps.json
            out = tmp / "out"
            res = subprocess.run(
                [
                    "powershell",
                    "-NoProfile",
                    "-ExecutionPolicy",
                    "Bypass",
                    "-File",
                    str(SCRIPT),
                    "-SourceDir",
                    str(src),
                    "-OutDir",
                    str(out),
                    "-DryRun",
                ],
                capture_output=True,
                text=True,
            )
            self.assertNotEqual(res.returncode, 0)
            self.assertIn("HNMO Server.deps.json", res.stderr + res.stdout)
        finally:
            shutil.rmtree(tmp, ignore_errors=True)

    def test_script_dry_run_and_mock_iscc_produce_setup_exe(self) -> None:
        tmp = Path(tempfile.mkdtemp(prefix="hnmo-win-inst-ok-"))
        try:
            src = tmp / "HNMO-win-x64"
            (src / "app").mkdir(parents=True)
            (src / "HNMO Server.exe").write_bytes(b"stub")
            (src / "HNMO Server.dll").write_bytes(b"dll")
            (src / "HNMO Server.runtimeconfig.json").write_text("{}", encoding="utf-8")
            (src / "HNMO Server.deps.json").write_text("{}", encoding="utf-8")
            out = tmp / "dist"

            dry = subprocess.run(
                [
                    "powershell",
                    "-NoProfile",
                    "-ExecutionPolicy",
                    "Bypass",
                    "-File",
                    str(SCRIPT),
                    "-SourceDir",
                    str(src),
                    "-OutDir",
                    str(out),
                    "-Version",
                    "1.1.0",
                    "-DryRun",
                ],
                capture_output=True,
                text=True,
            )
            self.assertEqual(dry.returncode, 0, dry.stdout + dry.stderr)
            self.assertIn("/DAppVersion=1.1.0", dry.stdout)
            self.assertIn("/DSourceDir=", dry.stdout)
            self.assertIn("/DOutputDir=", dry.stdout)

            mock_iscc = tmp / "mock-iscc.cmd"
            mock_iscc.write_text(
                "@echo off\r\n"
                "echo MOCK-ISCC %*\r\n"
                f'type nul > "{out / "HNMO-Server-Setup.exe"}"\r\n',
                encoding="utf-8",
            )
            env = dict(os.environ, HNMO_ISCC_PATH=str(mock_iscc))
            real = subprocess.run(
                [
                    "powershell",
                    "-NoProfile",
                    "-ExecutionPolicy",
                    "Bypass",
                    "-File",
                    str(SCRIPT),
                    "-SourceDir",
                    str(src),
                    "-OutDir",
                    str(out),
                    "-Version",
                    "1.1.0",
                ],
                env=env,
                capture_output=True,
                text=True,
            )
            self.assertEqual(real.returncode, 0, real.stdout + real.stderr)
            self.assertTrue((out / "HNMO-Server-Setup.exe").is_file())
            self.assertIn("Created", real.stdout)
        finally:
            shutil.rmtree(tmp, ignore_errors=True)


if __name__ == "__main__":
    unittest.main()
