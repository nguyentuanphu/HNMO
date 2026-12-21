# HNMO Core Similarity Gate

Clean-room similarity checker for `server/src/Core`. Compares non-trivial
normalized source lines against an upstream checkout outside explicitly
whitelisted contract entries.

Uses Python 3 standard library only and runs on both Windows and Linux.

## Exit codes

- `0`: No eligible source files exist under `--target-dir` (or no scoped files
  changed), or all configured thresholds pass.
- `1`: At least one scanned/new file matches strictly more than
  `--max-file-ratio` (default `0.30` / 30%) of its non-trivial, non-whitelisted
  lines, **or** the aggregate PR changed/added non-trivial, non-whitelisted
  lines match strictly more than `--max-pr-verbatim-ratio` (default `0.05` /
  5%) against upstream.
- `2`: Invalid CLI arguments, missing/invalid `--upstream-dir`, missing or
  malformed `--whitelist`, failed git invocation, or unreadable/unwritable paths.

## Usage

Full directory scan (default target `server/src/Core`):

```text
python server/tools/core-similarity-gate/check_similarity.py \
  --target-dir server/src/Core \
  --upstream-dir <path-to-upstream-checkout> \
  --whitelist server/src/Core \
  --json-out similarity-report.json
```

PR diff scan using git refs:

```text
python server/tools/core-similarity-gate/check_similarity.py \
  --target-dir server/src/Core \
  --upstream-dir <path-to-upstream-checkout> \
  --git-base origin/main \
  --git-head HEAD \
  --whitelist server/src/Core \
  --json-out similarity-report.json
```

Explicit changed-files scan:

```text
python server/tools/core-similarity-gate/check_similarity.py \
  --target-dir server/src/Core \
  --upstream-dir <path-to-upstream-checkout> \
  --changed-files server/src/Core/Example.cs server/src/Core/Other.cs
```

### Options

| Flag | Default | Description |
| --- | --- | --- |
| `--target-dir` | `server/src/Core` | Directory scanned for target source files. |
| `--upstream-dir` | *(required)* | Path to the upstream source checkout used for indexing. |
| `--changed-files` | *(none)* | Explicit file path(s) to scope the scan (mutually exclusive with `--git-base`). |
| `--git-base` | *(none)* | Base git ref for `git diff --unified=0` scoping of added/changed lines. |
| `--git-head` | `HEAD` | Head git ref used with `--git-base`. |
| `--whitelist` | *(none)* | Whitelist file, or directory searched recursively for `contract-whitelist.txt`. |
| `--max-file-ratio` | `0.30` | Maximum allowed match ratio per scanned/new file. |
| `--max-pr-verbatim-ratio` | `0.05` | Maximum allowed match ratio across PR changed/added lines. |
| `--min-line-len` | `12` | Minimum normalized character length for a line to be counted. |
| `--json-out` | *(none)* | Optional file path for the structured JSON report. |
| `--repo-root` | *(auto)* | Repository root used for repo-relative output paths. |
| `--include-abs-paths` | `false` | Opt in to absolute host paths in JSON output instead of repo-relative paths. |

## Scanned files & normalization rules

- **Source extensions**: `.cs`, `.csx`, `.fs`, `.vb`, `.sql`, `.proto`.
  Build/config manifests (`.csproj`, `.props`, `.targets`, `.xml`, `.json`,
  `.yaml`, `.yml`) are excluded because minimal project files share unavoidable
  SDK boilerplate.
- **Ignored directories**: `.git`, `bin`, `obj`, `node_modules`, `__pycache__`,
  `.vs`, `.idea`.
- **Comment & string handling**: Maintains lexer state across lines so `/*`
  inside multiline strings cannot hide subsequent code.
  - `.cs` / `.csx`: strips `//`, `///`, and `/* ... */` while preserving
    `"..."`, `@"..."`, `@$"..."`, `$@"..."`, and C# 11 raw strings (`"""..."""`).
  - `.proto`: strips `//` and `/* ... */` while preserving `\`-escaped strings.
  - `.sql`: strips `--` and `/* ... */` while preserving multiline `'...'`
    (`''` escaping) and multiline `"..."` (`""` escaping).
  - `.fs`: strips `//` and nested `(* ... *)` while preserving triple-quoted
    `"""..."""` and `\`-escaped strings (type variables like `'a` are not
    treated as char literals).
  - `.vb`: strips `'` line comments while preserving `"..."` (`""` escaping).
  - Closing a block comment emits a single space so adjacent tokens
    (`var/**/x`) normalize to `var x` rather than `varx`.
- **Line splitting**: Splits source files, whitelists, and `git diff` output
  strictly on CRLF (`\r\n`) or LF (`\n`) so embedded Unicode/control separators
  cannot shift line numbers.
- **Git diff scoping**: Reads scanned file contents from `<git-head>:<path>` via
  `git show` (preventing line-number drift from dirty working trees or moved
  bases), forces standard `a/` and `b/` prefixes, decodes C-quoted paths, tracks
  hunk line counts so added `++ ` lines (`+++ ...`) cannot prematurely close a
  file, checks pure 100%-similarity renames against `--max-file-ratio`, and
  checks pure copies against both thresholds.
- **Whitespace**: Strips outer whitespace and collapses internal whitespace runs
  to a single space. Matching is case-sensitive.
- **Skipped boilerplate**:
  - Blank lines and lines shorter than `--min-line-len` after normalization.
  - Braces/punctuation-only lines (e.g., `{`, `}`, `};`, `});`).
  - Trivial keyword-only lines (`else`, `try`, `finally`, `do`, `break;`,
    `continue;`, `return;`, `return null;`, `return true;`, `return false;`,
    `return default;`, `return default!;`, auto-property accessors such as
    `get; set;`, `get; init;`, `get; private set;`, and standalone `static`).
  - Single-line C# `using` directive headers (`using Foo.Bar;`,
    `global using Foo.Bar;`, `using static Foo.Bar;`, `using Alias = Foo.Bar;`).
    Resource statements (`using var ...` and `using (...)`) are **not** skipped.
  - C# `#region`, `#endregion`, `#nullable enable/disable/restore`, and
    `#pragma warning disable/restore` lines.

## Contract whitelist format

Whitelist files are strict UTF-8 text files (named `contract-whitelist.txt` when
discovered recursively from a directory). Whitelisted lines are excluded from both
numerator and denominator so contract declarations cannot hide copied logic.

- Blank lines and `#` comment lines are ignored.
- Control characters (C0 except tab, C1 `U+007F..U+009F`, and Unicode line
  separators `U+2028`/`U+2029`) and invalid UTF-8 fail with exit code `2`.
- Plain lines match exact normalized source lines (for example packet field
  declarations or `[Table(...)]` attributes).
- `exact: <line>` explicitly registers an exact normalized line entry.
- `literal: <text>` registers a contract literal token (minimum 4 characters,
  at least 3 alphanumeric characters) matched on token/identifier boundaries.
  Each literal is evaluated **independently** — a line is exempted only when
  stripping a single whitelisted literal reduces the remaining content below
  `--min-line-len`. Multiple unrelated identifier literals cannot combine to
  mask a copied formula or multi-token logic line.
- Standalone RFC GUIDs (`xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx`) are matched
  case-insensitively inside `[Guid("...")]`, `[GuidAttribute("...")]`, and
  standalone `new Guid("...")` / GUID field-declaration lines, as well as when
  stripping the GUID leaves fewer than `--min-line-len` characters.
- `regex:` entries are intentionally rejected (exit code `2`).

## Privacy / path handling

By default, JSON output emits repo-relative POSIX paths (and upstream-relative
paths for sample matches), never absolute host paths, and writes LF line
endings. Stdout/stderr reconfigure error handling to `replace` so non-cp1252
characters never crash output on Windows consoles. Pass `--include-abs-paths`
only when local absolute paths are explicitly desired.

## Tests

```text
python -m unittest discover -s server/tools/core-similarity-gate -v
```
