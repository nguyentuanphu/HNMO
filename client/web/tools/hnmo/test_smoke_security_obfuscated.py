#!/usr/bin/env python3
"""Unit tests for log-parsing helpers in smoke-security-obfuscated.py."""
from __future__ import annotations

import importlib.util
from pathlib import Path
import unittest

HERE = Path(__file__).resolve().parent
_SPEC = importlib.util.spec_from_file_location("smoke_security_obfuscated", HERE / "smoke-security-obfuscated.py")
smoke = importlib.util.module_from_spec(_SPEC)
assert _SPEC.loader is not None
_SPEC.loader.exec_module(smoke)


class SmokeLogParsingTests(unittest.TestCase):
    def test_ignores_millisecond_120_in_timestamps(self) -> None:
        log_txt = (
            "2026-12-18 04:53:19.120 +00:00 [INF] Creating host...\n"
            "2026-12-18 04:53:19.245 +00:00 [WRN] HNMO license: not valid for S6; capped at 10 players\n"
        )
        self.assertFalse(smoke.license_grants_cap(log_txt, 120))

    def test_matches_120_only_on_license_line_with_word_boundary(self) -> None:
        granted = "2026-12-18 04:53:19.005 +00:00 [INF] HNMO license: valid, max 120 players.\n"
        other_num = "2026-12-18 04:53:19.005 +00:00 [INF] HNMO license: valid, max 1200 players.\n"
        self.assertTrue(smoke.license_grants_cap(granted, 120))
        self.assertFalse(smoke.license_grants_cap(other_num, 120))


if __name__ == "__main__":
    unittest.main()
