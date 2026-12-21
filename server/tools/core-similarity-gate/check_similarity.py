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
from fnmatch import fnmatchcase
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
    r"^(?:global\s+)?using\s+"
    r"(?:"
    r"(?:static\s+)?(?:global::)?[A-Za-z_][A-Za-z0-9_.]*"
    r"|[A-Za-z_][A-Za-z0-9_]*\s*=\s*(?:global::)?[A-Za-z_][A-Za-z0-9_.<>?,\[\]\s:]*"
    r")\s*;$"
)
NAMESPACE_DIRECTIVE_RE = re.compile(
    r"^namespace\s+(?:global::)?[A-Za-z_][A-Za-z0-9_.]*(?:\s*;|\s*\{)?$"
)
CS_GENERIC_CONSTRAINT_RE = re.compile(
    r"^where\s+[A-Za-z_][A-Za-z0-9_]*\s*:\s*"
    r"(?:class\??|struct|notnull|unmanaged|default|new\s*\(\s*\)|"
    r"(?:global::)?[A-Za-z_][A-Za-z0-9_.<>?,\s]*)"
    r"(?:\s*,\s*(?:class\??|struct|notnull|unmanaged|default|new\s*\(\s*\)|"
    r"(?:global::)?[A-Za-z_][A-Za-z0-9_.<>?,\s]*))*\s*;?$"
)
CS_BASE_CTOR_FORWARD_RE = re.compile(
    r"^:\s*base\(\s*(?:[A-Za-z_][A-Za-z0-9_]*(?:\s*,\s*[A-Za-z_][A-Za-z0-9_]*)*)?\s*\)$"
)
INI_SECTION_HEADER_RE = re.compile(r"^\[[^\[\]]+\]$")
CS_ATTRIBUTE_INVOCATION_RE = re.compile(
    r"^\[(?:[A-Za-z_][A-Za-z0-9_]*\s*:\s*)?(?:global::)?[A-Za-z_][A-Za-z0-9_.]*\(.*\)\]$"
)
GUID_PATTERN = (
    r"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-"
    r"[0-9a-fA-F]{4}-[0-9a-fA-F]{12}"
)
GUID_RE = re.compile(rf"^{GUID_PATTERN}$")
GUID_SEARCH_RE = re.compile(rf"(?<![A-Za-z0-9_]){GUID_PATTERN}(?![A-Za-z0-9_])")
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
    rf"|(?:Guid\.Parse|Guid)\(\s*\"(?P<call>{GUID_PATTERN})\"\s*\)\s*[,;]?"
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
class BaselineExcludeRule:
    """Compiled matcher for a single ``--exclude-baseline`` glob/prefix entry."""

    raw: str
    has_glob: bool
    has_slash: bool
    dir_only: bool
    clean: str
    glob_regex: re.Pattern[str] | None = None


@dataclass(frozen=True)
class Whitelist:
    """Loaded contract whitelist entries."""

    exact: frozenset[str] = field(default_factory=frozenset)
    literals: tuple[LiteralRule, ...] = ()
    guids: frozenset[str] = field(default_factory=frozenset)
    symbols: frozenset[str] = field(default_factory=frozenset)
    attribute_symbols: frozenset[str] = field(default_factory=frozenset)
    string_constants: frozenset[str] = field(default_factory=frozenset)
    allow_indexer: bool = False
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
    in_enum: bool = False
    in_executable_body: bool = False
    signature_group: int = 0
    in_signature_params: bool = False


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


CS_KEYWORDS = frozenset(
    {
        "abstract",
        "as",
        "async",
        "await",
        "base",
        "bool",
        "break",
        "byte",
        "case",
        "catch",
        "char",
        "checked",
        "class",
        "const",
        "continue",
        "decimal",
        "default",
        "delegate",
        "do",
        "double",
        "else",
        "enum",
        "event",
        "explicit",
        "extern",
        "false",
        "file",
        "finally",
        "fixed",
        "float",
        "for",
        "foreach",
        "get",
        "global",
        "goto",
        "if",
        "implicit",
        "in",
        "init",
        "int",
        "interface",
        "internal",
        "is",
        "lock",
        "long",
        "namespace",
        "new",
        "notnull",
        "null",
        "nint",
        "nuint",
        "object",
        "operator",
        "out",
        "override",
        "params",
        "partial",
        "private",
        "protected",
        "public",
        "readonly",
        "record",
        "ref",
        "required",
        "return",
        "sbyte",
        "scoped",
        "sealed",
        "set",
        "short",
        "sizeof",
        "stackalloc",
        "static",
        "string",
        "struct",
        "switch",
        "this",
        "throw",
        "true",
        "try",
        "typeof",
        "uint",
        "ulong",
        "unchecked",
        "unmanaged",
        "unsafe",
        "ushort",
        "using",
        "value",
        "var",
        "virtual",
        "void",
        "volatile",
        "when",
        "where",
        "while",
        "yield",
    }
)

CS_STATEMENT_LEADING_KEYWORDS = frozenset(
    {
        "await",
        "base",
        "break",
        "case",
        "catch",
        "checked",
        "continue",
        "do",
        "else",
        "finally",
        "fixed",
        "for",
        "foreach",
        "goto",
        "if",
        "lock",
        "new",
        "return",
        "switch",
        "this",
        "throw",
        "try",
        "unchecked",
        "using",
        "var",
        "when",
        "where",
        "while",
        "yield",
    }
)

CS_MEMBER_MODIFIERS = frozenset(
    {
        "abstract",
        "async",
        "extern",
        "file",
        "internal",
        "new",
        "override",
        "partial",
        "private",
        "protected",
        "public",
        "readonly",
        "ref",
        "required",
        "sealed",
        "static",
        "unsafe",
        "virtual",
    }
)

CS_ACCESS_OR_CLASS_MODIFIERS = frozenset(
    {
        "abstract",
        "file",
        "internal",
        "new",
        "override",
        "partial",
        "private",
        "protected",
        "public",
        "required",
        "sealed",
        "static",
        "virtual",
    }
)

CS_PARAM_MODIFIERS = frozenset({"in", "out", "params", "readonly", "ref", "scoped", "this"})

CS_NAMESPACE_SCOPE_RE = re.compile(r"^namespace\b")
CS_ENUM_SCOPE_RE = re.compile(
    r"^(?:\[.*\]\s*)*(?:(?:public|protected|internal|private|file|new)\s+)*enum\s+[A-Za-z_]"
)
CS_TYPE_SCOPE_RE = re.compile(
    r"^(?:\[.*\]\s*)*(?:(?:public|protected|internal|private|abstract|sealed|"
    r"static|partial|readonly|ref|unsafe|new|file)\s+)*"
    r"(?:interface|class|struct|record(?:\s+(?:class|struct))?)\s+[A-Za-z_]"
)


def _mask_strings_for_braces(
    stripped_code: str,
    in_multiline_before: bool,
    in_multiline_after: bool,
) -> str:
    """Replace string and char literal contents with spaces for brace tracking."""
    if not stripped_code:
        return ""
    if in_multiline_before and in_multiline_after:
        return ""

    out: list[str] = []
    i = 0
    n = len(stripped_code)

    if in_multiline_before:
        # Advance past closing verbatim/raw string delimiter on this line.
        while i < n:
            if stripped_code[i] == '"':
                run = _count_consecutive(stripped_code, i, '"')
                if run >= 3:
                    i += run
                    break
                if run == 2:
                    i += 2
                    continue
                i += 1
                break
            i += 1

    while i < n:
        ch = stripped_code[i]
        nxt = stripped_code[i + 1] if i + 1 < n else ""
        nxt2 = stripped_code[i + 2] if i + 2 < n else ""

        if ch == "@" and nxt == '"':
            out.append('""')
            i += 2
            while i < n:
                if stripped_code[i] == '"':
                    if i + 1 < n and stripped_code[i + 1] == '"':
                        i += 2
                        continue
                    i += 1
                    break
                i += 1
            continue

        if (ch == "@" and nxt == "$" and nxt2 == '"') or (
            ch == "$" and nxt == "@" and nxt2 == '"'
        ):
            out.append('""')
            i += 3
            while i < n:
                if stripped_code[i] == '"':
                    if i + 1 < n and stripped_code[i + 1] == '"':
                        i += 2
                        continue
                    i += 1
                    break
                i += 1
            continue

        if ch == '"':
            run = _count_consecutive(stripped_code, i, '"')
            if run >= 3:
                out.append('""')
                i += run
                while i < n:
                    if stripped_code[i] == '"':
                        end_run = _count_consecutive(stripped_code, i, '"')
                        i += end_run
                        if end_run >= run:
                            break
                        continue
                    i += 1
                continue
            out.append('""')
            i += 1
            while i < n:
                if stripped_code[i] == "\\" and i + 1 < n:
                    i += 2
                    continue
                if stripped_code[i] == '"':
                    i += 1
                    break
                i += 1
            continue

        if ch == "'":
            out.append("''")
            i += 1
            while i < n:
                if stripped_code[i] == "\\" and i + 1 < n:
                    i += 2
                    continue
                if stripped_code[i] == "'":
                    i += 1
                    break
                i += 1
            continue

        out.append(ch)
        i += 1

    return "".join(out)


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
        if NAMESPACE_DIRECTIVE_RE.match(normalized):
            return True
        if CS_GENERIC_CONSTRAINT_RE.match(normalized):
            return True
        if CS_BASE_CTOR_FORWARD_RE.match(normalized):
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
    track_cs_scopes = ext in CS_DIRECTIVE_EXTENSIONS
    scope_stack: list[str] = []
    pending_kind: str | None = None
    paren_depth = 0
    next_sig_group = 0
    active_sig_group = 0

    for line_number, raw_line in enumerate(_split_strict_lines(content), start=1):
        in_ml_before = state.raw_string_quotes > 0 or state.in_verbatim_string
        stripped_code, state = _strip_comments_from_line(raw_line, ext, state)
        in_ml_after = state.raw_string_quotes > 0 or state.in_verbatim_string
        normalized = normalize_line_text(stripped_code)

        line_in_exec = False
        line_in_enum = False
        line_sig_group = 0
        line_in_sig_params = False
        if track_cs_scopes:
            line_in_exec = "executable" in scope_stack
            line_in_enum = bool(scope_stack) and scope_stack[-1] == "enum"
            paren_before = paren_depth
            if not line_in_exec and paren_before > 0:
                line_in_sig_params = True
                line_sig_group = active_sig_group
            masked = normalize_line_text(
                _mask_strings_for_braces(stripped_code, in_ml_before, in_ml_after)
            )
            if masked:
                if not line_in_exec and paren_depth == 0 and pending_kind is None:
                    if CS_NAMESPACE_SCOPE_RE.match(masked):
                        pending_kind = "namespace"
                    elif CS_ENUM_SCOPE_RE.match(masked):
                        pending_kind = "enum"
                    elif CS_TYPE_SCOPE_RE.match(masked):
                        pending_kind = "type"

                for ch in masked:
                    if ch == "(":
                        if not line_in_exec and paren_depth == 0:
                            next_sig_group += 1
                            active_sig_group = next_sig_group
                            if not line_in_sig_params:
                                line_sig_group = active_sig_group
                        paren_depth += 1
                    elif ch == ")":
                        paren_depth = max(0, paren_depth - 1)
                        if paren_depth == 0:
                            active_sig_group = 0
                    elif ch == ";" and paren_depth == 0:
                        pending_kind = None
                    elif ch == "{":
                        kind = (
                            pending_kind
                            if (pending_kind is not None and paren_depth == 0)
                            else "executable"
                        )
                        scope_stack.append(kind)
                        pending_kind = None
                        paren_depth = 0
                        active_sig_group = 0
                    elif ch == "}":
                        if scope_stack:
                            scope_stack.pop()
                        pending_kind = None
                        paren_depth = 0
                        active_sig_group = 0

        if is_trivial_line(normalized, ext):
            continue
        if len(normalized) < min_line_len:
            continue
        results.append(
            NormalizedLine(
                line_number=line_number,
                text=normalized,
                in_enum=line_in_enum,
                in_executable_body=line_in_exec,
                signature_group=line_sig_group,
                in_signature_params=line_in_sig_params,
            )
        )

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


def _strip_inline_whitelist_comment(text: str) -> str:
    """Strip unquoted trailing ``# ...`` comments preceded by whitespace."""
    in_double = False
    in_single = False
    i = 0
    n = len(text)
    while i < n:
        ch = text[i]
        if in_double:
            if ch == "\\" and i + 1 < n:
                i += 2
                continue
            if ch == '"':
                in_double = False
            i += 1
            continue
        if in_single:
            if ch == "\\" and i + 1 < n:
                i += 2
                continue
            if ch == "'":
                in_single = False
            i += 1
            continue
        if ch == '"':
            in_double = True
            i += 1
            continue
        if ch == "'":
            in_single = True
            i += 1
            continue
        if ch == "#" and i > 0 and text[i - 1].isspace():
            return text[:i].rstrip()
        i += 1
    return text


SIMPLE_IDENT_RE = re.compile(r"^[A-Za-z_][A-Za-z0-9_]*$")
DOTTED_IDENT_RE = re.compile(r"^[A-Za-z_][A-Za-z0-9_]*(?:\.[A-Za-z_][A-Za-z0-9_]*)+$")
INNER_GENERIC_RE = re.compile(r"<[^<>]*>")
STRING_CONST_TOKEN_RE = re.compile(r"^[A-Za-z0-9_.:/-]{4,}$")
PAREN_SUFFIX_RE = re.compile(r"^(?P<head>\S.*?)\s+\((?P<paren>[^()]*)\)$")
ASSIGNMENT_ENTRY_RE = re.compile(r"^(?P<lhs>[A-Za-z_][A-Za-z0-9_.]*)\s*=\s*[^{};]+$")


def _strip_generic_params(text: str) -> str:
    prev = text
    while True:
        updated = INNER_GENERIC_RE.sub("", prev)
        if updated == prev:
            return updated
        prev = updated


def _register_contract_symbol(
    ident: str,
    symbols: set[str],
    attribute_symbols: set[str],
) -> None:
    if not SIMPLE_IDENT_RE.match(ident) or ident in CS_KEYWORDS:
        return
    symbols.add(ident)
    if (ident.startswith("get_") or ident.startswith("set_")) and len(ident) > 4:
        prop_name = ident[4:]
        if prop_name[0].isupper() and prop_name not in CS_KEYWORDS:
            symbols.add(prop_name)
    if (
        ident.endswith("Attribute")
        and len(ident) > len("Attribute")
        and ident not in ("Attribute", "GuidAttribute", "DisplayAttribute")
    ):
        short_attr = ident[: -len("Attribute")]
        if short_attr not in CS_KEYWORDS:
            attribute_symbols.add(short_attr)


def _extract_plain_whitelist_tokens(
    normalized: str,
    guids: set[str],
    literal_texts: set[str],
    symbols: set[str],
    attribute_symbols: set[str],
    string_constants: set[str],
) -> bool:
    """Populate contract GUIDs/symbols/constants from a plain whitelist entry.

    Returns True if the entry registers an indexer contract (``this[...]``).
    """
    if GUID_RE.match(normalized):
        guid_lower = normalized.lower()
        guids.add(guid_lower)
        literal_texts.add(guid_lower)
        return False

    if normalized.startswith('"') and normalized.endswith('"') and len(normalized) >= 3:
        inner = normalized[1:-1]
        if '"' not in inner:
            string_constants.add(inner)
        return False

    if STRING_CONST_TOKEN_RE.match(normalized):
        string_constants.add(normalized)

    # Pipe-delimited table rows (for example `GUID | Identifier | Description`).
    if " | " in normalized:
        for g in GUID_SEARCH_RE.findall(normalized):
            guids.add(g.lower())
        for raw_col in normalized.split(" | "):
            col = raw_col.strip()
            if not col or col == "NO_GUID" or GUID_RE.match(col) or "=" in col:
                continue
            paren_m = PAREN_SUFFIX_RE.match(col)
            if paren_m:
                col = paren_m.group("head").strip()
            _register_contract_symbol(col, symbols, attribute_symbols)
        return False

    # Standalone `Guid("...")` / `[Guid("...")]` / `new Guid("...")` entries.
    if _matches_standalone_guid_contract(normalized, frozenset(g.lower() for g in GUID_SEARCH_RE.findall(normalized))):
        for g in GUID_SEARCH_RE.findall(normalized):
            guids.add(g.lower())
        return False

    candidate = normalized
    paren_m = PAREN_SUFFIX_RE.match(candidate)
    if paren_m:
        candidate = paren_m.group("head").strip()
        paren_items = [p.strip() for p in paren_m.group("paren").split(",")]
        if paren_items and all(
            SIMPLE_IDENT_RE.match(item) and item[0].isupper() for item in paren_items
        ):
            for item in paren_items:
                _register_contract_symbol(item, symbols, attribute_symbols)

    assign_m = ASSIGNMENT_ENTRY_RE.match(candidate)
    if assign_m:
        candidate = assign_m.group("lhs").strip()

    if candidate.endswith("()"):
        candidate = candidate[:-2].strip()

    saw_indexer = False
    if candidate.startswith("this[") and candidate.endswith("]"):
        return True
    if ".this[" in candidate and candidate.endswith("]"):
        saw_indexer = True
        candidate = candidate[: candidate.index(".this[")].strip()

    candidate = _strip_generic_params(candidate).strip()
    if SIMPLE_IDENT_RE.match(candidate):
        _register_contract_symbol(candidate, symbols, attribute_symbols)
    elif DOTTED_IDENT_RE.match(candidate):
        segs = candidate.split(".")
        if segs[0] != "HNMO":
            _register_contract_symbol(segs[-1], symbols, attribute_symbols)
            for seg in segs[:-1]:
                if seg[0].isupper():
                    _register_contract_symbol(seg, symbols, attribute_symbols)

    return saw_indexer


def load_whitelist(whitelist_path: Path | None) -> Whitelist:
    """Load exact lines, contract symbols, literals, and GUIDs from a file or dir.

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
    symbols: set[str] = set()
    attribute_symbols: set[str] = set()
    string_constants: set[str] = set()
    allow_indexer = False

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

            # Ignore markdown/INI `[Section]` headers while keeping C# `[Attr(...)]` lines.
            if INI_SECTION_HEADER_RE.match(stripped) and not CS_ATTRIBUTE_INVOCATION_RE.match(
                stripped
            ):
                continue

            uncommented = _strip_inline_whitelist_comment(stripped)
            normalized = normalize_line_text(uncommented)
            if not normalized:
                continue

            exact.add(normalized)
            if _extract_plain_whitelist_tokens(
                normalized,
                guids,
                literal_texts,
                symbols,
                attribute_symbols,
                string_constants,
            ):
                allow_indexer = True

    ordered_literals = tuple(
        _compile_literal_rule(text)
        for text in sorted(literal_texts, key=lambda s: (-len(s), s))
    )
    return Whitelist(
        exact=frozenset(exact),
        literals=ordered_literals,
        guids=frozenset(guids),
        symbols=frozenset(symbols),
        attribute_symbols=frozenset(attribute_symbols),
        string_constants=frozenset(string_constants),
        allow_indexer=allow_indexer,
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
        or match.group("call")
    )
    return found is not None and found.lower() in guids


ENUM_ENTRY_LINE_RE = re.compile(
    r"^(?P<name>[A-Za-z_][A-Za-z0-9_]*)(?:\s*=\s*[^{};]+)?\s*,?$"
)
FULL_ATTRIBUTE_LINE_RE = re.compile(
    r"^\[(?:[A-Za-z_][A-Za-z0-9_]*\s*:\s*)?(?:global::)?"
    r"(?:[A-Za-z_][A-Za-z0-9_]*\.)*(?P<attr>[A-Za-z_][A-Za-z0-9_]*)"
    r"(?:\((?P<args>.*)\))?\]$"
)
DISPLAY_NAMEOF_ARG_RE = re.compile(
    r"^(?:Name|Description|ShortName)\s*=\s*nameof\("
    r"(?:[A-Za-z_][A-Za-z0-9_]*\.)*(?P<sym>[A-Za-z_][A-Za-z0-9_]*)\)\s*,?\s*\)*\]?$"
)
NAMEOF_IDENT_RE = re.compile(
    r"nameof\((?:[A-Za-z_][A-Za-z0-9_]*\.)*(?P<sym>[A-Za-z_][A-Za-z0-9_]*)\)"
)
QUOTED_LITERAL_RE = re.compile(r'"([^"\\]*)"')
SINGLE_CONST_LITERAL_RE = re.compile(
    r'^(?:"(?P<str>[^"\\]*(?:\\.[^"\\]*)*)"|\'[^\']*\'|0x[0-9A-Fa-f_]+'
    r"|-?\d+(?:\.\d+)?[fFdDmMuUlL]*|true|false|null)$"
)
SIMPLE_DEFAULT_EXPR_RE = re.compile(
    r'^(?:"[^"\\]*(?:\\.[^"\\]*)*"|\'[^\']*\'|0x[0-9A-Fa-f_]+'
    r"|-?\d+(?:\.\d+)?[fFdDmMuUlL]*|true|false|null!?|default!?|\[\]"
    r"|string\.Empty|TimeSpan\.Zero"
    r"|TimeSpan\.From(?:Milliseconds|Seconds|Minutes|Hours|Days)\(\d+(?:\.\d+)?\)"
    r"|Array\.Empty<[A-Za-z0-9_.,?\s<>]+>\(\)"
    r"|new\s*\(\s*\)"
    r"|(?:global::)?[A-Za-z_][A-Za-z0-9_]*(?:\.[A-Za-z_][A-Za-z0-9_]*)+)$"
)
NEW_SIMPLE_TUPLE_INIT_RE = re.compile(
    r"^new(?:\s+[A-Za-z_][A-Za-z0-9_.]*)?\(\s*"
    r"(?:(?:-?\d+|0x[0-9A-Fa-f_]+|true|false|null|\"[^\"\\]*\"|"
    r"[A-Za-z_][A-Za-z0-9_]*\.[A-Za-z_][A-Za-z0-9_]*)"
    r"(?:\s*,\s*(?:-?\d+|0x[0-9A-Fa-f_]+|true|false|null|\"[^\"\\]*\"|"
    r"[A-Za-z_][A-Za-z0-9_]*\.[A-Za-z_][A-Za-z0-9_]*))*)\s*\)$"
)
AUTO_ACCESSOR_BLOCK_RE = re.compile(
    r"^\{\s*(?:(?:public|protected|internal|private)\s+)?(?:get|set|init)\s*;"
    r"(?:\s*(?:(?:public|protected|internal|private)\s+)?(?:get|set|init)\s*;)*\s*\}"
    r"(?:\s*=\s*(?P<init>.+?)\s*;)?$"
)
TYPE_ARGUMENT_FORBIDDEN_CHARS = frozenset("=!&|+*/;{}\"'")


def _has_unquoted_fat_arrow(text: str) -> bool:
    in_double = False
    in_single = False
    i = 0
    n = len(text)
    while i < n:
        ch = text[i]
        if in_double:
            if ch == "\\" and i + 1 < n:
                i += 2
                continue
            if ch == '"':
                in_double = False
            i += 1
            continue
        if in_single:
            if ch == "\\" and i + 1 < n:
                i += 2
                continue
            if ch == "'":
                in_single = False
            i += 1
            continue
        if ch == '"':
            in_double = True
            i += 1
            continue
        if ch == "'":
            in_single = True
            i += 1
            continue
        if ch == "=" and i + 1 < n and text[i + 1] == ">":
            return True
        i += 1
    return False


def _is_simple_default_expr(expr: str) -> bool:
    cleaned = expr.strip()
    if not cleaned:
        return False
    return bool(
        SIMPLE_DEFAULT_EXPR_RE.match(cleaned)
        or NEW_SIMPLE_TUPLE_INIT_RE.match(cleaned)
    )


def _consume_ident(text: str, pos: int) -> tuple[str, int] | None:
    n = len(text)
    while pos < n and text[pos].isspace():
        pos += 1
    if pos >= n or not (text[pos].isalpha() or text[pos] == "_"):
        return None
    end = pos + 1
    while end < n and (text[end].isalnum() or text[end] == "_"):
        end += 1
    return text[pos:end], end


def _consume_balanced(
    text: str,
    pos: int,
    open_ch: str,
    close_ch: str,
    forbidden: frozenset[str] = frozenset(),
) -> int | None:
    if pos >= len(text) or text[pos] != open_ch:
        return None
    depth = 1
    i = pos + 1
    n = len(text)
    while i < n and depth > 0:
        ch = text[i]
        if ch in forbidden:
            return None
        if ch == open_ch:
            depth += 1
        elif ch == close_ch:
            depth -= 1
        i += 1
    return i if depth == 0 else None


def _consume_cs_type(text: str, pos: int) -> tuple[str, int] | None:
    """Consume a C# type expression starting at ``pos`` and return ``(type_str, end_pos)``."""
    n = len(text)
    while pos < n and text[pos].isspace():
        pos += 1
    start = pos
    if pos >= n:
        return None

    # Optional `ref [readonly]` return modifier.
    first_tok = _consume_ident(text, pos)
    if first_tok is not None and first_tok[0] == "ref":
        pos = first_tok[1]
        second_tok = _consume_ident(text, pos)
        if second_tok is not None and second_tok[0] == "readonly":
            pos = second_tok[1]
        while pos < n and text[pos].isspace():
            pos += 1

    if pos < n and text[pos] == "(":
        end_tuple = _consume_balanced(text, pos, "(", ")", frozenset(";{}="))
        if end_tuple is None or "," not in text[pos:end_tuple]:
            return None
        pos = end_tuple
    else:
        if text.startswith("global::", pos):
            pos += len("global::")
        ident_res = _consume_ident(text, pos)
        if ident_res is None:
            return None
        ident, pos = ident_res
        if ident in CS_STATEMENT_LEADING_KEYWORDS or ident in (
            "class",
            "struct",
            "interface",
            "enum",
            "record",
            "delegate",
            "event",
            "const",
            "namespace",
        ):
            return None

    while pos < n:
        if text[pos] == "<":
            end_gen = _consume_balanced(
                text, pos, "<", ">", TYPE_ARGUMENT_FORBIDDEN_CHARS
            )
            if end_gen is None:
                return None
            pos = end_gen
            continue
        if text[pos] == "." and pos + 1 < n and (
            text[pos + 1].isalpha() or text[pos + 1] == "_"
        ):
            sub_res = _consume_ident(text, pos + 1)
            if sub_res is None:
                return None
            _, pos = sub_res
            continue
        if text[pos] == "?":
            pos += 1
            continue
        if text[pos] == "[":
            # Array rank `[]`, `[,]`, `[,,]` (must contain only commas/spaces).
            j = pos + 1
            while j < n and text[j] in ", ":
                j += 1
            if j < n and text[j] == "]":
                pos = j + 1
                continue
            break
        break

    return text[start:pos].strip(), pos


def _split_top_level_commas(text: str) -> list[str]:
    parts: list[str] = []
    cur: list[str] = []
    angle = 0
    paren = 0
    bracket = 0
    in_double = False
    in_single = False
    i = 0
    n = len(text)
    while i < n:
        ch = text[i]
        if in_double:
            cur.append(ch)
            if ch == "\\" and i + 1 < n:
                cur.append(text[i + 1])
                i += 2
                continue
            if ch == '"':
                in_double = False
            i += 1
            continue
        if in_single:
            cur.append(ch)
            if ch == "\\" and i + 1 < n:
                cur.append(text[i + 1])
                i += 2
                continue
            if ch == "'":
                in_single = False
            i += 1
            continue
        if ch == '"':
            in_double = True
        elif ch == "'":
            in_single = True
        elif ch == "<":
            angle += 1
        elif ch == ">" and angle > 0:
            angle -= 1
        elif ch == "(":
            paren += 1
        elif ch == ")" and paren > 0:
            paren -= 1
        elif ch == "[":
            bracket += 1
        elif ch == "]" and bracket > 0:
            bracket -= 1
        elif ch == "," and angle == 0 and paren == 0 and bracket == 0:
            parts.append("".join(cur).strip())
            cur = []
            i += 1
            continue
        cur.append(ch)
        i += 1
    parts.append("".join(cur).strip())
    return parts


def _parse_valid_param_list(params_text: str) -> list[tuple[str, str]] | None:
    """Validate a C# signature parameter list, returning ``[(param_type, param_name), ...]``."""
    stripped = params_text.strip()
    if not stripped:
        return []

    parsed: list[tuple[str, str]] = []
    for raw_param in _split_top_level_commas(stripped):
        if not raw_param:
            return None
        pos = 0
        n = len(raw_param)
        while pos < n:
            while pos < n and raw_param[pos].isspace():
                pos += 1
            if pos < n and raw_param[pos] == "[":
                end_attr = _consume_balanced(raw_param, pos, "[", "]")
                if end_attr is None:
                    return None
                pos = end_attr
                continue
            break

        while True:
            tok = _consume_ident(raw_param, pos)
            if tok is not None and tok[0] in CS_PARAM_MODIFIERS:
                pos = tok[1]
                continue
            break

        type_res = _consume_cs_type(raw_param, pos)
        if type_res is None:
            return None
        param_type, pos = type_res

        name_res = _consume_ident(raw_param, pos)
        if name_res is None:
            return None
        param_name, pos = name_res
        if param_name in CS_STATEMENT_LEADING_KEYWORDS:
            return None

        while pos < n and raw_param[pos].isspace():
            pos += 1
        if pos < n:
            if raw_param[pos] != "=":
                return None
            if not _is_simple_default_expr(raw_param[pos + 1 :]):
                return None
        parsed.append((param_type, param_name))

    return parsed


def _consume_member_or_qualified_name(text: str, pos: int) -> tuple[str, int] | None:
    """Consume ``[Interface.]MemberName`` or ``[Interface.]this``."""
    first = _consume_ident(text, pos)
    if first is None:
        return None
    last_name, pos = first
    n = len(text)
    while pos < n:
        if text[pos] == "<":
            end_gen = _consume_balanced(
                text, pos, "<", ">", TYPE_ARGUMENT_FORBIDDEN_CHARS
            )
            if end_gen is not None and end_gen < n and text[end_gen] == ".":
                nxt = _consume_ident(text, end_gen + 1)
                if nxt is None:
                    return None
                last_name, pos = nxt
                continue
            break
        if text[pos] == "." and pos + 1 < n:
            nxt = _consume_ident(text, pos + 1)
            if nxt is None:
                return None
            last_name, pos = nxt
            continue
        break
    return last_name, pos


def _strip_leading_attributes(text: str) -> str:
    pos = 0
    n = len(text)
    while pos < n:
        while pos < n and text[pos].isspace():
            pos += 1
        if pos < n and text[pos] == "[":
            end_attr = _consume_balanced(text, pos, "[", "]")
            if end_attr is None:
                break
            pos = end_attr
            continue
        break
    return text[pos:].strip()


def _extract_primary_type_ident(type_expr: str) -> str:
    cleaned = _strip_generic_params(type_expr).rstrip("?[] ").strip()
    if "." in cleaned:
        cleaned = cleaned.split(".")[-1]
    return cleaned


def _matches_contract_declaration(
    normalized: str,
    whitelist: Whitelist,
    *,
    in_enum: bool = False,
    in_executable_body: bool = False,
) -> bool:
    """Return True if ``normalized`` is a bodyless C# declaration/signature/attribute/enum
    line whose declared contract symbol is present in ``whitelist``.

    Executable method-body logic lines (control flow, assignments, local variables,
    standalone method invocations, and ``=>`` expression bodies) NEVER match.
    """
    if in_executable_body:
        return False
    if not (
        whitelist.symbols
        or whitelist.attribute_symbols
        or whitelist.string_constants
        or whitelist.allow_indexer
    ):
        return False
    if _has_unquoted_fat_arrow(normalized):
        return False

    lead = _consume_ident(normalized, 0)
    if lead is not None and lead[0] in CS_STATEMENT_LEADING_KEYWORDS:
        return False

    if in_enum:
        enum_m = ENUM_ENTRY_LINE_RE.match(normalized)
        return bool(enum_m and enum_m.group("name") in whitelist.symbols)

    # Standalone C# attribute line `[PlugInPoint(...)]` or `[Display(Name = nameof(...))]`.
    attr_m = FULL_ATTRIBUTE_LINE_RE.match(normalized)
    if attr_m:
        attr_name = attr_m.group("attr")
        args_text = attr_m.group("args") or ""
        if attr_name in ("Guid", "GuidAttribute"):
            return False
        if attr_name in ("Display", "DisplayAttribute"):
            for sym_m in NAMEOF_IDENT_RE.finditer(args_text):
                if sym_m.group("sym") in whitelist.symbols:
                    return True
            for str_m in QUOTED_LITERAL_RE.finditer(args_text):
                if str_m.group(1) in whitelist.string_constants:
                    return True
            return False
        return (
            attr_name in whitelist.attribute_symbols
            or attr_name in whitelist.symbols
            or f"{attr_name}Attribute" in whitelist.symbols
        )

    disp_arg_m = DISPLAY_NAMEOF_ARG_RE.match(normalized)
    if disp_arg_m:
        return disp_arg_m.group("sym") in whitelist.symbols

    body = _strip_leading_attributes(normalized)
    if not body:
        return False

    modifiers: list[str] = []
    pos = 0
    while True:
        tok = _consume_ident(body, pos)
        if tok is not None and tok[0] in CS_MEMBER_MODIFIERS:
            modifiers.append(tok[0])
            pos = tok[1]
            continue
        break

    kw_tok = _consume_ident(body, pos)
    if kw_tok is not None:
        kw, after_kw = kw_tok

        # Type / interface / class / struct / enum / record headers.
        if kw in ("interface", "class", "struct", "enum", "record"):
            if kw == "record":
                sub_kw = _consume_ident(body, after_kw)
                if sub_kw is not None and sub_kw[0] in ("class", "struct"):
                    after_kw = sub_kw[1]
            name_tok = _consume_ident(body, after_kw)
            if name_tok is None:
                return False
            type_name, rest_pos = name_tok
            rest = body[rest_pos:].strip()
            if "{" in rest:
                brace_tail = rest[rest.index("{") :]
                if not re.match(r"^\{\s*\}$", brace_tail):
                    return False
            return type_name in whitelist.symbols

        # Delegate declarations.
        if kw == "delegate":
            ret_res = _consume_cs_type(body, after_kw)
            if ret_res is None:
                return False
            _, after_ret = ret_res
            name_tok = _consume_ident(body, after_ret)
            if name_tok is None:
                return False
            del_name, p = name_tok
            n = len(body)
            while p < n and body[p].isspace():
                p += 1
            if p < n and body[p] == "<":
                end_gen = _consume_balanced(
                    body, p, "<", ">", TYPE_ARGUMENT_FORBIDDEN_CHARS
                )
                if end_gen is None:
                    return False
                p = end_gen
            while p < n and body[p].isspace():
                p += 1
            if p >= n or body[p] != "(":
                return False
            end_paren = _consume_balanced(body, p, "(", ")")
            if end_paren is None or body[end_paren:].strip() != ";":
                return False
            if _parse_valid_param_list(body[p + 1 : end_paren - 1]) is None:
                return False
            return del_name in whitelist.symbols

        # Event declarations (without add/remove body).
        if kw == "event":
            ev_type = _consume_cs_type(body, after_kw)
            if ev_type is None:
                return False
            ev_name_res = _consume_member_or_qualified_name(body, ev_type[1])
            if ev_name_res is None:
                return False
            ev_name, end_ev = ev_name_res
            if body[end_ev:].strip() not in ("", ";"):
                return False
            return ev_name in whitelist.symbols

        # Constant declarations (require explicit access/class modifier so local `const` cannot match).
        if (
            kw == "const"
            and modifiers
            and all(m in CS_ACCESS_OR_CLASS_MODIFIERS for m in modifiers)
        ):
            c_type = _consume_cs_type(body, after_kw)
            if c_type is None:
                return False
            c_name_tok = _consume_ident(body, c_type[1])
            if c_name_tok is None:
                return False
            c_name, p = c_name_tok
            tail = body[p:].strip()
            if not tail.startswith("=") or not tail.endswith(";"):
                return False
            rhs = tail[1:-1].strip()
            lit_m = SINGLE_CONST_LITERAL_RE.match(rhs)
            if not lit_m:
                return False
            if c_name in whitelist.symbols:
                return True
            str_val = lit_m.group("str")
            return str_val is not None and str_val in whitelist.string_constants

    # Constructor headers (require at least one explicit access/class modifier).
    if modifiers and all(m in CS_ACCESS_OR_CLASS_MODIFIERS for m in modifiers):
        ctor_tok = _consume_ident(body, pos)
        if ctor_tok is not None:
            ctor_name, after_ctor = ctor_tok
            rem_ctor = body[after_ctor:].strip()
            if rem_ctor == "(":
                return ctor_name in whitelist.symbols
            if rem_ctor.startswith("(") and rem_ctor.endswith(")"):
                end_p = _consume_balanced(rem_ctor, 0, "(", ")")
                if end_p == len(rem_ctor):
                    if _parse_valid_param_list(rem_ctor[1:-1]) is not None:
                        return ctor_name in whitelist.symbols

    # Property, indexer, method signatures, and positional record parameter lines.
    type_res = _consume_cs_type(body, pos)
    if type_res is None:
        return False
    _, after_type = type_res

    member_res = _consume_member_or_qualified_name(body, after_type)
    if member_res is None:
        return False
    member_name, p = member_res
    tail = body[p:].strip()

    # Indexer `Type this[ParamType param] { get; ... }` or multi-line header.
    if member_name == "this" and tail.startswith("["):
        end_idx = _consume_balanced(tail, 0, "[", "]")
        if end_idx is None:
            return False
        if _parse_valid_param_list(tail[1 : end_idx - 1]) is None:
            return False
        idx_tail = tail[end_idx:].strip()
        if idx_tail == "" and modifiers:
            return whitelist.allow_indexer
        acc_m = AUTO_ACCESSOR_BLOCK_RE.match(idx_tail)
        if acc_m and acc_m.group("init") is None:
            return whitelist.allow_indexer
        return False

    if member_name in CS_STATEMENT_LEADING_KEYWORDS:
        return False

    # Auto-property `{ get; [set;|init;] } [= <simple-default>;]`.
    acc_m = AUTO_ACCESSOR_BLOCK_RE.match(tail)
    if acc_m:
        init_expr = acc_m.group("init")
        if init_expr is not None and not _is_simple_default_expr(init_expr):
            return False
        return member_name in whitelist.symbols

    # Multi-line property header (requires explicit access/class modifier, no `;`/`=`/`()`).
    if (
        tail == ""
        and modifiers
        and all(m in CS_ACCESS_OR_CLASS_MODIFIERS for m in modifiers)
    ):
        return member_name in whitelist.symbols

    # Method signature `[modifiers] ReturnType MethodName[<T>](ParamList)[;]` (no body).
    method_tail = tail
    if method_tail.startswith("<"):
        end_gen = _consume_balanced(
            method_tail, 0, "<", ">", TYPE_ARGUMENT_FORBIDDEN_CHARS
        )
        if end_gen is None:
            return False
        method_tail = method_tail[end_gen:].strip()

    if method_tail == "(" and modifiers:
        return member_name in whitelist.symbols

    if method_tail.startswith("("):
        end_p = _consume_balanced(method_tail, 0, "(", ")")
        if end_p is not None:
            after_paren = method_tail[end_p:].strip()
            if after_paren in ("", ";"):
                params = _parse_valid_param_list(method_tail[1 : end_p - 1])
                if params is not None:
                    if member_name in whitelist.symbols:
                        return True
                    if member_name in ("Equals", "CompareTo") and len(params) == 1:
                        param_type_ident = _extract_primary_type_ident(params[0][0])
                        if param_type_ident in whitelist.symbols:
                            return True
                    return False

    # Multi-line positional record property parameter (`Type PropName [= default],` or `);`).
    if not modifiers and member_name[0].isupper():
        if tail in (",", ")", ");"):
            return member_name in whitelist.symbols
        if tail.startswith("="):
            for suffix in (",", ");", ")"):
                if tail.endswith(suffix):
                    default_part = tail[1 : len(tail) - len(suffix)].strip()
                    if _is_simple_default_expr(default_part):
                        return member_name in whitelist.symbols
                    break

    return False


def _is_signature_parameter_continuation(normalized: str) -> bool:
    """Return True if ``normalized`` is a typed parameter line in a multiline signature."""
    if _has_unquoted_fat_arrow(normalized):
        return False
    candidate = normalized.strip()
    for suffix in (",", ");", ")"):
        if candidate.endswith(suffix):
            candidate = candidate[: len(candidate) - len(suffix)].strip()
            break
    else:
        return False
    return _parse_valid_param_list(candidate) is not None


def is_line_whitelisted(
    normalized: str,
    whitelist: Whitelist,
    min_line_len: int,
    *,
    in_enum: bool = False,
    in_executable_body: bool = False,
    in_whitelisted_signature: bool = False,
) -> bool:
    """Return True if a normalized source line is exempted by the whitelist.

    Exact entries match full normalized lines, standalone GUID entries match
    case-insensitively inside ``[Guid("...")]`` and standalone GUID declaration
    lines, and plain contract symbol/member entries match bodyless C#
    declaration/signature/attribute/enum lines referencing those contract
    identifiers (never executable method-body logic). Each ``literal:`` entry
    is evaluated independently on token/identifier boundaries and only exempts
    a line when stripping that single literal reduces the remaining content
    below ``min_line_len``.
    """
    if normalized in whitelist.exact:
        return True
    if not in_executable_body and _matches_standalone_guid_contract(
        normalized, whitelist.guids
    ):
        return True
    if (
        not in_executable_body
        and in_whitelisted_signature
        and _is_signature_parameter_continuation(normalized)
    ):
        return True
    if _matches_contract_declaration(
        normalized,
        whitelist,
        in_enum=in_enum,
        in_executable_body=in_executable_body,
    ):
        return True
    if not whitelist.literals:
        return False

    for rule in whitelist.literals:
        residual, count = rule.pattern.subn("", normalized)
        if count > 0 and len(normalize_line_text(residual)) < min_line_len:
            return True
    return False


def _glob_to_regex(glob_pat: str) -> re.Pattern[str]:
    """Compile a POSIX path glob (supporting ``**``, ``*``, ``?``) to a regex."""
    parts: list[str] = ["(?:^|/)"] if not glob_pat.startswith("**/") else ["^"]
    if glob_pat.startswith("**/"):
        parts = ["^(?:.+/)?"]
        glob_pat = glob_pat[3:]

    i = 0
    n = len(glob_pat)
    while i < n:
        ch = glob_pat[i]
        if ch == "*" and i + 1 < n and glob_pat[i + 1] == "*":
            if i + 2 < n and glob_pat[i + 2] == "/":
                parts.append("(?:.+/)?")
                i += 3
                continue
            parts.append(".*")
            i += 2
            continue
        if ch == "*":
            parts.append("[^/]*")
            i += 1
            continue
        if ch == "?":
            parts.append("[^/]")
            i += 1
            continue
        parts.append(re.escape(ch))
        i += 1
    parts.append("$")
    return re.compile("".join(parts))


def _compile_baseline_exclude_rule(
    raw_pattern: str,
    source_label: str,
) -> BaselineExcludeRule:
    norm = raw_pattern.strip().replace("\\", "/")
    while norm.startswith("./"):
        norm = norm[2:]
    norm = norm.lstrip("/")
    dir_only = norm.endswith("/")
    clean = norm.rstrip("/")
    if not clean:
        raise GateUsageError(
            f"Invalid baseline exclude pattern in {source_label}: empty pattern"
        )
    has_glob = any(ch in clean for ch in "*?[")
    has_slash = "/" in clean
    glob_re = _glob_to_regex(clean) if (has_glob and has_slash) else None
    return BaselineExcludeRule(
        raw=raw_pattern.strip(),
        has_glob=has_glob,
        has_slash=has_slash,
        dir_only=dir_only,
        clean=clean,
        glob_regex=glob_re,
    )


def load_baseline_excludes(
    cli_patterns: Sequence[str] | None,
    exclude_list_path: Path | None,
) -> tuple[BaselineExcludeRule, ...]:
    """Load and validate ``--exclude-baseline`` and ``--baseline-exclude-list`` rules."""
    rules: list[BaselineExcludeRule] = []

    if cli_patterns:
        for pat in cli_patterns:
            _validate_whitelist_line(pat, "--exclude-baseline", 1)
            rules.append(_compile_baseline_exclude_rule(pat, "--exclude-baseline"))

    if exclude_list_path is not None:
        if not exclude_list_path.exists() or not exclude_list_path.is_file():
            raise GateUsageError(
                f"Baseline exclude list does not exist or is not a file: "
                f"{exclude_list_path.name}"
            )
        file_label = exclude_list_path.name
        try:
            with exclude_list_path.open("r", encoding="utf-8-sig", newline="") as fh:
                content = fh.read()
        except UnicodeDecodeError as exc:
            raise GateUsageError(
                f"Malformed baseline exclude list {file_label}: "
                f"invalid UTF-8 ({exc.reason})"
            ) from exc
        except OSError as exc:
            raise GateUsageError(
                f"Unable to read baseline exclude list {file_label}: {exc}"
            ) from exc

        for line_no, raw_line in enumerate(_split_strict_lines(content), start=1):
            _validate_whitelist_line(raw_line, file_label, line_no)
            stripped = raw_line.strip()
            if not stripped or stripped.startswith("#"):
                continue
            if INI_SECTION_HEADER_RE.match(stripped):
                continue
            uncommented = _strip_inline_whitelist_comment(stripped).strip()
            if not uncommented:
                continue
            rules.append(
                _compile_baseline_exclude_rule(uncommented, f"{file_label}:{line_no}")
            )

    return tuple(rules)


def _is_baseline_path_excluded(
    rel_posix: str,
    rules: Sequence[BaselineExcludeRule],
) -> bool:
    if not rules:
        return False
    parts = rel_posix.split("/")
    filename = parts[-1]
    stem = filename[: filename.rfind(".")] if "." in filename else filename
    dir_parts = parts[:-1]

    for rule in rules:
        if rule.has_glob:
            if rule.has_slash:
                if rule.glob_regex is not None and rule.glob_regex.search(rel_posix):
                    return True
            else:
                target_parts = dir_parts if rule.dir_only else parts
                if any(fnmatchcase(part, rule.clean) for part in target_parts):
                    return True
        else:
            if rule.dir_only:
                if rel_posix.startswith(rule.clean + "/") or (
                    f"/{rule.clean}/" in f"/{rel_posix}"
                ):
                    return True
            elif rule.has_slash:
                if (
                    rel_posix == rule.clean
                    or rel_posix.endswith("/" + rule.clean)
                    or rel_posix.startswith(rule.clean + "/")
                    or f"/{rule.clean}/" in f"/{rel_posix}"
                ):
                    return True
            elif "." in rule.clean:
                if filename == rule.clean:
                    return True
            else:
                if (
                    rule.clean in dir_parts
                    or stem == rule.clean
                    or filename.startswith(rule.clean)
                ):
                    return True
    return False


def index_upstream(
    upstream_dir: Path,
    min_line_len: int,
    include_abs_paths: bool,
    baseline_excludes: Sequence[BaselineExcludeRule] = (),
) -> tuple[dict[str, str], int]:
    """Index normalized non-trivial lines from ``upstream_dir``.

    Returns ``(line_to_upstream_relpath, upstream_files_indexed)``.
    """
    index: dict[str, str] = {}
    upstream_files = _discover_source_files(upstream_dir)
    indexed_count = 0
    for path in upstream_files:
        rel_posix = path.relative_to(upstream_dir).as_posix()
        if _is_baseline_path_excluded(rel_posix, baseline_excludes):
            continue
        indexed_count += 1
        rel_path = str(path.resolve()) if include_abs_paths else rel_posix
        content = _read_source_text(path)
        for item in extract_normalized_lines(content, path.suffix.lower(), min_line_len):
            index.setdefault(item.text, rel_path)
    return index, indexed_count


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
        "--exclude-baseline",
        "--exclude-baseline-glob",
        dest="exclude_baseline",
        action="extend",
        nargs="+",
        default=None,
        help=(
            "Optional glob or relative path prefix pattern(s) excluded from "
            "upstream baseline indexing (for example PreAuth* ProxyHeader*)."
        ),
    )
    parser.add_argument(
        "--baseline-exclude-list",
        default=None,
        help=(
            "Optional file containing newline-separated glob or prefix patterns "
            "excluded from upstream baseline indexing (# comments ignored)."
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
        f"{summary['whitelist_entries_symbols']} symbol entries, "
        f"{summary['whitelist_entries_literals']} literal entries",
        f"  Scanned files: {summary['scanned_files']} "
        f"(failing: {summary['failing_files']}, "
        f"max file ratio: {thresholds['max_file_ratio']:.2%})",
        f"  HNMO-original (0% match): {summary['hnmo_original_files']} file(s)",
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
    exclude_list_path = (
        Path(args.baseline_exclude_list)
        if args.baseline_exclude_list is not None
        else None
    )
    baseline_excludes = load_baseline_excludes(
        args.exclude_baseline, exclude_list_path
    )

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
        hnmo_original_files = sum(1 for fr in file_reports if fr.matched_lines == 0)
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
                "hnmo_original_files": hnmo_original_files,
                "total_non_trivial_lines": total_non_trivial,
                "whitelisted_lines": total_whitelisted,
                "compared_lines": total_compared,
                "matched_lines": total_matched,
                "pr_compared_lines": pr_compared,
                "pr_matched_lines": pr_matched,
                "pr_verbatim_ratio": round(pr_ratio, 6),
                "pr_threshold_exceeded": pr_exceeded,
                "whitelist_entries_exact": len(whitelist.exact),
                "whitelist_entries_symbols": len(whitelist.symbols),
                "whitelist_entries_guids": len(whitelist.guids),
                "whitelist_entries_literals": len(whitelist.literals),
                "baseline_exclude_rules": len(baseline_excludes),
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
                    "is_hnmo_original": fr.matched_lines == 0,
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
        upstream_dir.resolve(),
        args.min_line_len,
        args.include_abs_paths,
        baseline_excludes,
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

        whitelisted_sig_groups: set[int] = set()
        for item in extracted:
            in_wl_sig = (
                item.in_signature_params
                and item.signature_group > 0
                and item.signature_group in whitelisted_sig_groups
            )
            if is_line_whitelisted(
                item.text,
                whitelist,
                args.min_line_len,
                in_enum=item.in_enum,
                in_executable_body=item.in_executable_body,
                in_whitelisted_signature=in_wl_sig,
            ):
                if (
                    not item.in_signature_params
                    and item.signature_group > 0
                    and item.text.endswith("(")
                ):
                    whitelisted_sig_groups.add(item.signature_group)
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
