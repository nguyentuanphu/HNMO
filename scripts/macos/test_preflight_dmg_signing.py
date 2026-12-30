#!/usr/bin/env python3
import unittest
from importlib.machinery import SourceFileLoader
from pathlib import Path

MOD = SourceFileLoader(
    "preflight_dmg_signing",
    str(Path(__file__).with_name("preflight-dmg-signing.py")),
).load_module()

VALID_PLIST = """<?xml version="1.0" encoding="UTF-8"?>
<plist version="1.0">
<dict>
  <key>com.apple.security.network.client</key>
  <true/>
</dict>
</plist>
"""


class PreflightDmgSigningTests(unittest.TestCase):
    def _valid(self, arch: str = "arm64") -> object:
        return MOD.MacOsPreflightInput(
            version="1.1.1",
            arch=arch,
            bundle_name="HNMO Launcher",
            high_resolution_capable=True,
            entitlements_plist_xml=VALID_PLIST,
            signing_order=("dylib", "framework", "HNMO.app", "HNMO Launcher.app", "dmg"),
            uses_runtime_and_timestamp=True,
            r2_object_path=f"releases/1.1.1/macos/HNMO-1.1.1-macos-{arch}.dmg",
            existing_r2_paths=frozenset(),
            ui_strings=("HenryN Mu Online", "Kết nối trực tiếp máy chủ"),
        )

    def test_valid_dual_arch_passes(self) -> None:
        for arch in ("arm64", "x64"):
            res = MOD.validate_preflight(self._valid(arch))
            self.assertTrue(res.ok, res.errors)

    def test_rejects_forbidden_entitlements_and_bad_bundle_name(self) -> None:
        bad_plist = """<?xml version="1.0" encoding="UTF-8"?>
<plist version="1.0">
<dict>
  <key>com.apple.security.network.client</key><true/>
  <key>com.apple.security.get-task-allow</key><true/>
  <key>com.apple.security.cs.disable-library-validation</key><true/>
</dict>
</plist>
"""
        bad = MOD.MacOsPreflightInput(
            version="1.1.1",
            arch="arm64",
            bundle_name="Avalonia Application",
            high_resolution_capable=True,
            entitlements_plist_xml=bad_plist,
            signing_order=("dmg", "HNMO Launcher.app"),
            uses_runtime_and_timestamp=False,
            r2_object_path="releases/1.1.1/macos/HNMO-1.1.1-macos-arm64.dmg",
            existing_r2_paths=frozenset({"releases/1.1.1/macos/HNMO-1.1.1-macos-arm64.dmg"}),
            ui_strings=("https://" + "git" + "hub.com/example/repo",),
        )
        res = MOD.validate_preflight(bad)
        self.assertFalse(res.ok)
        joined = "\n".join(res.errors)
        self.assertIn("get-task-allow", joined)
        self.assertIn("disable-library-validation", joined)
        self.assertIn("HNMO Launcher", joined)
        self.assertIn("inside-out", joined)
        self.assertIn("Write-once R2", joined)
        self.assertIn("GitHub", joined)


if __name__ == "__main__":
    unittest.main()
