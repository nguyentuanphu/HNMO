#!/usr/bin/env python3
"""Unit tests for check_similarity.py (HNMO Core similarity gate)."""

from __future__ import annotations

import json
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest

TOOL_DIR = Path(__file__).resolve().parent
SCRIPT_PATH = TOOL_DIR / "check_similarity.py"
if str(TOOL_DIR) not in sys.path:
    sys.path.insert(0, str(TOOL_DIR))

import check_similarity  # noqa: E402


def _write_text(path: Path, text: str) -> Path:
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(text, encoding="utf-8", newline="\n")
    return path


def _run_cli(*args: str, cwd: Path | None = None) -> subprocess.CompletedProcess[str]:
    return subprocess.run(
        [sys.executable, str(SCRIPT_PATH), *args],
        cwd=str(cwd) if cwd else None,
        capture_output=True,
        text=True,
        encoding="utf-8",
        check=False,
    )


def _git(repo: Path, *args: str) -> None:
    proc = subprocess.run(
        ["git", "-C", str(repo), *args],
        capture_output=True,
        text=True,
        encoding="utf-8",
        check=False,
    )
    if proc.returncode != 0:
        raise AssertionError(f"git {' '.join(args)} failed: {proc.stderr or proc.stdout}")


def _make_clean_lines(prefix: str, count: int) -> list[str]:
    return [f"var {prefix}_{idx:02d} = ComputeOriginalValue({idx}, {idx + 7});" for idx in range(count)]


def _make_upstream_lines(prefix: str, count: int) -> list[str]:
    return [f"var {prefix}_{idx:02d} = EvaluateUpstreamFormula({idx} * 3);" for idx in range(count)]


class SimilarityGateTests(unittest.TestCase):
    def setUp(self) -> None:
        self._tmp = tempfile.TemporaryDirectory()
        self.root = Path(self._tmp.name)
        self.upstream = self.root / "upstream-src"
        self.repo = self.root / "repo"
        self.core = self.repo / "server" / "src" / "Core"
        self.upstream.mkdir(parents=True)
        self.repo.mkdir(parents=True)

        _write_text(
            self.upstream / "src" / "GameLogic" / "Calculator.cs",
            "\n".join(
                [
                    "using System;",
                    "using System.Collections.Generic;",
                    "namespace Upstream.GameLogic;",
                    "public class Calculator",
                    "{",
                    *[f"    {line}" for line in _make_upstream_lines("up", 25)],
                    "    [Guid(\"11111111-2222-3333-4444-555555555555\")]",
                    "    [Table(\"AccountCharacters\")]",
                    "    public byte[] PacketPayloadBuffer { get; set; }",
                    "    public int StrengthStatColumnValue { get; set; }",
                    "}",
                ]
            )
            + "\n",
        )
        _write_text(
            self.upstream / "src" / "GameLogic" / "Schema.sql",
            "\n".join(
                [
                    "-- Upstream SQL comment line that should be ignored",
                    "/* Block comment SQL header line ignored */",
                    "CREATE TABLE AccountCharacters (Id UNIQUEIDENTIFIER NOT NULL);",
                ]
            )
            + "\n",
        )

    def tearDown(self) -> None:
        self._tmp.cleanup()

    def test_empty_or_missing_core_dir_passes(self) -> None:
        json_out = self.root / "reports" / "empty.json"
        # Missing server/src/Core directory.
        proc = _run_cli(
            "--target-dir",
            str(self.core),
            "--upstream-dir",
            str(self.upstream),
            "--repo-root",
            str(self.repo),
            "--json-out",
            str(json_out),
        )
        self.assertEqual(proc.returncode, 0, proc.stderr + proc.stdout)
        self.assertIn("SKIPPED_EMPTY", proc.stdout)
        report = json.loads(json_out.read_text(encoding="utf-8"))
        self.assertEqual(report["status"], "skipped_empty")
        self.assertEqual(report["summary"]["scanned_files"], 0)
        self.assertEqual(report["target_dir"], "server/src/Core")

        # Existing empty directory with only non-source files (.md, .csproj).
        _write_text(self.core / "README.md", "Some docs\n")
        _write_text(
            self.core / "HNMO.Core.csproj",
            "<Project Sdk=\"Microsoft.NET.Sdk\">\n"
            "  <PropertyGroup>\n"
            "    <TargetFramework>net10.0</TargetFramework>\n"
            "  </PropertyGroup>\n"
            "</Project>\n",
        )
        proc2 = _run_cli(
            "--target-dir",
            str(self.core),
            "--upstream-dir",
            str(self.upstream),
            "--repo-root",
            str(self.repo),
        )
        self.assertEqual(proc2.returncode, 0, proc2.stderr + proc2.stdout)
        self.assertIn("No eligible source files", proc2.stdout)

    def test_clean_original_file_passes(self) -> None:
        _write_text(
            self.core / "DamageModel.cs",
            "\n".join(
                [
                    "using System;",
                    "namespace HNMO.Core.Combat;",
                    "public sealed class DamageModel",
                    "{",
                    "    public int Compute()",
                    "    {",
                    *[f"        {line}" for line in _make_clean_lines("orig", 15)],
                    "        return orig_00;",
                    "    }",
                    "}",
                ]
            )
            + "\n",
        )
        json_out = self.root / "clean.json"
        proc = _run_cli(
            "--target-dir",
            str(self.core),
            "--upstream-dir",
            str(self.upstream),
            "--repo-root",
            str(self.repo),
            "--json-out",
            str(json_out),
        )
        self.assertEqual(proc.returncode, 0, proc.stderr + proc.stdout)
        report = json.loads(json_out.read_text(encoding="utf-8"))
        self.assertEqual(report["status"], "pass")
        self.assertEqual(report["summary"]["matched_lines"], 0)
        self.assertEqual(report["summary"]["pr_verbatim_ratio"], 0.0)
        self.assertEqual(report["files"][0]["path"], "server/src/Core/DamageModel.cs")

    def test_copied_file_over_30_percent_fails(self) -> None:
        # 4 copied lines + 6 original lines = 4/10 (40% > 30%).
        copied = _make_upstream_lines("up", 4)
        original = _make_clean_lines("clean", 6)
        _write_text(
            self.core / "CopiedCalc.cs",
            "\n".join(["public sealed class CopiedCalc", "{", *copied, *original, "}"]) + "\n",
        )
        json_out = self.root / "copied.json"
        proc = _run_cli(
            "--target-dir",
            str(self.core),
            "--upstream-dir",
            str(self.upstream),
            "--repo-root",
            str(self.repo),
            "--json-out",
            str(json_out),
        )
        self.assertEqual(proc.returncode, 1, proc.stderr + proc.stdout)
        report = json.loads(json_out.read_text(encoding="utf-8"))
        self.assertEqual(report["status"], "fail")
        self.assertEqual(report["summary"]["failing_files"], 1)
        self.assertTrue(report["files"][0]["exceeds_file_threshold"])
        self.assertEqual(
            report["files"][0]["sample_matches"][0]["upstream_path"],
            "src/GameLogic/Calculator.cs",
        )
        self.assertIn("exceeds limit 30.00%", "\n".join(report["failures"]))

    def test_whitespace_and_indentation_normalization_catches_copies(self) -> None:
        # Re-indented with tabs/double spaces and CRLF line endings.
        lines = [
            "var   up_00   =   EvaluateUpstreamFormula(0   *   3);",
            "var up_01 = EvaluateUpstreamFormula(1 * 3);",
            "var up_02 = EvaluateUpstreamFormula(2 * 3);",
            "var up_03 = EvaluateUpstreamFormula(3 * 3);",
        ]
        lines = [line.replace(" ", "  ") for line in lines]
        raw = "\r\n".join(lines + _make_clean_lines("ok", 6)) + "\r\n"
        (self.core / "Reformatted.cs").parent.mkdir(parents=True, exist_ok=True)
        (self.core / "Reformatted.cs").write_bytes(raw.encode("utf-8"))
        proc = _run_cli(
            "--target-dir",
            str(self.core),
            "--upstream-dir",
            str(self.upstream),
            "--repo-root",
            str(self.repo),
        )
        self.assertEqual(proc.returncode, 1, proc.stderr + proc.stdout)
        self.assertIn("Reformatted.cs", proc.stdout)

    def test_pr_verbatim_over_5_percent_across_multiple_files_fails(self) -> None:
        # Each file has 10% copied (<= 30% per-file), aggregate is 10% (> 5% PR limit).
        # 2 copied + 18 clean per file across 2 files = 4/40 = 10%.
        _write_text(
            self.core / "PartA.cs",
            "\n".join([*_make_upstream_lines("up", 2), *_make_clean_lines("a", 18)]) + "\n",
        )
        _write_text(
            self.core / "PartB.cs",
            "\n".join([*_make_upstream_lines("up", 2), *_make_clean_lines("b", 18)]) + "\n",
        )
        json_out = self.root / "pr_fail.json"
        proc = _run_cli(
            "--target-dir",
            str(self.core),
            "--upstream-dir",
            str(self.upstream),
            "--repo-root",
            str(self.repo),
            "--changed-files",
            str(self.core / "PartA.cs"),
            str(self.core / "PartB.cs"),
            "--json-out",
            str(json_out),
        )
        self.assertEqual(proc.returncode, 1, proc.stderr + proc.stdout)
        report = json.loads(json_out.read_text(encoding="utf-8"))
        self.assertEqual(report["mode"], "changed_files")
        self.assertEqual(report["summary"]["failing_files"], 0)
        self.assertTrue(report["summary"]["pr_threshold_exceeded"])
        self.assertEqual(report["summary"]["pr_matched_lines"], 4)
        self.assertEqual(report["summary"]["pr_compared_lines"], 40)
        self.assertAlmostEqual(report["summary"]["pr_verbatim_ratio"], 0.10, places=4)

    def test_git_diff_scopes_only_added_lines(self) -> None:
        _git(self.repo, "init")
        _git(self.repo, "config", "user.email", "test@example.invalid")
        _git(self.repo, "config", "user.name", "Test Runner")

        # Base commit: 20 clean lines + 1 legacy upstream line (5% total).
        target_file = self.core / "Scoped.cs"
        base_lines = [
            *_make_clean_lines("base", 20),
            _make_upstream_lines("up", 1)[0],
        ]
        _write_text(target_file, "\n".join(base_lines) + "\n")
        _git(self.repo, "add", ".")
        _git(self.repo, "commit", "-m", "base")

        # Second commit adds 19 clean lines and 1 copied line (1/20 = 5.00% exactly -> PASS).
        pass_lines = [
            *base_lines,
            *_make_clean_lines("newpass", 19),
            _make_upstream_lines("up", 2)[1],
        ]
        _write_text(target_file, "\n".join(pass_lines) + "\n")
        _git(self.repo, "add", ".")
        _git(self.repo, "commit", "-m", "pass-delta")

        proc_pass = _run_cli(
            "--target-dir",
            str(self.core),
            "--upstream-dir",
            str(self.upstream),
            "--git-base",
            "HEAD~1",
            "--git-head",
            "HEAD",
            cwd=self.repo,
        )
        self.assertEqual(proc_pass.returncode, 0, proc_pass.stderr + proc_pass.stdout)

        # Third commit adds 10 clean lines and 1 copied line (1/11 = 9.09% -> FAIL PR limit).
        fail_lines = [
            *pass_lines,
            *_make_clean_lines("newfail", 10),
            _make_upstream_lines("up", 3)[2],
        ]
        _write_text(target_file, "\n".join(fail_lines) + "\n")
        _git(self.repo, "add", ".")
        _git(self.repo, "commit", "-m", "fail-delta")

        json_out = self.root / "git_diff.json"
        proc_fail = _run_cli(
            "--target-dir",
            str(self.core),
            "--upstream-dir",
            str(self.upstream),
            "--git-base",
            "HEAD~1",
            "--git-head",
            "HEAD",
            "--json-out",
            str(json_out),
            cwd=self.repo,
        )
        self.assertEqual(proc_fail.returncode, 1, proc_fail.stderr + proc_fail.stdout)
        report = json.loads(json_out.read_text(encoding="utf-8"))
        self.assertEqual(report["mode"], "git_diff")
        self.assertEqual(report["summary"]["pr_matched_lines"], 1)
        self.assertEqual(report["summary"]["pr_compared_lines"], 11)
        self.assertEqual(report["summary"]["failing_files"], 0)
        self.assertTrue(report["summary"]["pr_threshold_exceeded"])

    def test_whitelisted_contract_lines_and_dir_pass(self) -> None:
        # Pure contract file with lines present verbatim in upstream.
        _write_text(
            self.core / "ContractDto.cs",
            "\n".join(
                [
                    "[Guid(\"11111111-2222-3333-4444-555555555555\")]",
                    "[Table(\"AccountCharacters\")]",
                    "public byte[] PacketPayloadBuffer { get; set; }",
                    "public int StrengthStatColumnValue { get; set; }",
                    *_make_clean_lines("dto", 4),
                ]
            )
            + "\n",
        )
        wl_dir = self.root / "whitelists"
        _write_text(
            wl_dir / "nested" / "contract-whitelist.txt",
            "\n".join(
                [
                    "# Contract GUID and table literals",
                    "",
                    "11111111-2222-3333-4444-555555555555",
                    "literal: AccountCharacters",
                    "public byte[] PacketPayloadBuffer { get; set; }",
                    "exact: public int StrengthStatColumnValue { get; set; }",
                ]
            )
            + "\n",
        )
        json_out = self.root / "whitelisted.json"
        proc = _run_cli(
            "--target-dir",
            str(self.core),
            "--upstream-dir",
            str(self.upstream),
            "--repo-root",
            str(self.repo),
            "--whitelist",
            str(wl_dir),
            "--json-out",
            str(json_out),
        )
        self.assertEqual(proc.returncode, 0, proc.stderr + proc.stdout)
        report = json.loads(json_out.read_text(encoding="utf-8"))
        self.assertEqual(report["status"], "pass")
        self.assertEqual(report["summary"]["whitelisted_lines"], 4)
        self.assertEqual(report["summary"]["compared_lines"], 4)
        self.assertEqual(report["summary"]["matched_lines"], 0)

    def test_literal_whitelist_does_not_mask_copied_logic_line(self) -> None:
        # Adding a short/single identifier literal must NOT exempt a long copied line.
        _write_text(
            self.upstream / "src" / "GameLogic" / "Guard.cs",
            "if (accountCharacters.Strength > 400 && accountCharacters.Level > 10) { ApplyBonus(); }\n",
        )
        _write_text(
            self.core / "Guard.cs",
            "if (accountCharacters.Strength > 400 && accountCharacters.Level > 10) { ApplyBonus(); }\n",
        )
        wl_file = self.root / "contract-whitelist.txt"
        _write_text(wl_file, "literal: accountCharacters\n")
        proc = _run_cli(
            "--target-dir",
            str(self.core),
            "--upstream-dir",
            str(self.upstream),
            "--repo-root",
            str(self.repo),
            "--whitelist",
            str(wl_file),
        )
        self.assertEqual(proc.returncode, 1, proc.stderr + proc.stdout)

    def test_comments_usings_boilerplate_and_short_lines_ignored(self) -> None:
        upstream_comments = "\n".join(
            [
                "// Shared upstream comment header that is very long",
                "/* Multi-line upstream license comment",
                "   Copyright Notice Line Repeated Verbatim Here */",
                "using System;",
                "using System.Collections.Generic;",
                "using static System.Math;",
                "global using System.Linq;",
                "#region Shared Region Name",
                "#endregion",
                "#nullable enable",
                "return true;",
                "int x = 1;",
                "var url = \"https://example.invalid//not-a-comment\";",
                "using (var stream = OpenStream()) { stream.Flush(); }",
            ]
        )
        _write_text(self.upstream / "src" / "Boilerplate.cs", upstream_comments + "\n")

        # Same comments, usings, boilerplate, short lines, plus original logic.
        _write_text(
            self.core / "CleanWithBoilerplate.cs",
            "\n".join(
                [
                    "// Shared upstream comment header that is very long",
                    "/* Multi-line upstream license comment",
                    "   Copyright Notice Line Repeated Verbatim Here */",
                    "using System;",
                    "using System.Collections.Generic;",
                    "using static System.Math;",
                    "global using System.Linq;",
                    "#region Shared Region Name",
                    "#endregion",
                    "#nullable enable",
                    "{",
                    "}",
                    "return true;",
                    "int x = 1;",
                    *_make_clean_lines("clean", 5),
                ]
            )
            + "\n",
        )
        proc = _run_cli(
            "--target-dir",
            str(self.core),
            "--upstream-dir",
            str(self.upstream),
            "--repo-root",
            str(self.repo),
        )
        self.assertEqual(proc.returncode, 0, proc.stderr + proc.stdout)

        # Ensure `using (...)` resource statement and strings with `//` are NOT skipped.
        extracted = check_similarity.extract_normalized_lines(
            'var url = "https://example.invalid//not-a-comment"; // trailing comment\n'
            "using (var stream = OpenStream()) { stream.Flush(); }\n",
            ".cs",
            12,
        )
        self.assertEqual(
            [item.text for item in extracted],
            [
                'var url = "https://example.invalid//not-a-comment";',
                "using (var stream = OpenStream()) { stream.Flush(); }",
            ],
        )

        # SQL comments ignored while CREATE TABLE line is checked.
        sql_extracted = check_similarity.extract_normalized_lines(
            "-- SQL comment line ignored completely\n"
            "/* block comment */ CREATE TABLE Foo (Id INT NOT NULL);\n",
            ".sql",
            12,
        )
        self.assertEqual([item.text for item in sql_extracted], ["CREATE TABLE Foo (Id INT NOT NULL);"])

    def test_malformed_whitelist_exits_2(self) -> None:
        _write_text(self.core / "One.cs", "\n".join(_make_clean_lines("one", 3)) + "\n")

        # Invalid UTF-8 bytes.
        bad_utf8 = self.root / "bad-utf8.txt"
        bad_utf8.write_bytes(b"\xff\xfe\x00invalid")
        proc1 = _run_cli(
            "--target-dir",
            str(self.core),
            "--upstream-dir",
            str(self.upstream),
            "--whitelist",
            str(bad_utf8),
        )
        self.assertEqual(proc1.returncode, 2)
        self.assertIn("invalid UTF-8", proc1.stderr)

        # Control character.
        bad_ctrl = self.root / "bad-ctrl.txt"
        bad_ctrl.write_text("good line\nbad\x07line\n", encoding="utf-8")
        proc2 = _run_cli(
            "--target-dir",
            str(self.core),
            "--upstream-dir",
            str(self.upstream),
            "--whitelist",
            str(bad_ctrl),
        )
        self.assertEqual(proc2.returncode, 2)
        self.assertIn("control character", proc2.stderr)

        # Empty directive body.
        bad_dir = self.root / "bad-dir.txt"
        _write_text(bad_dir, "literal:   \n")
        proc3 = _run_cli(
            "--target-dir",
            str(self.core),
            "--upstream-dir",
            str(self.upstream),
            "--whitelist",
            str(bad_dir),
        )
        self.assertEqual(proc3.returncode, 2)
        self.assertIn("empty 'literal:'", proc3.stderr)

        # Unsupported regex: prefix.
        bad_regex = self.root / "bad-regex.txt"
        _write_text(bad_regex, "regex: ^foo.*\n")
        proc4 = _run_cli(
            "--target-dir",
            str(self.core),
            "--upstream-dir",
            str(self.upstream),
            "--whitelist",
            str(bad_regex),
        )
        self.assertEqual(proc4.returncode, 2)
        self.assertIn("not supported", proc4.stderr)

        # Missing whitelist path.
        proc5 = _run_cli(
            "--target-dir",
            str(self.core),
            "--upstream-dir",
            str(self.upstream),
            "--whitelist",
            str(self.root / "does-not-exist.txt"),
        )
        self.assertEqual(proc5.returncode, 2)

    def test_repo_relative_paths_by_default_and_opt_in_abs(self) -> None:
        _write_text(
            self.core / "Sub" / "LeakCheck.cs",
            "\n".join([*_make_upstream_lines("up", 5), *_make_clean_lines("ok", 5)]) + "\n",
        )
        json_rel = self.root / "rel.json"
        proc_rel = _run_cli(
            "--target-dir",
            str(self.core),
            "--upstream-dir",
            str(self.upstream),
            "--repo-root",
            str(self.repo),
            "--json-out",
            str(json_rel),
        )
        self.assertEqual(proc_rel.returncode, 1)
        raw_rel = json_rel.read_text(encoding="utf-8")
        # Neither repo root nor temp root should appear anywhere in default JSON output.
        self.assertNotIn(str(self.root), raw_rel)
        self.assertNotIn(self.root.as_posix(), raw_rel)
        report_rel = json.loads(raw_rel)
        self.assertEqual(report_rel["target_dir"], "server/src/Core")
        self.assertEqual(report_rel["upstream_ref"], "upstream-src")
        self.assertEqual(report_rel["files"][0]["path"], "server/src/Core/Sub/LeakCheck.cs")
        self.assertEqual(
            report_rel["files"][0]["sample_matches"][0]["upstream_path"],
            "src/GameLogic/Calculator.cs",
        )

        # Opt-in --include-abs-paths emits resolved paths.
        json_abs = self.root / "abs.json"
        proc_abs = _run_cli(
            "--target-dir",
            str(self.core),
            "--upstream-dir",
            str(self.upstream),
            "--repo-root",
            str(self.repo),
            "--include-abs-paths",
            "--json-out",
            str(json_abs),
        )
        self.assertEqual(proc_abs.returncode, 1)
        report_abs = json.loads(json_abs.read_text(encoding="utf-8"))
        self.assertEqual(report_abs["target_dir"], str(self.core.resolve()))

    def test_missing_upstream_and_invalid_args_exit_2(self) -> None:
        # Missing upstream exits 2 even when target dir does not exist yet.
        proc_missing = _run_cli(
            "--target-dir",
            str(self.core),
            "--upstream-dir",
            str(self.root / "no-such-upstream"),
        )
        self.assertEqual(proc_missing.returncode, 2)
        self.assertIn("Upstream directory does not exist", proc_missing.stderr)

        # Upstream path is a file, not a directory.
        file_as_upstream = _write_text(self.root / "not-a-dir.txt", "hello\n")
        proc_file = _run_cli(
            "--target-dir",
            str(self.core),
            "--upstream-dir",
            str(file_as_upstream),
        )
        self.assertEqual(proc_file.returncode, 2)

        # Invalid thresholds / mutually exclusive flags.
        proc_ratio = _run_cli(
            "--target-dir",
            str(self.core),
            "--upstream-dir",
            str(self.upstream),
            "--max-file-ratio",
            "1.5",
        )
        self.assertEqual(proc_ratio.returncode, 2)

        proc_len = _run_cli(
            "--target-dir",
            str(self.core),
            "--upstream-dir",
            str(self.upstream),
            "--min-line-len",
            "0",
        )
        self.assertEqual(proc_len.returncode, 2)

        proc_mutex = _run_cli(
            "--target-dir",
            str(self.core),
            "--upstream-dir",
            str(self.upstream),
            "--changed-files",
            "a.cs",
            "--git-base",
            "HEAD",
        )
        self.assertEqual(proc_mutex.returncode, 2)

        proc_head = _run_cli(
            "--target-dir",
            str(self.core),
            "--upstream-dir",
            str(self.upstream),
            "--git-head",
            "HEAD",
        )
        self.assertEqual(proc_head.returncode, 2)


if __name__ == "__main__":
    unittest.main()
