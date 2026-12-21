#!/usr/bin/env python3
"""Unit tests for check_similarity.py (HNMO Core similarity gate)."""

from __future__ import annotations

import json
import os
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


def _run_cli(
    *args: str,
    cwd: Path | None = None,
    env: dict[str, str] | None = None,
) -> subprocess.CompletedProcess[str]:
    return subprocess.run(
        [sys.executable, str(SCRIPT_PATH), *args],
        cwd=str(cwd) if cwd else None,
        env=env,
        capture_output=True,
        text=True,
        encoding="utf-8",
        errors="replace",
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

        proc_bad_base = _run_cli(
            "--target-dir",
            str(self.core),
            "--upstream-dir",
            str(self.upstream),
            "--git-base",
            "-not-a-ref",
        )
        self.assertEqual(proc_bad_base.returncode, 2)

        proc_bad_head = _run_cli(
            "--target-dir",
            str(self.core),
            "--upstream-dir",
            str(self.upstream),
            "--git-base",
            "HEAD",
            "--git-head",
            "--help",
        )
        self.assertEqual(proc_bad_head.returncode, 2)

    def test_multiline_strings_with_block_comment_marker_do_not_hide_code(self) -> None:
        # C# verbatim, @$"...", $@"...", and C# 11 raw strings with /* inside.
        cs_source = "\n".join(
            [
                'var s1 = @"line one /* not comment',
                'still inside verbatim ""quoted"" */ end";',
                "var copied1 = EvaluateUpstreamFormula(0 * 3);",
                'var s2 = @$"interp /* not comment',
                'still inside interp */ end";',
                'var s3 = $@"interp2 /* not comment',
                'still inside interp2 */ end";',
                'var raw = """',
                "raw /* not a comment",
                '"" still inside raw',
                '""";',
                'var raw4 = """"',
                "raw4 /* not a comment",
                '""" still inside raw4',
                '"""";',
                "var copied2 = EvaluateUpstreamFormula(1 * 3);",
            ]
        )
        extracted_cs = check_similarity.extract_normalized_lines(cs_source, ".cs", 12)
        cs_texts = [item.text for item in extracted_cs]
        self.assertIn("var copied1 = EvaluateUpstreamFormula(0 * 3);", cs_texts)
        self.assertIn("var copied2 = EvaluateUpstreamFormula(1 * 3);", cs_texts)

        # SQL multiline single-quoted and double-quoted strings with /* and '' / "".
        sql_source = "\n".join(
            [
                "SELECT 'line1 /* not comment",
                "it''s still in string */ end';",
                'SELECT "col""name /* still not comment',
                'end */" FROM AccountCharacters;',
                "CREATE TABLE RealTable (Id INT NOT NULL);",
            ]
        )
        extracted_sql = check_similarity.extract_normalized_lines(sql_source, ".sql", 12)
        sql_texts = [item.text for item in extracted_sql]
        self.assertIn("CREATE TABLE RealTable (Id INT NOT NULL);", sql_texts)
        self.assertEqual(extracted_sql[-1].line_number, 5)

        # F# nested (* (* *) *) block comments, triple-quoted strings, and 'a type var.
        fs_source = "\n".join(
            [
                "(* outer (* nested *) still outer *) let valueAfterNested = 42",
                'let triple = """contains (* not comment',
                'still triple """',
                "let identity (x: 'a) = x // trailing comment",
            ]
        )
        extracted_fs = check_similarity.extract_normalized_lines(fs_source, ".fs", 12)
        fs_texts = [item.text for item in extracted_fs]
        self.assertIn("let valueAfterNested = 42", fs_texts)
        self.assertIn("let identity (x: 'a) = x", fs_texts)

        # VB ' comments and "" escaped double quotes.
        vb_source = "\n".join(
            [
                "' VB comment line that should be stripped",
                "Dim msg = \"don't strip \"\"this\"\" text\" ' trailing vb comment",
            ]
        )
        extracted_vb = check_similarity.extract_normalized_lines(vb_source, ".vb", 12)
        self.assertEqual(
            [item.text for item in extracted_vb],
            ["Dim msg = \"don't strip \"\"this\"\" text\""],
        )

    def test_inline_block_comment_preserves_token_separator(self) -> None:
        extracted_cs = check_similarity.extract_normalized_lines(
            "var/**/alpha = ComputeOne(1);\nfoo/*comment*/bar = ComputeTwo(2);\n",
            ".cs",
            12,
        )
        self.assertEqual(
            [item.text for item in extracted_cs],
            ["var alpha = ComputeOne(1);", "foo bar = ComputeTwo(2);"],
        )

        extracted_fs = check_similarity.extract_normalized_lines(
            "let(*gap*)result = ComputeValue 1\n",
            ".fs",
            12,
        )
        self.assertEqual([item.text for item in extracted_fs], ["let result = ComputeValue 1"])

    def test_strict_line_splitting_and_whitelist_rejects_separators(self) -> None:
        # Embedded \x0b, \x0c, and \u2028 must NOT split lines in source scanning.
        src = 'var label = "a\x0bb\x0cc\u2028d";\nvar nextLine = ComputeOriginal(42);\n'
        extracted = check_similarity.extract_normalized_lines(src, ".cs", 12)
        self.assertEqual(extracted[-1].line_number, 2)
        self.assertEqual(extracted[-1].text, "var nextLine = ComputeOriginal(42);")

        # Whitelist must reject C0/C1 control characters and Unicode line separators.
        _write_text(self.core / "One.cs", "\n".join(_make_clean_lines("one", 3)) + "\n")
        for sep in ("\x0b", "\x0c", "\x1c", "\x1d", "\x1e", "\x85", "\u2028", "\u2029"):
            wl = self.root / f"bad-sep-{ord(sep):04x}.txt"
            wl.write_bytes(f"valid entry\nfoo{sep}bar\n".encode("utf-8"))
            proc = _run_cli(
                "--target-dir",
                str(self.core),
                "--upstream-dir",
                str(self.upstream),
                "--whitelist",
                str(wl),
            )
            self.assertEqual(proc.returncode, 2, f"U+{ord(sep):04X} was not rejected")
            self.assertIn("control character", proc.stderr)

    def test_literal_whitelist_validation_boundaries_and_anti_stacking(self) -> None:
        _write_text(self.core / "One.cs", "\n".join(_make_clean_lines("one", 3)) + "\n")

        # Reject too-short and punctuation-only literal: entries.
        for bad_entry in ("literal: abc", "literal: ====", "literal: a.b", "literal: ____"):
            wl = self.root / "bad-lit.txt"
            _write_text(wl, bad_entry + "\n")
            proc = _run_cli(
                "--target-dir",
                str(self.core),
                "--upstream-dir",
                str(self.upstream),
                "--whitelist",
                str(wl),
            )
            self.assertEqual(proc.returncode, 2, bad_entry)

        # Multiple unrelated literals must NOT combine to wipe out a copied formula line.
        formula = "x = Strength + Agility + Vitality + Energy;"
        _write_text(self.upstream / "src" / "Stats.cs", formula + "\n")
        _write_text(self.core / "Stats.cs", formula + "\n")
        wl_multi = self.root / "multi-lit.txt"
        _write_text(
            wl_multi,
            "literal: Strength\nliteral: Agility\nliteral: Vitality\nliteral: Energy\n",
        )
        proc_multi = _run_cli(
            "--target-dir",
            str(self.core),
            "--upstream-dir",
            str(self.upstream),
            "--repo-root",
            str(self.repo),
            "--whitelist",
            str(wl_multi),
        )
        self.assertEqual(proc_multi.returncode, 1, proc_multi.stderr + proc_multi.stdout)

        # Identifier boundary check: AccountCharacters must NOT match AccountCharactersCount.
        boundary_line = "AccountCharactersCount;"
        _write_text(self.upstream / "src" / "Boundary.cs", boundary_line + "\n")
        _write_text(self.core / "Boundary.cs", boundary_line + "\n")
        wl_bound = self.root / "bound-lit.txt"
        _write_text(wl_bound, "literal: AccountCharacters\n")
        proc_bound = _run_cli(
            "--target-dir",
            str(self.core),
            "--upstream-dir",
            str(self.upstream),
            "--repo-root",
            str(self.repo),
            "--whitelist",
            str(wl_bound),
        )
        self.assertEqual(proc_bound.returncode, 1, proc_bound.stderr + proc_bound.stdout)

    def test_case_insensitive_guid_contract_lines(self) -> None:
        guid_upper = "AABBCCDD-1122-3344-5566-77889900AABB"
        guid_lower = guid_upper.lower()
        contract_lines = [
            f'[Guid("{guid_upper}")]',
            f'[GuidAttribute("{guid_upper}")]',
            f'public static readonly Guid PacketId = new Guid("{guid_upper}");',
            f'new Guid("{guid_upper}");',
        ]
        _write_text(self.upstream / "src" / "Guids.cs", "\n".join(contract_lines) + "\n")
        _write_text(self.core / "Guids.cs", "\n".join(contract_lines) + "\n")
        wl = self.root / "guid-wl.txt"
        _write_text(wl, guid_lower + "\n")

        proc_pass = _run_cli(
            "--target-dir",
            str(self.core),
            "--upstream-dir",
            str(self.upstream),
            "--repo-root",
            str(self.repo),
            "--whitelist",
            str(wl),
        )
        self.assertEqual(proc_pass.returncode, 0, proc_pass.stderr + proc_pass.stdout)

        # A copied logic line that merely mentions the GUID must still FAIL.
        logic_line = f'if (id == new Guid("{guid_upper}")) {{ ExecuteCopiedWork(); }}'
        _write_text(self.upstream / "src" / "GuidLogic.cs", logic_line + "\n")
        _write_text(self.core / "GuidLogic.cs", logic_line + "\n")
        proc_fail = _run_cli(
            "--target-dir",
            str(self.core),
            "--upstream-dir",
            str(self.upstream),
            "--repo-root",
            str(self.repo),
            "--whitelist",
            str(wl),
        )
        self.assertEqual(proc_fail.returncode, 1, proc_fail.stderr + proc_fail.stdout)

    def test_git_diff_head_blob_plus_plus_line_and_noprefix(self) -> None:
        _git(self.repo, "init")
        _git(self.repo, "config", "user.email", "test@example.invalid")
        _git(self.repo, "config", "user.name", "Test Runner")
        _git(self.repo, "config", "diff.noprefix", "true")
        _git(self.repo, "config", "diff.mnemonicPrefix", "true")

        target_file = self.core / "Tricky.cs"
        base_lines = _make_clean_lines("base", 20)
        _write_text(target_file, "\n".join(base_lines) + "\n")
        _git(self.repo, "add", ".")
        _git(self.repo, "commit", "-m", "base")

        # Add a line starting with `++ ` (rendered as `+++ ...` in diff) directly
        # before a copied upstream line so naive header parsing would drop the copy.
        head_lines = [
            *base_lines,
            "++ counterValueForDelta;",
            _make_upstream_lines("up", 1)[0],
        ]
        _write_text(target_file, "\n".join(head_lines) + "\n")
        _git(self.repo, "add", ".")
        _git(self.repo, "commit", "-m", "head")

        # Dirty working tree by prepending 10 blank lines; git_diff MUST still read
        # from git show <head>:<path> so line numbers stay exact (L22, not L32).
        _write_text(target_file, ("\n" * 10) + "\n".join(head_lines) + "\n")

        json_out = self.root / "tricky_diff.json"
        proc = _run_cli(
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
        self.assertEqual(proc.returncode, 1, proc.stderr + proc.stdout)
        report = json.loads(json_out.read_text(encoding="utf-8"))
        self.assertEqual(report["summary"]["pr_matched_lines"], 1)
        self.assertEqual(report["summary"]["pr_compared_lines"], 2)
        self.assertEqual(report["files"][0]["sample_matches"][0]["line"], 22)

    def test_git_diff_handles_pure_rename_and_pure_copy(self) -> None:
        _git(self.repo, "init")
        _git(self.repo, "config", "user.email", "test@example.invalid")
        _git(self.repo, "config", "user.name", "Test Runner")

        copied_body = "\n".join([*_make_upstream_lines("up", 5), *_make_clean_lines("ok", 5)]) + "\n"
        original_path = self.core / "Original.cs"
        _write_text(original_path, copied_body)
        _git(self.repo, "add", ".")
        _git(self.repo, "commit", "-m", "base")

        # Pure 100%-similarity rename inside Core.
        _git(self.repo, "mv", "server/src/Core/Original.cs", "server/src/Core/Renamed.cs")
        _git(self.repo, "commit", "-m", "pure-rename")

        json_rename = self.root / "rename.json"
        proc_rename = _run_cli(
            "--target-dir",
            str(self.core),
            "--upstream-dir",
            str(self.upstream),
            "--git-base",
            "HEAD~1",
            "--git-head",
            "HEAD",
            "--json-out",
            str(json_rename),
            cwd=self.repo,
        )
        self.assertEqual(proc_rename.returncode, 1, proc_rename.stderr + proc_rename.stdout)
        report_rename = json.loads(json_rename.read_text(encoding="utf-8"))
        self.assertEqual(report_rename["summary"]["failing_files"], 1)
        self.assertEqual(report_rename["summary"]["pr_compared_lines"], 0)
        self.assertEqual(report_rename["files"][0]["path"], "server/src/Core/Renamed.cs")

        # Pure 100%-similarity copy inside Core.
        _write_text(self.core / "Duplicated.cs", copied_body)
        _git(self.repo, "add", ".")
        _git(self.repo, "commit", "-m", "pure-copy")

        json_copy = self.root / "copy.json"
        proc_copy = _run_cli(
            "--target-dir",
            str(self.core),
            "--upstream-dir",
            str(self.upstream),
            "--git-base",
            "HEAD~1",
            "--git-head",
            "HEAD",
            "--json-out",
            str(json_copy),
            cwd=self.repo,
        )
        self.assertEqual(proc_copy.returncode, 1, proc_copy.stderr + proc_copy.stdout)
        report_copy = json.loads(json_copy.read_text(encoding="utf-8"))
        self.assertEqual(report_copy["summary"]["failing_files"], 1)
        self.assertEqual(report_copy["summary"]["pr_matched_lines"], 5)
        self.assertEqual(report_copy["summary"]["pr_compared_lines"], 10)
        self.assertEqual(report_copy["files"][0]["path"], "server/src/Core/Duplicated.cs")

    def test_unquote_git_path(self) -> None:
        self.assertEqual(
            check_similarity._unquote_git_path(r'"b/dir/a\"b\\c\t\303\251.cs"'),
            'b/dir/a"b\\c\t\u00e9.cs',
        )
        self.assertEqual(
            check_similarity._strip_dst_prefix(r'"b/dir/a\"b.cs"'),
            'dir/a"b.cs',
        )

    def test_cp1252_stdout_does_not_crash_and_json_uses_lf(self) -> None:
        # Include non-cp1252 Unicode and an invalid UTF-8 byte (producing U+FFFD).
        raw_line = 'var label = "Ti\u1ebfng Vi\u1ec7t \u4e2d\u6587";\n'.encode("utf-8") + b"var bad = '\xff';\n"
        self.core.mkdir(parents=True, exist_ok=True)
        (self.upstream / "src" / "Unicode.cs").write_bytes(raw_line)
        (self.core / "Unicode.cs").write_bytes(raw_line)

        env = dict(os.environ)
        env["PYTHONIOENCODING"] = "cp1252"
        json_out = self.root / "lf.json"
        proc = _run_cli(
            "--target-dir",
            str(self.core),
            "--upstream-dir",
            str(self.upstream),
            "--repo-root",
            str(self.repo),
            "--json-out",
            str(json_out),
            env=env,
        )
        self.assertEqual(proc.returncode, 1, proc.stderr + proc.stdout)
        self.assertNotIn("UnicodeEncodeError", proc.stderr)
        self.assertNotIn(b"\r", json_out.read_bytes())

    def test_whitelist_ignores_section_headers_and_inline_comments(self) -> None:
        wl_file = self.root / "sectioned-whitelist.txt"
        _write_text(
            wl_file,
            "\n".join(
                [
                    "# Top comment",
                    "## Markdown section comment",
                    "[Namespace]",
                    "HNMO.AttributeSystem",
                    "[Public Interfaces]",
                    "IAttributeSystem  # core reactive graph interface",
                    "[Enum Values: AggregateType]",
                    "Multiplicate = 1",
                    "[Plug-in GUIDs]",
                    "97DF394A-513B-43AA-A833-40F322FC8E43  # INetworkEncryptionFactoryPlugIn",
                    'Guid("AB9EBD28-7A45-4FBA-A282-E2120E70FF17")',
                    '[Table("AccountCharacters")]',
                ]
            )
            + "\n",
        )
        wl = check_similarity.load_whitelist(wl_file)
        self.assertNotIn("[Namespace]", wl.exact)
        self.assertNotIn("[Public Interfaces]", wl.exact)
        self.assertNotIn("[Enum Values: AggregateType]", wl.exact)
        self.assertNotIn("[Plug-in GUIDs]", wl.exact)
        self.assertIn('[Table("AccountCharacters")]', wl.exact)
        self.assertIn("IAttributeSystem", wl.symbols)
        self.assertIn("Multiplicate", wl.symbols)
        self.assertIn("97df394a-513b-43aa-a833-40f322fc8e43", wl.guids)
        self.assertIn("ab9ebd28-7a45-4fba-a282-e2120e70ff17", wl.guids)

    def test_namespace_and_global_using_directives_ignored_as_boilerplate(self) -> None:
        source = "\n".join(
            [
                "using global::System.Buffers;",
                "using MyLookup = System.Collections.Generic.Dictionary<string, int[]>;",
                "namespace HNMO.AttributeSystem;",
                "namespace HNMO.Core.PlugIns",
                "{",
                "    public interface IContainer<TPlugIn>",
                "        where TPlugIn : class",
                "    {",
                "    }",
                "    using (var stream = OpenStream()) { stream.Flush(); }",
                "    using var owned = AcquireResource();",
                "}",
            ]
        )
        extracted = check_similarity.extract_normalized_lines(source, ".cs", 12)
        texts = [item.text for item in extracted]
        self.assertNotIn("using global::System.Buffers;", texts)
        self.assertNotIn(
            "using MyLookup = System.Collections.Generic.Dictionary<string, int[]>;",
            texts,
        )
        self.assertNotIn("namespace HNMO.AttributeSystem;", texts)
        self.assertNotIn("namespace HNMO.Core.PlugIns", texts)
        self.assertNotIn("where TPlugIn : class", texts)
        self.assertIn("using (var stream = OpenStream()) { stream.Flush(); }", texts)
        self.assertIn("using var owned = AcquireResource();", texts)

    def test_plain_symbol_whitelist_exempts_contract_signatures_and_attributes(self) -> None:
        contract_cs = "\n".join(
            [
                "namespace HNMO.AttributeSystem;",
                "using System;",
                "",
                "public enum AggregateType",
                "{",
                "    AddRaw = 0,",
                "    Multiplicate = 1,",
                "    ExponentiateByAttribute = 3,",
                "}",
                "",
                '[PlugInPoint("Encryption", "Network factory point")]',
                '[Guid("97DF394A-513B-43AA-A833-40F322FC8E43")]',
                "public interface IElement",
                "{",
                "    event EventHandler? ValueChanged;",
                "    float Value { get; }",
                "    AggregateType AggregateType { get; }",
                "}",
                "",
                "public interface IAttributeSystem",
                "{",
                "    float this[AttributeDefinition attributeDefinition] { get; set; }",
                "    float GetValueOfAttribute(AttributeDefinition attributeDefinition);",
                "    void AddElement(IElement element, AttributeDefinition targetAttribute);",
                "}",
                "",
                "public sealed record EndpointSnapshot(",
                "    string Role,",
                "    int PrimaryPort);",
            ]
        )
        _write_text(self.upstream / "src" / "Contracts.cs", contract_cs + "\n")
        _write_text(self.core / "Contracts.cs", contract_cs + "\n")

        wl_file = self.root / "contract-whitelist.txt"
        _write_text(
            wl_file,
            "\n".join(
                [
                    "[Namespace]",
                    "HNMO.AttributeSystem",
                    "[Public Types & Members]",
                    "AggregateType",
                    "AddRaw = 0",
                    "Multiplicate = 1",
                    "ExponentiateByAttribute = 3",
                    "PlugInPointAttribute",
                    "IElement | 97DF394A-513B-43AA-A833-40F322FC8E43",
                    "IElement.ValueChanged",
                    "IElement.Value",
                    "IElement.AggregateType",
                    "IAttributeSystem",
                    "IAttributeSystem.this[AttributeDefinition]",
                    "IAttributeSystem.GetValueOfAttribute",
                    "IAttributeSystem.AddElement",
                    "EndpointSnapshot",
                    "EndpointSnapshot.Role",
                    "EndpointSnapshot.PrimaryPort",
                ]
            )
            + "\n",
        )

        json_out = self.root / "contract_sig.json"
        proc = _run_cli(
            "--target-dir",
            str(self.core),
            "--upstream-dir",
            str(self.upstream),
            "--repo-root",
            str(self.repo),
            "--whitelist",
            str(wl_file),
            "--json-out",
            str(json_out),
        )
        self.assertEqual(proc.returncode, 0, proc.stderr + proc.stdout)
        report = json.loads(json_out.read_text(encoding="utf-8"))
        self.assertEqual(report["status"], "pass")
        self.assertEqual(report["summary"]["matched_lines"], 0)
        self.assertEqual(report["summary"]["compared_lines"], 0)
        self.assertGreater(report["summary"]["whitelisted_lines"], 10)

    def test_plain_symbol_whitelist_never_exempts_executable_method_body_logic(self) -> None:
        wl_file = self.root / "contract-whitelist.txt"
        _write_text(
            wl_file,
            "\n".join(
                [
                    "[Public Interfaces & Members]",
                    "IElement",
                    "IElement.Value",
                    "IAttributeSystem",
                    "IAttributeSystem.GetValueOfAttribute",
                    "IAttributeSystem.AddElement",
                    "AggregateType",
                    "Multiplicate = 1",
                ]
            )
            + "\n",
        )
        wl = check_similarity.load_whitelist(wl_file)

        # Direct unit checks on executable statements and expression-bodied members.
        executable_lines = [
            "if (element.Value != 0)",
            "if (element.Value != 0) { ApplyAdjustment(element); }",
            "var current = system.GetValueOfAttribute(definition);",
            "system.AddElement(element, definition);",
            "AddElement(element, definition);",
            "element.Value = ComputeNextValue();",
            "return element.Value * 2.0f;",
            "public float ComputedValue => element.Value + 1.0f;",
            "get => this.GetValueOfAttribute(attributeDefinition);",
        ]
        for line in executable_lines:
            self.assertFalse(
                check_similarity.is_line_whitelisted(line, wl, 12),
                f"Executable line was falsely whitelisted: {line}",
            )

        # Full end-to-end file scan (including brace-containing strings/chars before method body).
        impl_cs = "\n".join(
            [
                "namespace HNMO.AttributeSystem;",
                "public class ElementProcessor : IAttributeSystem",
                "{",
                "    private const char OpenBraceChar = '{';",
                "    public float GetValueOfAttribute(AttributeDefinition attributeDefinition)",
                "    {",
                '        var trace = $"brace {{ {attributeDefinition}";',
                "        if (element.Value != 0)",
                "        {",
                "            system.AddElement(element, attributeDefinition);",
                "            return element.Value * 2.0f;",
                "        }",
                "        return 0.0f;",
                "    }",
                "}",
            ]
        )
        _write_text(self.upstream / "src" / "ElementProcessor.cs", impl_cs + "\n")
        _write_text(self.core / "ElementProcessor.cs", impl_cs + "\n")

        json_out = self.root / "exec_body.json"
        proc = _run_cli(
            "--target-dir",
            str(self.core),
            "--upstream-dir",
            str(self.upstream),
            "--repo-root",
            str(self.repo),
            "--whitelist",
            str(wl_file),
            "--json-out",
            str(json_out),
        )
        self.assertEqual(proc.returncode, 1, proc.stderr + proc.stdout)
        report = json.loads(json_out.read_text(encoding="utf-8"))
        self.assertEqual(report["status"], "fail")
        matched_texts = [m["text"] for m in report["files"][0]["sample_matches"]]
        self.assertIn("if (element.Value != 0)", matched_texts)
        self.assertIn("system.AddElement(element, attributeDefinition);", matched_texts)
        self.assertIn("return element.Value * 2.0f;", matched_texts)
        # Meanwhile GetValueOfAttribute signature header itself WAS whitelisted.
        self.assertNotIn(
            "public float GetValueOfAttribute(AttributeDefinition attributeDefinition)",
            matched_texts,
        )

    def test_exclude_baseline_globs_prefixes_and_exclude_list_file(self) -> None:
        hnmo_orig_lines = _make_upstream_lines("hnmo_orig", 6)
        _write_text(
            self.upstream / "src" / "Network" / "PreAuthIpGate.cs",
            "\n".join(hnmo_orig_lines[:3]) + "\n",
        )
        _write_text(
            self.upstream / "src" / "Network" / "ProxyHeader.cs",
            "\n".join(hnmo_orig_lines[3:]) + "\n",
        )
        _write_text(
            self.upstream / "src" / "Network" / "Analyzer.WinForms" / "MainForm.cs",
            "var analyzerDeadToolLine = RunLegacyWinFormsTool(123);\n",
        )
        _write_text(
            self.upstream / "src" / "Network" / "Packets" / "GeneratedPacket.cs",
            "var generatedPacketLine = ReadPacketFieldValue(456);\n",
        )

        # Target reuses HNMO-original PreAuth & ProxyHeader lines + clean lines.
        _write_text(
            self.core / "NetworkGate.cs",
            "\n".join([*hnmo_orig_lines, *_make_clean_lines("net_clean", 4)]) + "\n",
        )

        # Without --exclude-baseline, gate FAILS (6/10 = 60% > 30%).
        proc_without = _run_cli(
            "--target-dir",
            str(self.core),
            "--upstream-dir",
            str(self.upstream),
            "--repo-root",
            str(self.repo),
        )
        self.assertEqual(proc_without.returncode, 1, proc_without.stderr + proc_without.stdout)

        # With --exclude-baseline globs/prefixes and --baseline-exclude-list, gate PASSES (0/10).
        excl_file = self.root / "baseline-excludes.txt"
        _write_text(
            excl_file,
            "\n".join(
                [
                    "# HNMO-original baseline files",
                    "[Network Excludes]",
                    "ProxyHeader*  # proxy v1 parser",
                    "Packets",
                ]
            )
            + "\n",
        )
        json_out = self.root / "excl_pass.json"
        proc_with = _run_cli(
            "--target-dir",
            str(self.core),
            "--upstream-dir",
            str(self.upstream),
            "--repo-root",
            str(self.repo),
            "--exclude-baseline",
            "PreAuth*",
            "--exclude-baseline-glob",
            "Analyzer*",
            "--baseline-exclude-list",
            str(excl_file),
            "--json-out",
            str(json_out),
        )
        self.assertEqual(proc_with.returncode, 0, proc_with.stderr + proc_with.stdout)
        report = json.loads(json_out.read_text(encoding="utf-8"))
        self.assertEqual(report["status"], "pass")
        self.assertEqual(report["summary"]["matched_lines"], 0)
        self.assertEqual(report["summary"]["baseline_exclude_rules"], 4)
        # Only setUp's Calculator.cs and Schema.sql remain indexed (2 files).
        self.assertEqual(report["summary"]["upstream_files_indexed"], 2)

        # Exact filename `Connection.cs` must NOT exclude `ConnectionExtensions.cs`.
        _write_text(
            self.upstream / "src" / "Network" / "Connection.cs",
            "var exactConnOnly = HandleRawSocketFrame(1);\n",
        )
        _write_text(
            self.upstream / "src" / "Network" / "ConnectionExtensions.cs",
            "var extConnStillIndexed = SendFramedPayloadAsync(2);\n",
        )
        _write_text(
            self.core / "ConnCheck.cs",
            "var exactConnOnly = HandleRawSocketFrame(1);\n"
            "var extConnStillIndexed = SendFramedPayloadAsync(2);\n",
        )
        json_exact = self.root / "excl_exact.json"
        proc_exact = _run_cli(
            "--target-dir",
            str(self.core),
            "--upstream-dir",
            str(self.upstream),
            "--repo-root",
            str(self.repo),
            "--changed-files",
            str(self.core / "ConnCheck.cs"),
            "--exclude-baseline",
            "Connection.cs",
            "--json-out",
            str(json_exact),
        )
        self.assertEqual(proc_exact.returncode, 1)
        rep_exact = json.loads(json_exact.read_text(encoding="utf-8"))
        self.assertEqual(rep_exact["summary"]["pr_matched_lines"], 1)
        self.assertEqual(
            rep_exact["files"][0]["sample_matches"][0]["text"],
            "var extConnStillIndexed = SendFramedPayloadAsync(2);",
        )

        # Invalid --baseline-exclude-list or empty --exclude-baseline exits 2.
        proc_missing_list = _run_cli(
            "--target-dir",
            str(self.core),
            "--upstream-dir",
            str(self.upstream),
            "--baseline-exclude-list",
            str(self.root / "missing-excludes.txt"),
        )
        self.assertEqual(proc_missing_list.returncode, 2)

        proc_empty_pat = _run_cli(
            "--target-dir",
            str(self.core),
            "--upstream-dir",
            str(self.upstream),
            "--exclude-baseline",
            "   ",
        )
        self.assertEqual(proc_empty_pat.returncode, 2)

    def test_hnmo_original_zero_match_files_are_marked_cleanly(self) -> None:
        _write_text(
            self.core / "OriginalModule.cs",
            "namespace HNMO.Core.Original;\n"
            "public sealed class OriginalModule\n"
            "{\n"
            "    public int ComputeUniqueScore(int seed) => seed * 31 + 7;\n"
            "}\n",
        )
        json_out = self.root / "hnmo_original.json"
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
        self.assertIn("HNMO-original (0% match): 1 file(s)", proc.stdout)
        report = json.loads(json_out.read_text(encoding="utf-8"))
        self.assertEqual(report["summary"]["hnmo_original_files"], 1)
        self.assertTrue(report["files"][0]["is_hnmo_original"])


if __name__ == "__main__":
    unittest.main()
