#!/usr/bin/env python3
"""Similarity gate for HNMO Core clean-room source files.

Compares non-trivial normalized source lines in a target directory (default:
``server/src/Core``) against an upstream source checkout, excluding explicitly
whitelisted contract entries. Uses Python 3 standard library only and runs on
both Windows and Linux.

Exit codes:
    0  No eligible target files exist (or no scoped files changed), or all
       configured similarity thresholds pass.
    1  At least one scanned file exceeds ``--max-file-ratio`` OR the aggregate
       PR changed/added verbatim ratio exceeds ``--max-pr-verbatim-ratio``.
    2  Invalid CLI arguments, missing/invalid upstream directory, missing or
       malformed whitelist, invalid git ref, or unreadable/unwritable paths.
"""

from __future__ import annotations

import argparse
from dataclasses import dataclass, field
import json
import math
from pathlib import Path
import re
import subprocess
import sys
from typing import Sequence

SCHEMA_VERSION = 1

# Source code extensions scanned in both target and upstream directories.
# Build/config manifests (for example .csproj, .props, .xml, .json, .yaml) are
# intentionally excluded because minimal project files share unavoidable SDK
# boilerplate lines that would cause false positives.
SOURCE_EXTENSIONS = frozenset({".cs", ".csx", ".fs", ".vb", ".sql", ".proto"})
C_STYLE_COMMENT_EXTENSIONS = frozenset({".cs", ".csx", ".proto"})
SQL_COMMENT_EXTENSIONS = frozenset({".sql"})
CS_DIRECTIVE_EXTENSIONS = frozenset({".cs", ".csx"})

IGNORED_DIRS = frozenset(
    {".git", "bin", "obj", "node_modules", "__pycache__", ".vs", ".idea"}
)
WHITELIST_FILENAME = "contract-whitelist.txt"

WHITESPACE_RE = re.compile(r"\s+")
PUNCTUATION_ONLY_RE = re.compile(r"^[\s{}()\[\];,.:]+$")
USING_DIRECTIVE_RE = re.compile(
    r"^(?:global\s+)?using\s+(?:static\s+)?"
    r"[A-Za-z_][A-Za-z0-9_.]*(?:\s*=\s*[A-Za-z_][A-Za-z0-9_.]*)?\s*;$"
)
GUID_RE = re.compile(
    r"^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-"
    r"[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$"
)
DIFF_HUNK_RE = re.compile(r"^@@ -\d+(?:,\d+)? \+(\d+)(?:,\d+)? @@")

# Exact normalized lines treated as trivial language boilerplate.
TRIVIAL_BOILERPLATE_LINES = frozenset(
    {
        "else",
        "try",
        "finally",
        "do",
        "break;",
        "continue;",
        "return;",
        "return null;",
        "return true;",
        "return false;",
        "return default;",
        "return default!;",
        "get;",
        "set;",
        "init;",
        "get; set;",
        "get; init;",
        "get; private set;",
        "get; protected set;",
        "get; internal set;",
        "private set;",
        "protected set;",
        "internal set;",
        "static",
    }
)

CS_TRIVIAL_DIRECTIVE_PREFIXES = (
    "#region",
    "#endregion",
    "#nullable enable",
    "#nullable disable",
    "#nullable restore",
    "#pragma warning disable",
    "#pragma warning restore",
)

MAX_SAMPLE_MATCHES_PER_FILE = 10


class GateUsageError(Exception):
    """Raised for invalid arguments, missing upstream, or malformed inputs."""


@dataclass(frozen=True)
class Whitelist:
    """Loaded contract whitelist entries."""

    exact: frozenset[str] = field(default_factory=frozenset)
    literals: tuple[str, ...] = ()
    source_count: int = 0


@dataclass(frozen=True)
class NormalizedLine:
    """Single non-trivial normalized source line with 1-based line number."""

    line_number: int
    text: str


@dataclass(frozen=True)
class SampleMatch:
    """Representative verbatim match reported for auditing."""

    line: int
    text: str
    upstream_path: str


@dataclass
class FileReport:
    """Similarity metrics for a single scanned file."""

    path: str
    non_trivial_lines: int
    whitelisted_lines: int
    compared_lines: int
    matched_lines: int
    ratio: float
    exceeds_file_threshold: bool
    pr_compared_lines: int
    pr_matched_lines: int
    sample_matches: list[SampleMatch] = field(default_factory=list)


def normalize_line_text(text: str) -> str:
    """Strip outer whitespace and collapse internal whitespace runs."""
    return WHITESPACE_RE.sub(" ", text).strip()


def _strip_comments_from_line(
    line: str,
    ext: str,
    in_block_comment: bool,
) -> tuple[str, bool]:
    """Strip single-line and block comments while respecting string literals.

    Handles:
    - C-style ``//`` and ``/* ... */`` for ``.cs``, ``.csx``, and ``.proto``
      (including C# verbatim ``@"..."`` strings and ``\\`` escapes).
    - SQL ``--`` and ``/* ... */`` for ``.sql`` (including ``'...'`` strings).
    """
    use_c_comments = ext in C_STYLE_COMMENT_EXTENSIONS
    use_sql_comments = ext in SQL_COMMENT_EXTENSIONS
    if not (use_c_comments or use_sql_comments):
        return line, False

    out: list[str] = []
    i = 0
    n = len(line)
    in_double_string = False
    in_verbatim_string = False
    in_single_string = False

    while i < n:
        ch = line[i]
        nxt = line[i + 1] if i + 1 < n else ""

        if in_block_comment:
            if ch == "*" and nxt == "/":
                in_block_comment = False
                i += 2
            else:
                i += 1
            continue

        if in_verbatim_string:
            out.append(ch)
            if ch == '"':
                if nxt == '"':
                    out.append(nxt)
                    i += 2
                    continue
                in_verbatim_string = False
            i += 1
            continue

        if in_double_string:
            out.append(ch)
            if ch == "\\" and i + 1 < n:
                out.append(nxt)
                i += 2
                continue
            if ch == '"':
                in_double_string = False
            i += 1
            continue

        if in_single_string:
            out.append(ch)
            if use_sql_comments and ch == "'" and nxt == "'":
                out.append(nxt)
                i += 2
                continue
            if not use_sql_comments and ch == "\\" and i + 1 < n:
                out.append(nxt)
                i += 2
                continue
            if ch == "'":
                in_single_string = False
            i += 1
            continue

        # Check comment starts outside strings.
        if use_c_comments and ch == "/" and nxt == "/":
            break
        if use_sql_comments and ch == "-" and nxt == "-":
            break
        if ch == "/" and nxt == "*":
            in_block_comment = True
            i += 2
            continue

        # Check string starts.
        if use_c_comments and ch == "@" and nxt == '"':
            in_verbatim_string = True
            out.append(ch)
            out.append(nxt)
            i += 2
            continue
        if ch == '"':
            in_double_string = True
            out.append(ch)
            i += 1
            continue
        if ch == "'":
            in_single_string = True
            out.append(ch)
            i += 1
            continue

        out.append(ch)
        i += 1

    return "".join(out), in_block_comment


def is_trivial_line(normalized: str, ext: str) -> bool:
    """Return True if a normalized line is boilerplate/trivial and skipped."""
    if not normalized:
        return True
    if PUNCTUATION_ONLY_RE.match(normalized):
        return True
    if normalized in TRIVIAL_BOILERPLATE_LINES:
        return True
    if ext in CS_DIRECTIVE_EXTENSIONS:
        if USING_DIRECTIVE_RE.match(normalized):
            return True
        if normalized in CS_TRIVIAL_DIRECTIVE_PREFIXES:
            return True
        for prefix in CS_TRIVIAL_DIRECTIVE_PREFIXES:
            if normalized.startswith(prefix + " "):
                return True
    return False


def extract_normalized_lines(
    content: str,
    ext: str,
    min_line_len: int,
) -> list[NormalizedLine]:
    """Extract non-trivial normalized lines with 1-based line numbers."""
    results: list[NormalizedLine] = []
    in_block_comment = False

    for line_number, raw_line in enumerate(content.splitlines(), start=1):
        stripped_code, in_block_comment = _strip_comments_from_line(
            raw_line, ext, in_block_comment
        )
        normalized = normalize_line_text(stripped_code)
        if is_trivial_line(normalized, ext):
            continue
        if len(normalized) < min_line_len:
            continue
        results.append(NormalizedLine(line_number=line_number, text=normalized))

    return results


def _read_source_text(path: Path) -> str:
    """Read source text tolerating stray legacy encodings in upstream trees."""
    return path.read_text(encoding="utf-8-sig", errors="replace")


def _discover_source_files(root: Path) -> list[Path]:
    """Return sorted eligible source files under ``root``."""
    files: list[Path] = []
    if not root.exists():
        return files

    for path in root.rglob("*"):
        if not path.is_file():
            continue
        rel_parts = path.relative_to(root).parts
        if any(part in IGNORED_DIRS for part in rel_parts[:-1]):
            continue
        if path.name.lower() == WHITELIST_FILENAME:
            continue
        if path.suffix.lower() not in SOURCE_EXTENSIONS:
            continue
        files.append(path)

    files.sort(key=lambda p: p.relative_to(root).as_posix().lower())
    return files


def _validate_whitelist_line(raw_line: str, file_label: str, line_no: int) -> None:
    """Reject control characters or malformed characters in whitelist files."""
    for ch in raw_line:
        code = ord(ch)
        if (code < 32 and ch != "\t") or code == 127:
            raise GateUsageError(
                f"Malformed whitelist {file_label}:{line_no}: "
                f"unexpected control character U+{code:04X}"
            )


def load_whitelist(whitelist_path: Path | None) -> Whitelist:
    """Load exact lines and contract literals from a file or directory.

    When a directory is provided, all ``contract-whitelist.txt`` files inside
    it are loaded recursively in deterministic order.
    """
    if whitelist_path is None:
        return Whitelist()

    if not whitelist_path.exists():
        raise GateUsageError(f"Whitelist path does not exist: {whitelist_path.name}")

    if whitelist_path.is_file():
        files = [whitelist_path]
    elif whitelist_path.is_dir():
        files = sorted(
            (
                p
                for p in whitelist_path.rglob(WHITELIST_FILENAME)
                if p.is_file()
                and not any(part in IGNORED_DIRS for part in p.relative_to(whitelist_path).parts[:-1])
            ),
            key=lambda p: p.relative_to(whitelist_path).as_posix().lower(),
        )
    else:
        raise GateUsageError(f"Whitelist path is neither file nor directory: {whitelist_path.name}")

    exact: set[str] = set()
    literals: set[str] = set()

    for wf in files:
        file_label = wf.name
        try:
            content = wf.read_text(encoding="utf-8-sig")
        except UnicodeDecodeError as exc:
            raise GateUsageError(
                f"Malformed whitelist {file_label}: invalid UTF-8 ({exc.reason})"
            ) from exc
        except OSError as exc:
            raise GateUsageError(f"Unable to read whitelist {file_label}: {exc}") from exc

        for line_no, raw_line in enumerate(content.splitlines(), start=1):
            _validate_whitelist_line(raw_line, file_label, line_no)
            stripped = raw_line.strip()
            if not stripped or stripped.startswith("#"):
                continue

            lowered = stripped.lower()
            if lowered.startswith("regex:"):
                raise GateUsageError(
                    f"Malformed whitelist {file_label}:{line_no}: "
                    "'regex:' entries are not supported; use plain lines, "
                    "'exact:', or 'literal:'"
                )
            if lowered.startswith("exact:"):
                entry = normalize_line_text(stripped[len("exact:") :])
                if not entry:
                    raise GateUsageError(
                        f"Malformed whitelist {file_label}:{line_no}: "
                        "empty 'exact:' entry"
                    )
                exact.add(entry)
                continue
            if lowered.startswith("literal:"):
                entry = normalize_line_text(stripped[len("literal:") :])
                if not entry:
                    raise GateUsageError(
                        f"Malformed whitelist {file_label}:{line_no}: "
                        "empty 'literal:' entry"
                    )
                literals.add(entry)
                continue

            normalized = normalize_line_text(stripped)
            exact.add(normalized)
            if GUID_RE.match(normalized):
                literals.add(normalized)

    # Sort literals longest-first so overlapping entries mask deterministically.
    ordered_literals = tuple(sorted(literals, key=lambda s: (-len(s), s)))
    return Whitelist(
        exact=frozenset(exact),
        literals=ordered_literals,
        source_count=len(files),
    )


def is_line_whitelisted(
    normalized: str,
    whitelist: Whitelist,
    min_line_len: int,
) -> bool:
    """Return True if a normalized source line is exempted by the whitelist.

    Exact entries exempt matching full normalized lines. Literal entries (and
    standalone GUIDs) only exempt a line when stripping the whitelisted
    literal(s) reduces the remaining content below ``min_line_len``, preventing
    a single contract identifier from masking a copied multi-token code line.
    """
    if normalized in whitelist.exact:
        return True
    if not whitelist.literals:
        return False

    residual = normalized
    matched_any = False
    for literal in whitelist.literals:
        if literal in residual:
            residual = residual.replace(literal, "")
            matched_any = True
    if matched_any:
        residual = normalize_line_text(residual)
        if len(residual) < min_line_len:
            return True
    return False


def index_upstream(
    upstream_dir: Path,
    min_line_len: int,
    include_abs_paths: bool,
) -> tuple[dict[str, str], int]:
    """Index normalized non-trivial lines from ``upstream_dir``.

    Returns ``(line_to_upstream_relpath, upstream_files_indexed)``.
    """
    index: dict[str, str] = {}
    upstream_files = _discover_source_files(upstream_dir)
    for path in upstream_files:
        rel_path = (
            str(path.resolve())
            if include_abs_paths
            else path.relative_to(upstream_dir).as_posix()
        )
        content = _read_source_text(path)
        for item in extract_normalized_lines(content, path.suffix.lower(), min_line_len):
            index.setdefault(item.text, rel_path)
    return index, len(upstream_files)


def _detect_repo_root(start_dir: Path) -> Path | None:
    """Return the enclosing git top-level directory, or None if outside git."""
    probe = start_dir if start_dir.exists() else Path.cwd()
    if probe.is_file():
        probe = probe.parent
    try:
        proc = subprocess.run(
            ["git", "-C", str(probe), "rev-parse", "--show-toplevel"],
            capture_output=True,
            text=True,
            encoding="utf-8",
            errors="replace",
            check=False,
        )
    except OSError:
        return None
    if proc.returncode != 0:
        return None
    out = proc.stdout.strip()
    return Path(out).resolve() if out else None


def _format_display_path(
    path: Path,
    repo_root: Path | None,
    fallback_base: Path | None,
    include_abs_paths: bool,
) -> str:
    """Format a path as repo-relative POSIX path unless absolute paths opted in."""
    resolved = path.resolve()
    if include_abs_paths:
        return str(resolved)
    if repo_root is not None:
        try:
            return resolved.relative_to(repo_root).as_posix()
        except ValueError:
            pass
    if fallback_base is not None:
        try:
            rel = resolved.relative_to(fallback_base.resolve()).as_posix()
            return rel if rel else resolved.name
        except ValueError:
            pass
    return resolved.name


def _is_within(child: Path, parent: Path) -> bool:
    """Return True if ``child`` resolves inside ``parent``."""
    try:
        child.resolve().relative_to(parent.resolve())
        return True
    except ValueError:
        return False


def _collect_git_diff_lines(
    repo_root: Path,
    target_dir: Path,
    git_base: str,
    git_head: str,
) -> tuple[list[Path], dict[Path, set[int]]]:
    """Return touched files and added 1-based line numbers under ``target_dir``."""
    if not _is_within(target_dir, repo_root):
        raise GateUsageError(
            "Target directory must lie inside the git repository when using --git-base"
        )
    target_rel = target_dir.resolve().relative_to(repo_root.resolve()).as_posix()
    cmd = [
        "git",
        "-c",
        "core.quotepath=false",
        "-C",
        str(repo_root),
        "diff",
        "--unified=0",
        "--no-color",
        "--no-ext-diff",
        "--diff-filter=ACMR",
        f"{git_base}...{git_head}",
        "--",
        target_rel,
    ]
    try:
        proc = subprocess.run(
            cmd,
            capture_output=True,
            text=True,
            encoding="utf-8",
            errors="replace",
            check=False,
        )
    except OSError as exc:
        raise GateUsageError(f"Failed to invoke git: {exc}") from exc

    if proc.returncode != 0:
        err = proc.stderr.strip() or f"git diff exited with code {proc.returncode}"
        raise GateUsageError(f"git diff failed: {err}")

    added_lines: dict[Path, set[int]] = {}
    current_path: Path | None = None
    next_new_line = 0

    for line in proc.stdout.splitlines():
        if line.startswith("+++ "):
            target_token = line[4:].strip()
            if target_token == "/dev/null":
                current_path = None
                continue
            if target_token.startswith("b/"):
                target_token = target_token[2:]
            candidate = (repo_root / target_token).resolve()
            if (
                candidate.is_file()
                and _is_within(candidate, target_dir)
                and candidate.suffix.lower() in SOURCE_EXTENSIONS
                and candidate.name.lower() != WHITELIST_FILENAME
                and not any(
                    part in IGNORED_DIRS
                    for part in candidate.relative_to(target_dir.resolve()).parts[:-1]
                )
            ):
                current_path = candidate
                added_lines.setdefault(candidate, set())
            else:
                current_path = None
            continue

        if line.startswith("@@ "):
            match = DIFF_HUNK_RE.match(line)
            if match:
                next_new_line = int(match.group(1))
            continue

        if current_path is None:
            continue

        if line.startswith("+") and not line.startswith("+++"):
            added_lines[current_path].add(next_new_line)
            next_new_line += 1

    touched_files = sorted(
        added_lines.keys(),
        key=lambda p: p.relative_to(target_dir.resolve()).as_posix().lower(),
    )
    return touched_files, added_lines


def _resolve_changed_files(
    raw_paths: Sequence[str],
    target_dir: Path,
    repo_root: Path | None,
) -> list[Path]:
    """Filter explicit ``--changed-files`` paths to existing target source files."""
    resolved_target = target_dir.resolve()
    seen: set[Path] = set()
    selected: list[Path] = []

    for raw in raw_paths:
        p = Path(raw)
        if not p.is_absolute():
            candidate_repo = (repo_root / p).resolve() if repo_root else None
            candidate_cwd = p.resolve()
            if candidate_repo is not None and candidate_repo.exists():
                p = candidate_repo
            else:
                p = candidate_cwd
        else:
            p = p.resolve()

        if not p.is_file():
            continue
        if not _is_within(p, resolved_target):
            continue
        if p.name.lower() == WHITELIST_FILENAME:
            continue
        if p.suffix.lower() not in SOURCE_EXTENSIONS:
            continue
        rel_parts = p.relative_to(resolved_target).parts
        if any(part in IGNORED_DIRS for part in rel_parts[:-1]):
            continue
        if p in seen:
            continue
        seen.add(p)
        selected.append(p)

    selected.sort(key=lambda p: p.relative_to(resolved_target).as_posix().lower())
    return selected


def _validate_ratio(value: float, flag_name: str) -> float:
    if not math.isfinite(value) or value < 0.0 or value > 1.0:
        raise GateUsageError(
            f"Invalid {flag_name}={value!r}: must be a finite float in [0.0, 1.0]"
        )
    return value


def _build_parser() -> argparse.ArgumentParser:
    parser = argparse.ArgumentParser(
        description=(
            "Check target source files against an upstream checkout for "
            "verbatim normalized line similarity outside contract whitelists."
        )
    )
    parser.add_argument(
        "--target-dir",
        default="server/src/Core",
        help="Target directory to scan (default: server/src/Core).",
    )
    parser.add_argument(
        "--upstream-dir",
        required=True,
        help="Path to the upstream checkout used for comparison.",
    )
    parser.add_argument(
        "--changed-files",
        action="extend",
        nargs="+",
        default=None,
        help="Optional explicit list of changed/added file paths to scope the scan.",
    )
    parser.add_argument(
        "--git-base",
        default=None,
        help="Optional git base ref for scoping PR added/changed lines (requires git).",
    )
    parser.add_argument(
        "--git-head",
        default=None,
        help="Optional git head ref used with --git-base (default: HEAD).",
    )
    parser.add_argument(
        "--whitelist",
        default=None,
        help=(
            "Optional path to a contract whitelist file or a directory searched "
            f"recursively for {WHITELIST_FILENAME}."
        ),
    )
    parser.add_argument(
        "--max-file-ratio",
        type=float,
        default=0.30,
        help="Maximum allowed matched ratio per scanned/new file (default: 0.30).",
    )
    parser.add_argument(
        "--max-pr-verbatim-ratio",
        type=float,
        default=0.05,
        help=(
            "Maximum allowed matched ratio across PR changed/added lines "
            "(default: 0.05)."
        ),
    )
    parser.add_argument(
        "--min-line-len",
        type=int,
        default=12,
        help="Minimum normalized line length to consider (default: 12).",
    )
    parser.add_argument(
        "--json-out",
        default=None,
        help="Optional output path for the structured JSON report.",
    )
    parser.add_argument(
        "--repo-root",
        default=None,
        help=(
            "Optional repository root used for repo-relative output paths "
            "(defaults to enclosing git top-level or current working directory)."
        ),
    )
    parser.add_argument(
        "--include-abs-paths",
        action="store_true",
        help="Emit absolute host paths in JSON output instead of repo-relative paths.",
    )
    return parser


def _write_json_report(json_out: Path, report: dict[str, object]) -> None:
    try:
        json_out.parent.mkdir(parents=True, exist_ok=True)
        json_out.write_text(
            json.dumps(report, indent=2, sort_keys=False) + "\n",
            encoding="utf-8",
        )
    except OSError as exc:
        raise GateUsageError(f"Failed to write JSON report {json_out.name}: {exc}") from exc


def _render_human_summary(report: dict[str, object]) -> str:
    status = str(report["status"]).upper()
    summary = report["summary"]
    assert isinstance(summary, dict)
    thresholds = report["thresholds"]
    assert isinstance(thresholds, dict)
    lines = [
        f"Similarity gate: {status}",
        f"  Mode: {report['mode']} | Target: {report['target_dir']} | "
        f"Upstream: {report['upstream_ref']}",
        f"  Indexed upstream: {summary['upstream_files_indexed']} files, "
        f"{summary['upstream_unique_lines_indexed']} unique non-trivial lines",
        f"  Whitelist: {summary['whitelist_entries_exact']} exact entries, "
        f"{summary['whitelist_entries_literals']} literal entries",
        f"  Scanned files: {summary['scanned_files']} "
        f"(failing: {summary['failing_files']}, "
        f"max file ratio: {thresholds['max_file_ratio']:.2%})",
        f"  PR/aggregate verbatim: {summary['pr_matched_lines']} / "
        f"{summary['pr_compared_lines']} "
        f"({summary['pr_verbatim_ratio']:.2%}, "
        f"max: {thresholds['max_pr_verbatim_ratio']:.2%})",
        f"  Message: {report['message']}",
    ]

    failures = report["failures"]
    if isinstance(failures, list) and failures:
        lines.append("  Failures:")
        for failure in failures:
            lines.append(f"    - {failure}")

    files = report["files"]
    if isinstance(files, list):
        failing_entries = [f for f in files if f.get("exceeds_file_threshold")]
        matching_entries = [
            f for f in files if not f.get("exceeds_file_threshold") and f.get("matched_lines", 0) > 0
        ]
        for entry in failing_entries + matching_entries:
            marker = "FAIL" if entry.get("exceeds_file_threshold") else "INFO"
            lines.append(
                f"  [{marker}] {entry['path']}: "
                f"{entry['matched_lines']}/{entry['compared_lines']} "
                f"({entry['ratio']:.2%}), "
                f"whitelisted={entry['whitelisted_lines']}, "
                f"pr={entry['pr_matched_lines']}/{entry['pr_compared_lines']}"
            )
            for sample in entry.get("sample_matches", []):
                lines.append(
                    f"      L{sample['line']} ~= {sample['upstream_path']}: "
                    f"{sample['text']}"
                )

    return "\n".join(lines)


def _evaluate(args: argparse.Namespace) -> tuple[int, dict[str, object]]:
    max_file_ratio = _validate_ratio(args.max_file_ratio, "--max-file-ratio")
    max_pr_verbatim_ratio = _validate_ratio(
        args.max_pr_verbatim_ratio, "--max-pr-verbatim-ratio"
    )
    if args.min_line_len < 1:
        raise GateUsageError(
            f"Invalid --min-line-len={args.min_line_len}: must be >= 1"
        )
    if args.changed_files is not None and args.git_base is not None:
        raise GateUsageError(
            "Options --changed-files and --git-base are mutually exclusive"
        )
    if args.git_head is not None and args.git_base is None:
        raise GateUsageError("Option --git-head requires --git-base")

    upstream_dir = Path(args.upstream_dir)
    if not upstream_dir.exists() or not upstream_dir.is_dir():
        raise GateUsageError(
            f"Upstream directory does not exist or is not a directory: {upstream_dir.name}"
        )

    target_dir = Path(args.target_dir)
    if target_dir.exists() and not target_dir.is_dir():
        raise GateUsageError(
            f"Target path exists but is not a directory: {target_dir.name}"
        )

    repo_root: Path | None
    if args.repo_root is not None:
        candidate_root = Path(args.repo_root)
        if not candidate_root.exists() or not candidate_root.is_dir():
            raise GateUsageError(
                f"Repository root does not exist or is not a directory: {candidate_root.name}"
            )
        repo_root = candidate_root.resolve()
    else:
        repo_root = _detect_repo_root(target_dir) or Path.cwd().resolve()

    whitelist_path = Path(args.whitelist) if args.whitelist is not None else None
    whitelist = load_whitelist(whitelist_path)

    if args.git_base is not None:
        mode = "git_diff"
    elif args.changed_files is not None:
        mode = "changed_files"
    else:
        mode = "full"

    target_display = _format_display_path(
        target_dir, repo_root, None, args.include_abs_paths
    )
    upstream_display = _format_display_path(
        upstream_dir, repo_root, None, args.include_abs_paths
    )

    def build_base_report(
        status: str,
        exit_code: int,
        message: str,
        upstream_files_indexed: int = 0,
        upstream_unique_lines_indexed: int = 0,
        file_reports: Sequence[FileReport] = (),
        failures: Sequence[str] = (),
        total_non_trivial: int = 0,
        total_whitelisted: int = 0,
        total_compared: int = 0,
        total_matched: int = 0,
        pr_compared: int = 0,
        pr_matched: int = 0,
        pr_ratio: float = 0.0,
        pr_exceeded: bool = False,
    ) -> dict[str, object]:
        failing_files = sum(1 for fr in file_reports if fr.exceeds_file_threshold)
        return {
            "schema_version": SCHEMA_VERSION,
            "status": status,
            "exit_code": exit_code,
            "mode": mode,
            "target_dir": target_display,
            "upstream_ref": upstream_display,
            "thresholds": {
                "max_file_ratio": max_file_ratio,
                "max_pr_verbatim_ratio": max_pr_verbatim_ratio,
                "min_line_len": args.min_line_len,
            },
            "summary": {
                "scanned_files": len(file_reports),
                "failing_files": failing_files,
                "total_non_trivial_lines": total_non_trivial,
                "whitelisted_lines": total_whitelisted,
                "compared_lines": total_compared,
                "matched_lines": total_matched,
                "pr_compared_lines": pr_compared,
                "pr_matched_lines": pr_matched,
                "pr_verbatim_ratio": round(pr_ratio, 6),
                "pr_threshold_exceeded": pr_exceeded,
                "whitelist_entries_exact": len(whitelist.exact),
                "whitelist_entries_literals": len(whitelist.literals),
                "upstream_files_indexed": upstream_files_indexed,
                "upstream_unique_lines_indexed": upstream_unique_lines_indexed,
            },
            "failures": list(failures),
            "files": [
                {
                    "path": fr.path,
                    "non_trivial_lines": fr.non_trivial_lines,
                    "whitelisted_lines": fr.whitelisted_lines,
                    "compared_lines": fr.compared_lines,
                    "matched_lines": fr.matched_lines,
                    "ratio": round(fr.ratio, 6),
                    "exceeds_file_threshold": fr.exceeds_file_threshold,
                    "pr_compared_lines": fr.pr_compared_lines,
                    "pr_matched_lines": fr.pr_matched_lines,
                    "sample_matches": [
                        {
                            "line": m.line,
                            "text": m.text,
                            "upstream_path": m.upstream_path,
                        }
                        for m in fr.sample_matches
                    ],
                }
                for fr in file_reports
            ],
            "message": message,
        }

    # Resolve target files early, while still having validated upstream & whitelist.
    added_lines_by_file: dict[Path, set[int]] | None = None
    if not target_dir.exists():
        message = (
            f"No target source directory found at {target_display}; "
            "skipping similarity gate."
        )
        return 0, build_base_report("skipped_empty", 0, message)

    if mode == "git_diff":
        git_head = args.git_head or "HEAD"
        git_root = _detect_repo_root(target_dir)
        if git_root is None:
            raise GateUsageError(
                "Target directory is not inside a git repository for --git-base"
            )
        target_files, added_lines_by_file = _collect_git_diff_lines(
            git_root, target_dir, args.git_base, git_head
        )
    elif mode == "changed_files":
        target_files = _resolve_changed_files(
            args.changed_files or [], target_dir, repo_root
        )
    else:
        target_files = _discover_source_files(target_dir)

    if not target_files:
        exts = ", ".join(sorted(SOURCE_EXTENSIONS))
        message = (
            f"No eligible source files to scan under {target_display} "
            f"(extensions: {exts}); skipping similarity gate."
        )
        return 0, build_base_report("skipped_empty", 0, message)

    upstream_index, upstream_files_indexed = index_upstream(
        upstream_dir.resolve(), args.min_line_len, args.include_abs_paths
    )

    file_reports: list[FileReport] = []
    failures: list[str] = []
    total_non_trivial = 0
    total_whitelisted = 0
    total_compared = 0
    total_matched = 0
    pr_compared = 0
    pr_matched = 0

    for file_path in target_files:
        display_path = _format_display_path(
            file_path, repo_root, target_dir, args.include_abs_paths
        )
        content = _read_source_text(file_path)
        extracted = extract_normalized_lines(
            content, file_path.suffix.lower(), args.min_line_len
        )
        scoped_lines = (
            added_lines_by_file.get(file_path.resolve(), set())
            if added_lines_by_file is not None
            else None
        )

        f_non_trivial = len(extracted)
        f_whitelisted = 0
        f_compared = 0
        f_matched = 0
        f_pr_compared = 0
        f_pr_matched = 0
        samples: list[SampleMatch] = []

        for item in extracted:
            if is_line_whitelisted(item.text, whitelist, args.min_line_len):
                f_whitelisted += 1
                continue

            f_compared += 1
            in_pr_scope = scoped_lines is None or item.line_number in scoped_lines
            if in_pr_scope:
                f_pr_compared += 1

            upstream_match = upstream_index.get(item.text)
            if upstream_match is not None:
                f_matched += 1
                if in_pr_scope:
                    f_pr_matched += 1
                if len(samples) < MAX_SAMPLE_MATCHES_PER_FILE:
                    samples.append(
                        SampleMatch(
                            line=item.line_number,
                            text=item.text,
                            upstream_path=upstream_match,
                        )
                    )

        ratio = (f_matched / f_compared) if f_compared > 0 else 0.0
        exceeds = f_compared > 0 and ratio > max_file_ratio
        if exceeds:
            failures.append(
                f"{display_path}: file match ratio {ratio:.2%} "
                f"({f_matched}/{f_compared}) exceeds limit {max_file_ratio:.2%}"
            )

        file_reports.append(
            FileReport(
                path=display_path,
                non_trivial_lines=f_non_trivial,
                whitelisted_lines=f_whitelisted,
                compared_lines=f_compared,
                matched_lines=f_matched,
                ratio=ratio,
                exceeds_file_threshold=exceeds,
                pr_compared_lines=f_pr_compared,
                pr_matched_lines=f_pr_matched,
                sample_matches=samples,
            )
        )

        total_non_trivial += f_non_trivial
        total_whitelisted += f_whitelisted
        total_compared += f_compared
        total_matched += f_matched
        pr_compared += f_pr_compared
        pr_matched += f_pr_matched

    pr_ratio = (pr_matched / pr_compared) if pr_compared > 0 else 0.0
    pr_exceeded = pr_compared > 0 and pr_ratio > max_pr_verbatim_ratio
    if pr_exceeded:
        failures.append(
            f"PR/aggregate verbatim ratio {pr_ratio:.2%} "
            f"({pr_matched}/{pr_compared}) exceeds limit {max_pr_verbatim_ratio:.2%}"
        )

    if failures:
        status = "fail"
        exit_code = 1
        message = f"Similarity gate failed with {len(failures)} violation(s)."
    else:
        status = "pass"
        exit_code = 0
        message = "All similarity thresholds passed."

    return exit_code, build_base_report(
        status=status,
        exit_code=exit_code,
        message=message,
        upstream_files_indexed=upstream_files_indexed,
        upstream_unique_lines_indexed=len(upstream_index),
        file_reports=file_reports,
        failures=failures,
        total_non_trivial=total_non_trivial,
        total_whitelisted=total_whitelisted,
        total_compared=total_compared,
        total_matched=total_matched,
        pr_compared=pr_compared,
        pr_matched=pr_matched,
        pr_ratio=pr_ratio,
        pr_exceeded=pr_exceeded,
    )


def main(argv: Sequence[str] | None = None) -> int:
    """CLI entry point returning process exit code (0, 1, or 2)."""
    parser = _build_parser()
    try:
        args = parser.parse_args(argv)
        exit_code, report = _evaluate(args)
        if args.json_out is not None:
            _write_json_report(Path(args.json_out), report)
    except SystemExit as exc:
        if exc.code in (None, 0):
            return 0
        return 2
    except GateUsageError as exc:
        print(f"Similarity gate error: {exc}", file=sys.stderr)
        return 2

    print(_render_human_summary(report))
    return exit_code


if __name__ == "__main__":
    raise SystemExit(main())
