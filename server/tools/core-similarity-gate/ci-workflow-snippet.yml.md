# CI Workflow Snippet for Core Similarity Gate

> **Note:** This is a reference snippet only. Live workflow files under
> `.github/workflows/` are intentionally **not** modified by this task. Wire this
> job into CI only after Main approves the workflow change and the 1.0.8 deploy
> gate is complete.

## Design goals

- **Runtime budget:** `< 2 min` per PR run.
  - Cached shallow checkout of pinned upstream SHA: ~5–15 seconds on cache hit.
  - Python 3 stdlib upstream index + target scan: ~1–5 seconds for typical repos.
- **No upstream code in repo history:** Upstream is checked out outside the
  workspace into `${{ runner.temp }}/upstream-src`.
- **Clean report output:** JSON artifact uses repo-relative and
  upstream-relative paths only (no runner absolute paths).
- **Graceful Wave 0 behavior:** Returns exit `0` (`skipped_empty`) until source
  files appear under `server/src/Core`.

## Proposed workflow snippet

Replace `<UPSTREAM_REPO_SLUG>` (format `owner/repo`) and
`<PINNED_UPSTREAM_SHA>` (40-char commit SHA) with the approved upstream
reference before enabling.

```yaml
name: Core Similarity Gate

on:
  pull_request:
    paths:
      - "server/src/Core/**"
      - "server/tools/core-similarity-gate/**"
      - ".github/workflows/core-similarity-gate.yml"

permissions:
  contents: read

jobs:
  similarity-gate:
    runs-on: ubuntu-latest
    timeout-minutes: 5
    env:
      UPSTREAM_REPO: "<UPSTREAM_REPO_SLUG>"
      UPSTREAM_SHA: "<PINNED_UPSTREAM_SHA>"
      UPSTREAM_DIR: "${{ runner.temp }}/upstream-src"

    steps:
      - name: Checkout repository
        uses: actions/checkout@v4
        with:
          # Full history is needed so `git diff <base>...<head>` and
          # `git show <head>:<path>` match exact PR line numbers without
          # relying on working-tree files.
          fetch-depth: 0

      - name: Set up Python 3.12
        uses: actions/setup-python@v5
        with:
          python-version: "3.12"

      - name: Cache pinned upstream checkout
        id: cache-upstream
        uses: actions/cache@v4
        with:
          path: ${{ env.UPSTREAM_DIR }}
          key: core-similarity-upstream-${{ env.UPSTREAM_SHA }}

      - name: Checkout pinned upstream commit (cache miss only)
        if: steps.cache-upstream.outputs.cache-hit != 'true'
        uses: actions/checkout@v4
        with:
          repository: ${{ env.UPSTREAM_REPO }}
          ref: ${{ env.UPSTREAM_SHA }}
          path: upstream-src-tmp
          fetch-depth: 1
          persist-credentials: false

      - name: Move upstream checkout outside repository tree
        if: steps.cache-upstream.outputs.cache-hit != 'true'
        shell: bash
        run: |
          rm -rf "${UPSTREAM_DIR}"
          mv upstream-src-tmp "${UPSTREAM_DIR}"

      - name: Run core similarity gate
        shell: bash
        run: |
          WL_ARGS=()
          if [ -d server/src/Core ]; then
            WL_ARGS=(--whitelist server/src/Core)
          fi
          python3 server/tools/core-similarity-gate/check_similarity.py \
            --target-dir server/src/Core \
            --upstream-dir "${UPSTREAM_DIR}" \
            --git-base "${{ github.event.pull_request.base.sha }}" \
            --git-head "${{ github.event.pull_request.head.sha }}" \
            "${WL_ARGS[@]}" \
            --max-file-ratio 0.30 \
            --max-pr-verbatim-ratio 0.05 \
            --min-line-len 12 \
            --json-out similarity-report.json

      - name: Upload similarity report
        if: always()
        uses: actions/upload-artifact@v4
        with:
          name: core-similarity-report
          path: similarity-report.json
          if-no-files-found: ignore
```

## Notes for maintainers

- When bumping `<PINNED_UPSTREAM_SHA>`, the cache key updates automatically and
  refreshes the cached snapshot cleanly.
- In `--git-base` / `--git-head` mode, the gate reads scanned file contents
  directly from `<git-head>` via `git show` (not the working tree), keeping
  1-based diff line numbers exact even on merge commits, moved bases, or dirty
  working trees. Keep `fetch-depth: 0` (or fetch both base and head SHAs).
- Pure 100%-similarity renames are still checked against `--max-file-ratio`,
  and pure copies are checked against both `--max-file-ratio` and
  `--max-pr-verbatim-ratio`.
- The bash guard passes `--whitelist server/src/Core` only when
  `server/src/Core` exists, so Wave 0 runs return exit `0` (`skipped_empty`)
  while explicit missing `--whitelist` paths still fail fast with exit `2`.
- All tool logic uses Python 3 standard library only; no `pip install` step is
  needed, keeping cold runtime low.
