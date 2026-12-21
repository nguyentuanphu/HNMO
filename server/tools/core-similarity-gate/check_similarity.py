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
FS_COMMENT_EXTENSIONS = frozenset({".fs"})
VB_COMMENT_EXTENSIONS = frozenset({".vb"})
CS_DIRECTIVE_EXTENSIONS = frozenset({".cs", ".csx"})
RAW_STRING_EXTENSIONS = frozenset({".cs", ".csx", ".fs"})

IGNORED_DIRS = frozenset(
    {".git", "bin", "obj", "node_modules", "__pycache__", ".vs", ".idea"}
)
WHITELIST_FILENAME = "contract-whitelist.txt"

MIN_LITERAL_LEN = 4
MIN_LITERAL_ALNUM = 3

WHITESPACE_RE = re.compile(r"\s+")
STRICT_LINE_SPLIT_RE = re.compile(r"\r\n|\n")
PUNCTUATION_ONLY_RE = re.compile(r"^[\s{}()\[\];,.:]+$")
USING_DIRECTIVE_RE = re.compile(
    r"^(?:global\s+)?using\s+(?:static\s+)?"
    r"[A-Za-z_][A-Za-z0-9_.]*(?:\s*=\s*[A-Za-z_][A-Za-z0-9_.]*)?\s*;$"
)
GUID_PATTERN = (
    r"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-"
    r"[0-9a-fA-F]{4}-[0-9a-fA-F]{12}"
)
GUID_RE = re.compile(rf"^{GUID_PATTERN}$")
STANDALONE_GUID_CONTRACT_RE = re.compile(
    rf"^(?:"
    rf"\[(?:assembly:\s*)?(?:System\.Runtime\.InteropServices\.)?"
    rf"Guid(?:Attribute)?\(\s*\"(?P<attr>{GUID_PATTERN})\"\s*\)\]"
    rf"|(?:(?:public|private|protected|internal)\s+)?(?:static\s+)?"
    rf"(?:readonly\s+)?(?:const\s+)?(?:Guid|string|var)\s+"
    rf"[A-Za-z_][A-Za-z0-9_]*\s*=\s*"
    rf"(?:new(?:\s+Guid)?\s*\(\s*\"(?P<decl>{GUID_PATTERN})\"\s*\)"
    rf"|Guid\.Parse\(\s*\"(?P<parse>{GUID_PATTERN})\"\s*\)"
    rf"|\"(?P<str>{GUID_PATTERN})\")\s*;"
    rf"|new(?:\s+Guid)?\s*\(\s*\"(?P<expr>{GUID_PATTERN})\"\s*\)\s*[,;]?"
    rf")$"
)
DIFF_HUNK_RE = re.compile(r"^@@ -(\d+)(?:,(\d+))? \+(\d+)(?:,(\d+))? @@")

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
UNICODE_LINE_SEPARATORS = frozenset({0x85, 0x2028, 0x2029})

_GIT_UNQUOTE_SIMPLE = {
    "a": 0x07,
    "b": 0x08,
    "f": 0x0C,
    "n": 0x0A,
    "r": 0x0D,
    "t": 0x09,
    "v": 0x0B,
    "\\": ord("\\"),
    '"': ord('"'),
}


class GateUsageError(Exception):
    """Raised for invalid arguments, missing upstream, or malformed inputs."""


@dataclass(frozen=True)
class LiteralRule:
    """Compiled boundary-aware matcher for a single ``literal:`` whitelist entry."""

    text: str
    pattern: re.Pattern[str]


@dataclass(frozen=True)
class Whitelist:
    """Loaded contract whitelist entries."""

    exact: frozenset[str] = field(default_factory=frozenset)
    literals: tuple[LiteralRule, ...] = ()
    guids: frozenset[str] = field(default_factory=frozenset)
    source_count: int = 0


@dataclass
class LexerState:
    """Cross-line comment and multiline-string lexer state."""

    block_comment_depth: int = 0
    in_verbatim_string: bool = False
    raw_string_quotes: int = 0
    in_sql_single_string: bool = False
    in_sql_double_string: bool = False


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


@dataclass
class GitDiffScope:
    """Tracked diff scope for a single repo-relative file path."""

    repo_rel_path: str
    added_lines: set[int] = field(default_factory=set)
    is_full_copy: bool = False


def _configure_stdio() -> None:
    """Ensure stdout/stderr never crash on unencodable chars (e.g., Windows cp1252)."""
    for stream in (sys.stdout, sys.stderr):
        reconfigure = getattr(stream, "reconfigure", None)
        if callable(reconfigure):
            try:
                reconfigure(errors="replace")
            except (AttributeError, OSError, ValueError):
                pass


def _split_strict_lines(text: str) -> list[str]:
    """Split text strictly on CRLF or LF, ignoring other Unicode separators."""
    if not text:
        return []
    lines = STRICT_LINE_SPLIT_RE.split(text)
    if lines and lines[-1] == "":
        lines.pop()
    return lines


def normalize_line_text(text: str) -> str:
    """Strip outer whitespace and collapse internal whitespace runs."""
    return WHITESPACE_RE.sub(" ", text).strip()


def _count_consecutive(line: str, start: int, target: str) -> int:
    end = start
    n = len(line)
    while end < n and line[end] == target:
        end += 1
    return end - start


def _strip_comments_from_line(
    line: str,
    ext: str,
    state: LexerState,
) -> tuple[str, LexerState]:
    """Strip comments while persisting multiline comment and string state.

    Handles:
    - ``.cs`` / ``.csx``: ``//``, ``/* ... */``, ``@"..."``, ``@$"..."``,
      ``$@"..."``, C# 11 raw strings (``\"\"\"...\"\"\"``), and ``\\`` escapes.
    - ``.proto``: ``//``, ``/* ... */``, and ``\\``-escaped strings.
    - ``.sql``: ``--``, ``/* ... */``, multiline ``'...'`` with ``''`` escapes,
      and multiline ``"..."`` with ``""`` escapes.
    - ``.fs``: ``//``, nested ``(* ... *)``, triple-quoted ``\"\"\"...\"\"\"``,
      and ``\\``-escaped strings (without treating type variables like ``'a`` as
      character literals).
    - ``.vb``: ``'`` single-line comments and ``"..."`` with ``""`` escapes.

    Closing a block comment emits a single space so adjacent tokens
    (``var/**/x``) do not merge into ``varx``.
    """
    use_c_comments = ext in C_STYLE_COMMENT_EXTENSIONS
    use_sql_comments = ext in SQL_COMMENT_EXTENSIONS
    use_fs_comments = ext in FS_COMMENT_EXTENSIONS
    use_vb_comments = ext in VB_COMMENT_EXTENSIONS
    use_cs_strings = ext in CS_DIRECTIVE_EXTENSIONS
    use_raw_strings = ext in RAW_STRING_EXTENSIONS

    if not (
        use_c_comments
        or use_sql_comments
        or use_fs_comments
        or use_vb_comments
    ):
        return line, state

    out: list[str] = []
    i = 0
    n = len(line)
    in_double_string = False
    in_single_string = False

    while i < n:
        ch = line[i]
        nxt = line[i + 1] if i + 1 < n else ""
        nxt2 = line[i + 2] if i + 2 < n else ""

        if state.block_comment_depth > 0:
            if use_fs_comments:
                if ch == "(" and nxt == "*":
                    state.block_comment_depth += 1
                    i += 2
                    continue
                if ch == "*" and nxt == ")":
                    state.block_comment_depth -= 1
                    if state.block_comment_depth == 0:
                        out.append(" ")
                    i += 2
                    continue
            else:
                if ch == "*" and nxt == "/":
                    state.block_comment_depth = 0
                    out.append(" ")
                    i += 2
                    continue
            i += 1
            continue

        if state.raw_string_quotes > 0:
            if ch == '"':
                run_len = _count_consecutive(line, i, '"')
                out.append(line[i : i + run_len])
                i += run_len
                if run_len >= state.raw_string_quotes:
                    state.raw_string_quotes = 0
                continue
            out.append(ch)
            i += 1
            continue

        if state.in_verbatim_string:
            out.append(ch)
            if ch == '"':
                if nxt == '"':
                    out.append(nxt)
                    i += 2
                    continue
                state.in_verbatim_string = False
            i += 1
            continue

        if state.in_sql_single_string:
            out.append(ch)
            if ch == "'":
                if nxt == "'":
                    out.append(nxt)
                    i += 2
                    continue
                state.in_sql_single_string = False
            i += 1
            continue

        if state.in_sql_double_string:
            out.append(ch)
            if ch == '"':
                if nxt == '"':
                    out.append(nxt)
                    i += 2
                    continue
                state.in_sql_double_string = False
            i += 1
            continue

        if in_double_string:
            out.append(ch)
            if use_vb_comments:
                if ch == '"':
                    if nxt == '"':
                        out.append(nxt)
                        i += 2
                        continue
                    in_double_string = False
                i += 1
                continue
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
            if ch == "\\" and i + 1 < n:
                out.append(nxt)
                i += 2
                continue
            if ch == "'":
                in_single_string = False
            i += 1
            continue

        # Comment starts outside strings.
        if (use_c_comments or use_fs_comments) and ch == "/" and nxt == "/":
            break
        if use_sql_comments and ch == "-" and nxt == "-":
            break
        if use_vb_comments and ch == "'":
            break
        if (use_c_comments or use_sql_comments) and ch == "/" and nxt == "*":
            state.block_comment_depth = 1
            i += 2
            continue
        if use_fs_comments and ch == "(" and nxt == "*":
            state.block_comment_depth = 1
            i += 2
            continue

        # String starts.
        if use_cs_strings:
            if ch == "@" and nxt == '"':
                state.in_verbatim_string = True
                out.append('@"')
                i += 2
                continue
            if (
                (ch == "@" and nxt == "$" and nxt2 == '"')
                or (ch == "$" and nxt == "@" and nxt2 == '"')
            ):
                state.in_verbatim_string = True
                out.append(line[i : i + 3])
                i += 3
                continue

        if use_raw_strings and ch == '"':
            run_len = _count_consecutive(line, i, '"')
            if run_len >= 3:
                state.raw_string_quotes = run_len
                out.append(line[i : i + run_len])
                i += run_len
                continue

        if use_sql_comments:
            if ch == "'":
                state.in_sql_single_string = True
                out.append(ch)
                i += 1
                continue
            if ch == '"':
                state.in_sql_double_string = True
                out.append(ch)
                i += 1
                continue

        if ch == '"':
            in_double_string = True
            out.append(ch)
            i += 1
            continue

        if ch == "'" and use_c_comments:
            in_single_string = True
            out.append(ch)
            i += 1
            continue

        if ch == "'" and use_fs_comments:
            # F# char literals look like 'a' or '\n'; skip type variables like 'a.
            if (nxt == "\\" and i + 3 < n and line[i + 3] == "'") or (
                i + 2 < n and line[i + 2] == "'"
            ):
                in_single_string = True
                out.append(ch)
                i += 1
                continue

        out.append(ch)
        i += 1

    return "".join(out), state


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
    state = LexerState()

    for line_number, raw_line in enumerate(_split_strict_lines(content), start=1):
        stripped_code, state = _strip_comments_from_line(raw_line, ext, state)
        normalized = normalize_line_text(stripped_code)
        if is_trivial_line(normalized, ext):
            continue
        if len(normalized) < min_line_len:
            continue
        results.append(NormalizedLine(line_number=line_number, text=normalized))

    return results


def _read_source_text(path: Path) -> str:
    """Read source text preserving exact line endings and tolerating legacy bytes."""
    with path.open("r", encoding="utf-8-sig", errors="replace", newline="") as fh:
        return fh.read()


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


def _is_word_char(ch: str) -> bool:
    return ch.isalnum() or ch == "_"


def _compile_literal_rule(entry: str) -> LiteralRule:
    """Compile a boundary-aware regex for a validated literal whitelist entry."""
    prefix = r"(?<![A-Za-z0-9_])" if _is_word_char(entry[0]) else ""
    suffix = r"(?![A-Za-z0-9_])" if _is_word_char(entry[-1]) else ""
    flags = re.IGNORECASE if GUID_RE.match(entry) else 0
    return LiteralRule(
        text=entry,
        pattern=re.compile(f"{prefix}{re.escape(entry)}{suffix}", flags),
    )


def _validate_whitelist_line(raw_line: str, file_label: str, line_no: int) -> None:
    """Reject control characters and Unicode line separators in whitelist files."""
    for ch in raw_line:
        code = ord(ch)
        if (
            (code < 32 and ch != "\t")
            or (0x7F <= code <= 0x9F)
            or code in UNICODE_LINE_SEPARATORS
        ):
            raise GateUsageError(
                f"Malformed whitelist {file_label}:{line_no}: "
                f"unexpected control character U+{code:04X}"
            )


def _validate_literal_entry(entry: str, file_label: str, line_no: int) -> None:
    if not entry:
        raise GateUsageError(
            f"Malformed whitelist {file_label}:{line_no}: empty 'literal:' entry"
        )
    if len(entry) < MIN_LITERAL_LEN:
        raise GateUsageError(
            f"Malformed whitelist {file_label}:{line_no}: "
            f"'literal:' entry must be at least {MIN_LITERAL_LEN} characters"
        )
    if sum(ch.isalnum() for ch in entry) < MIN_LITERAL_ALNUM:
        raise GateUsageError(
            f"Malformed whitelist {file_label}:{line_no}: "
            f"'literal:' entry must contain at least {MIN_LITERAL_ALNUM} "
            "alphanumeric characters"
        )


def load_whitelist(whitelist_path: Path | None) -> Whitelist:
    """Load exact lines, contract literals, and GUIDs from a file or directory.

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
                and not any(
                    part in IGNORED_DIRS
                    for part in p.relative_to(whitelist_path).parts[:-1]
                )
            ),
            key=lambda p: p.relative_to(whitelist_path).as_posix().lower(),
        )
    else:
        raise GateUsageError(
            f"Whitelist path is neither file nor directory: {whitelist_path.name}"
        )

    exact: set[str] = set()
    literal_texts: set[str] = set()
    guids: set[str] = set()

    for wf in files:
        file_label = wf.name
        try:
            with wf.open("r", encoding="utf-8-sig", newline="") as fh:
                content = fh.read()
        except UnicodeDecodeError as exc:
            raise GateUsageError(
                f"Malformed whitelist {file_label}: invalid UTF-8 ({exc.reason})"
            ) from exc
        except OSError as exc:
            raise GateUsageError(f"Unable to read whitelist {file_label}: {exc}") from exc

        for line_no, raw_line in enumerate(_split_strict_lines(content), start=1):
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
                if GUID_RE.match(entry):
                    guids.add(entry.lower())
                continue
            if lowered.startswith("literal:"):
                entry = normalize_line_text(stripped[len("literal:") :])
                _validate_literal_entry(entry, file_label, line_no)
                if GUID_RE.match(entry):
                    guids.add(entry.lower())
                    literal_texts.add(entry.lower())
                else:
                    literal_texts.add(entry)
                continue

            normalized = normalize_line_text(stripped)
            exact.add(normalized)
            if GUID_RE.match(normalized):
                guid_lower = normalized.lower()
                guids.add(guid_lower)
                literal_texts.add(guid_lower)

    ordered_literals = tuple(
        _compile_literal_rule(text)
        for text in sorted(literal_texts, key=lambda s: (-len(s), s))
    )
    return Whitelist(
        exact=frozenset(exact),
        literals=ordered_literals,
        guids=frozenset(guids),
        source_count=len(files),
    )


def _matches_standalone_guid_contract(normalized: str, guids: frozenset[str]) -> bool:
    if not guids:
        return False
    match = STANDALONE_GUID_CONTRACT_RE.match(normalized)
    if not match:
        return False
    found = (
        match.group("attr")
        or match.group("decl")
        or match.group("parse")
        or match.group("str")
        or match.group("expr")
    )
    return found is not None and found.lower() in guids


def is_line_whitelisted(
    normalized: str,
    whitelist: Whitelist,
    min_line_len: int,
) -> bool:
    """Return True if a normalized source line is exempted by the whitelist.

    Exact entries match full normalized lines (standalone GUID entries match
    case-insensitively inside ``[Guid("...")]``, ``[GuidAttribute("...")]``,
    and standalone ``new Guid("...")`` / declaration lines). Each ``literal:``
    entry is evaluated independently on token/identifier boundaries and only
    exempts a line when stripping that single literal reduces the remaining
    content below ``min_line_len``, preventing multiple unrelated literals from
    masking a copied formula or multi-token logic line.
    """
    if normalized in whitelist.exact:
        return True
    if _matches_standalone_guid_contract(normalized, whitelist.guids):
        return True
    if not whitelist.literals:
        return False

    for rule in whitelist.literals:
        residual, count = rule.pattern.subn("", normalized)
        if count > 0 and len(normalize_line_text(residual)) < min_line_len:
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
            check=False,
        )
    except OSError:
        return None
    if proc.returncode != 0:
        return None
    out = proc.stdout.decode("utf-8", errors="replace").strip()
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


def _unquote_git_path(token: str) -> str:
    """Decode git C-quoted path tokens (handling ``\"``, ``\\``, ``\\t``, octal)."""
    if len(token) < 2 or token[0] != '"' or token[-1] != '"':
        return token

    raw = bytearray()
    inner = token[1:-1]
    i = 0
    n = len(inner)
    while i < n:
        ch = inner[i]
        if ch != "\\" or i + 1 >= n:
            raw.extend(ch.encode("utf-8"))
            i += 1
            continue
        nxt = inner[i + 1]
        if nxt in _GIT_UNQUOTE_SIMPLE:
            raw.append(_GIT_UNQUOTE_SIMPLE[nxt])
            i += 2
            continue
        if (
            i + 3 < n
            and "0" <= inner[i + 1] <= "7"
            and "0" <= inner[i + 2] <= "7"
            and "0" <= inner[i + 3] <= "7"
        ):
            raw.append(int(inner[i + 1 : i + 4], 8))
            i += 4
            continue
        raw.extend(nxt.encode("utf-8"))
        i += 2
    return raw.decode("utf-8", errors="replace")


def _normalize_target_repo_rel(repo_rel: str, target_rel: str) -> str | None:
    """Validate and normalize a git repo-relative path inside ``target_rel``."""
    norm = repo_rel.replace("\\", "/")
    if norm.startswith("./"):
        norm = norm[2:]
    if norm.startswith("/"):
        return None
    parts = norm.split("/")
    if not parts or any(part in ("", ".", "..") for part in parts):
        return None

    clean_target = target_rel.strip("/")
    if clean_target in ("", "."):
        sub_parts = parts
    else:
        target_parts = clean_target.split("/")
        if len(parts) <= len(target_parts):
            return None
        prefix = parts[: len(target_parts)]
        if sys.platform == "win32":
            if [p.lower() for p in prefix] != [t.lower() for t in target_parts]:
                return None
        elif prefix != target_parts:
            return None
        sub_parts = parts[len(target_parts) :]

    if any(part in IGNORED_DIRS for part in sub_parts[:-1]):
        return None
    filename = sub_parts[-1]
    if filename.lower() == WHITELIST_FILENAME:
        return None
    ext_idx = filename.rfind(".")
    if ext_idx < 0 or filename[ext_idx:].lower() not in SOURCE_EXTENSIONS:
        return None
    return "/".join(parts)


def _strip_dst_prefix(token: str) -> str:
    unquoted = _unquote_git_path(token)
    if unquoted == "/dev/null":
        return "/dev/null"
    if unquoted.startswith("b/"):
        return unquoted[2:]
    return unquoted


def _read_git_blob(repo_root: Path, git_ref: str, repo_rel_path: str) -> str:
    """Read file content at ``<git_ref>:<repo_rel_path>`` from git object storage."""
    cmd = ["git", "-C", str(repo_root), "show", f"{git_ref}:{repo_rel_path}"]
    try:
        proc = subprocess.run(cmd, capture_output=True, check=False)
    except OSError as exc:
        raise GateUsageError(f"Failed to invoke git show: {exc}") from exc
    if proc.returncode != 0:
        err = (
            proc.stderr.decode("utf-8", errors="replace").strip()
            or f"git show exited with code {proc.returncode}"
        )
        raise GateUsageError(f"git show failed for {repo_rel_path}: {err}")
    return proc.stdout.decode("utf-8-sig", errors="replace")


def _collect_git_diff_scopes(
    repo_root: Path,
    target_dir: Path,
    git_base: str,
    git_head: str,
) -> list[GitDiffScope]:
    """Parse ``git diff`` safely and return scoped repo-relative paths and hunks.

    - Forces ``diff.noprefix=false``, ``diff.mnemonicPrefix=false``, and explicit
      ``a/`` / ``b/`` prefixes.
    - Tracks remaining hunk line counts so added lines starting with ``++ ``
      (rendered as ``+++ ...``) are never misread as diff headers.
    - Decodes raw bytes strictly on CRLF/LF so embedded Unicode separators never
      shift line numbers.
    - Includes pure 100%-similarity renames (checked against ``max_file_ratio``)
      and copies (``is_full_copy=True``, checked against both thresholds).
    """
    if not _is_within(target_dir, repo_root):
        raise GateUsageError(
            "Target directory must lie inside the git repository when using --git-base"
        )
    target_rel = target_dir.resolve().relative_to(repo_root.resolve()).as_posix()
    cmd = [
        "git",
        "-c",
        "core.quotepath=false",
        "-c",
        "diff.noprefix=false",
        "-c",
        "diff.mnemonicPrefix=false",
        "-C",
        str(repo_root),
        "diff",
        "--unified=0",
        "--no-color",
        "--no-ext-diff",
        "--find-renames",
        "--find-copies",
        "--src-prefix=a/",
        "--dst-prefix=b/",
        "--diff-filter=ACMR",
        f"{git_base}...{git_head}",
        "--",
        target_rel,
    ]
    try:
        proc = subprocess.run(cmd, capture_output=True, check=False)
    except OSError as exc:
        raise GateUsageError(f"Failed to invoke git: {exc}") from exc

    if proc.returncode != 0:
        err = (
            proc.stderr.decode("utf-8", errors="replace").strip()
            or f"git diff exited with code {proc.returncode}"
        )
        raise GateUsageError(f"git diff failed: {err}")

    scopes: dict[str, GitDiffScope] = {}
    current_rel: str | None = None
    in_hunk = False
    old_remaining = 0
    new_remaining = 0
    next_new_line = 0

    stdout_text = proc.stdout.decode("utf-8", errors="replace")
    for line in _split_strict_lines(stdout_text):
        if in_hunk:
            if line.startswith("+"):
                if current_rel is not None:
                    scopes[current_rel].added_lines.add(next_new_line)
                next_new_line += 1
                new_remaining -= 1
            elif line.startswith("-"):
                old_remaining -= 1
            elif line.startswith(" "):
                next_new_line += 1
                old_remaining -= 1
                new_remaining -= 1
            elif line.startswith("\\"):
                pass
            if old_remaining <= 0 and new_remaining <= 0:
                in_hunk = False
            continue

        if line.startswith("diff --git "):
            current_rel = None
            in_hunk = False
            old_remaining = 0
            new_remaining = 0
            continue

        if line.startswith("rename to "):
            candidate = _normalize_target_repo_rel(
                _unquote_git_path(line[len("rename to ") :]),
                target_rel,
            )
            if candidate is not None:
                scopes.setdefault(candidate, GitDiffScope(repo_rel_path=candidate))
                current_rel = candidate
            else:
                current_rel = None
            continue

        if line.startswith("copy to "):
            candidate = _normalize_target_repo_rel(
                _unquote_git_path(line[len("copy to ") :]),
                target_rel,
            )
            if candidate is not None:
                scope = scopes.setdefault(
                    candidate,
                    GitDiffScope(repo_rel_path=candidate, is_full_copy=True),
                )
                scope.is_full_copy = True
                current_rel = candidate
            else:
                current_rel = None
            continue

        if line.startswith("+++ "):
            dst_token = _strip_dst_prefix(line[4:])
            if dst_token == "/dev/null":
                current_rel = None
                continue
            candidate = _normalize_target_repo_rel(dst_token, target_rel)
            if candidate is not None:
                scopes.setdefault(candidate, GitDiffScope(repo_rel_path=candidate))
                current_rel = candidate
            else:
                current_rel = None
            continue

        if line.startswith("@@ "):
            match = DIFF_HUNK_RE.match(line)
            if match:
                old_remaining = int(match.group(2)) if match.group(2) is not None else 1
                next_new_line = int(match.group(3))
                new_remaining = int(match.group(4)) if match.group(4) is not None else 1
                in_hunk = old_remaining > 0 or new_remaining > 0
            continue

    return sorted(scopes.values(), key=lambda s: s.repo_rel_path.lower())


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


def _validate_git_ref(value: str, flag_name: str) -> str:
    if not value or value.startswith("-"):
        raise GateUsageError(f"Invalid {flag_name} git reference: {value!r}")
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
        with json_out.open("w", encoding="utf-8", newline="\n") as fh:
            fh.write(json.dumps(report, indent=2, sort_keys=False) + "\n")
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
            f
            for f in files
            if not f.get("exceeds_file_threshold") and f.get("matched_lines", 0) > 0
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
    if args.git_base is not None:
        _validate_git_ref(args.git_base, "--git-base")
    if args.git_head is not None:
        _validate_git_ref(args.git_head, "--git-head")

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

    scan_items: list[tuple[str, str, str, set[int] | None]] = []
    if mode == "git_diff":
        git_head = args.git_head or "HEAD"
        git_root = (
            repo_root
            if args.repo_root is not None
            else _detect_repo_root(target_dir)
        )
        if git_root is None:
            raise GateUsageError(
                "Target directory is not inside a git repository for --git-base"
            )
        scopes = _collect_git_diff_scopes(
            git_root, target_dir, args.git_base, git_head
        )
        if not scopes:
            exts = ", ".join(sorted(SOURCE_EXTENSIONS))
            message = (
                f"No eligible source files to scan under {target_display} "
                f"(extensions: {exts}); skipping similarity gate."
            )
            return 0, build_base_report("skipped_empty", 0, message)
        for scope in scopes:
            content = _read_git_blob(git_root, git_head, scope.repo_rel_path)
            display_path = (
                str((git_root / scope.repo_rel_path).resolve())
                if args.include_abs_paths
                else scope.repo_rel_path
            )
            ext = Path(scope.repo_rel_path).suffix.lower()
            scoped_lines = None if scope.is_full_copy else scope.added_lines
            scan_items.append((display_path, ext, content, scoped_lines))
    else:
        if not target_dir.exists():
            message = (
                f"No target source directory found at {target_display}; "
                "skipping similarity gate."
            )
            return 0, build_base_report("skipped_empty", 0, message)

        if mode == "changed_files":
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

        for file_path in target_files:
            display_path = _format_display_path(
                file_path, repo_root, target_dir, args.include_abs_paths
            )
            scan_items.append(
                (display_path, file_path.suffix.lower(), _read_source_text(file_path), None)
            )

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

    for display_path, ext, content, scoped_lines in scan_items:
        extracted = extract_normalized_lines(content, ext, args.min_line_len)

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
    _configure_stdio()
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
