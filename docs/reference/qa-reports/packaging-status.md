# HNMO packaging status: PR #508 and PR #509 (i135)

Checked live 3 Dec 2026, 10:35 to 10:37 UTC, read-only `gh` (repo nguyentuanphu/HNMO). Nothing was rerun, dispatched, edited, commented or pushed.

**Verdict: #508 NO-GO, #509 NO-GO. i130 stays on HOLD.** Neither PR has a complete green HNMO package run at its current head.

## Heads (unchanged since the 10:29 brief)

| PR | branch | head (live) | draft | base main | merge ref checked out |
|---|---|---|---|---|---|
| #508 | antigravity/after-1-0-2 | 2a5cdcd9b09bf13af4e3c1dacd4f14e6aacaef34 | yes | 19cad47155b80bd738a05ac87e3388445665d571 (= main now) | 96598d623200f0a5324aedef8a0ae905ffd5b76e |
| #509 | antigravity/desktop-client | d731cf663df2779d81e496c44ed834e80d697f44 | yes | 19cad47155b80bd738a05ac87e3388445665d571 (= main now) | 67f53c33ca19636ceffa0ef9e6a0ec0362993790 |

There are no newer heads and no newer HNMO package runs on either branch. The checkout SHA comes from the `package` job logs: `HEAD is now at 96598d62 Merge 2a5cdcd9… into 19cad471…` and `HEAD is now at 67f53c33 Merge d731cf66… into 19cad471…`. The PR `merge_commit_sha` is still the same, and main has not moved.

## Runs

| run | workflow | event | head_sha | attempt | status |
|---|---|---|---|---|---|
| 47080009004 | HNMO package | pull_request | 2a5cdcd9… | 1 | completed / failure (09:50:22 to 10:14:40) |
| 47077418916 | HNMO package | pull_request | d731cf66… | 1 | completed / failure (09:34:46 to 10:19:08) |

## Per-job table

The job ID is the Actions job `databaseId`. It equals the check-run ID: each job's `check_run_url` ends in the same number. That is the ID `gh run rerun --job` takes.

| PR | head SHA | checkout SHA | run ID | attempt | job | job ID | runner | result (UTC) | artifacts (id / digest / expiry) | log or reason missing | remaining rerun scope | packaging status |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| #508 | 2a5cdcd9 | 96598d62 | 47080009004 | 1 | postgres (ubuntu-22.04, linux-x64) | 144161162260 | ubuntu-22.04 / GitHub Actions 1000049942 | success 09:50:25 to 09:52:59 | 15704749379 postgres-linux-x64 / sha256:8bde5422…6281 / 2026-12-04 09:52:55 | available | none | PASS |
| #508 | 2a5cdcd9 | 96598d62 | 47080009004 | 1 | postgres (ubuntu-22.04-arm, linux-arm64) | 144161162133 | ubuntu-22.04-arm / 1000049940 | success 09:50:27 to 09:52:27 | 15705432841 postgres-linux-arm64 / sha256:fc1789ee…7f29 / **2026-12-04 09:52:24 (earliest)** | available | none | PASS |
| #508 | 2a5cdcd9 | 96598d62 | 47080009004 | 1 | postgres (macos-15-intel, osx-x64) | 144161162239 | macos-15-intel / 1000049941 | success 09:50:25 to 09:55:14 | 15705428358 postgres-osx-x64 / sha256:4551fb53…86bd / 2026-12-04 09:55:08 | available | none | PASS |
| #508 | 2a5cdcd9 | 96598d62 | 47080009004 | 1 | postgres (macos-15, osx-arm64) | 144161161798 | macos-15 / 1000049961 | success 10:04:47 to 10:07:57 | 15707536855 postgres-osx-arm64 / sha256:736a21e6…ed67 / 2026-12-04 10:07:49; 15707251521 macos-launcher / sha256:600264af…a0e7 / 2026-12-04 10:07:52 | available | none | PASS |
| #508 | 2a5cdcd9 | 96598d62 | 47080009004 | 1 | package | 144171450791 | ubuntu-latest (image ubuntu-26.04 20261129.15.1) / 1000049962 | **failure** 10:07:59 to 10:14:39 | none (HNMO not produced) | available: step "Install the web client's library", `npm error code EIDLETIMEOUT`, "Idle timeout reached for host `registry.npmjs.org:443`", exit 1 | **rerun package and its dependents** | FAIL |
| #508 | 2a5cdcd9 | 96598d62 | 47080009004 | 1 | windows-start | 144175343931 | windows-latest (label only) | skipped | none | no log (skipped: needs package) | reruns with package | NOT RUN |
| #508 | 2a5cdcd9 | 96598d62 | 47080009004 | 1 | linux-start | 144175344454 | none (matrix never expanded) | skipped | none | no log (skipped) | reruns with package | NOT RUN |
| #508 | 2a5cdcd9 | 96598d62 | 47080009004 | 1 | macos-package | 144175344870 | macos-15 (label only) | skipped | none | no log (skipped) | reruns with package | NOT RUN |
| #508 | 2a5cdcd9 | 96598d62 | 47080009004 | 1 | macos-start | 144175345304 | none | skipped | none | no log (skipped) | reruns with package | NOT RUN |
| #508 | 2a5cdcd9 | 96598d62 | 47080009004 | 1 | release | 144175344845 | ubuntu-latest (label only) | skipped | none | no log (skipped by design, see below) | none (PR event never releases) | NOT RUN (expected) |
| #509 | d731cf66 | 67f53c33 | 47077418916 | 1 | postgres (ubuntu-22.04, linux-x64) | 144152175442 | ubuntu-22.04 / 1000049919 | success 09:34:49 to 09:37:17 | 15705105767 postgres-linux-x64 / sha256:0f7c1854…69d6 / 2026-12-04 09:37:13 | available | none | PASS |
| #509 | d731cf66 | 67f53c33 | 47077418916 | 1 | postgres (ubuntu-22.04-arm, linux-arm64) | 144152175469 | ubuntu-22.04-arm / 1000049934 | success 09:35:40 to 09:37:44 | 15704662016 postgres-linux-arm64 / sha256:4c5e10dc…1564 / 2026-12-04 09:37:38 | available | none | PASS |
| #509 | d731cf66 | 67f53c33 | 47077418916 | 1 | postgres (macos-15-intel, osx-x64) | 144152175594 | macos-15-intel / 1000049933 | success 09:34:51 to 09:41:48 | 15705586359 postgres-osx-x64 / sha256:602be26a…670f / 2026-12-04 09:41:39 | available | none | PASS |
| #509 | d731cf66 | 67f53c33 | 47077418916 | 1 | postgres (macos-15, osx-arm64) | 144152174965 | macos-15 / 1000049921 | success 09:34:50 to 09:37:46 | 15705006121 postgres-osx-arm64 / sha256:135c726a…d281 / 2026-12-04 09:37:37; **15704494380 macos-launcher / sha256:69182f5d…fbe / 2026-12-04 09:37:41** | available | none | PASS |
| #509 | d731cf66 | 67f53c33 | 47077418916 | 1 | package | 144156181723 | ubuntu-latest / 1000049935 | success 09:41:50 to 09:59:47 | 15706875813 HNMO (1,728,878,896 B) / sha256:18a45c04a5c04003eb6846f10fc19416d9809101d3ea539c41cf039950c4b380 / 2026-12-17 09:58:44 | available | none | PASS |
| #509 | d731cf66 | 67f53c33 | 47077418916 | 1 | windows-start | 144166627837 | windows-latest / 1000049954 | success 09:59:51 to 10:02:06 | downloaded HNMO 15706875813, digest matched | available | none | PASS |
| #509 | d731cf66 | 67f53c33 | 47077418916 | 1 | linux-start (ubuntu-22.04-arm) | 144166627907 | ubuntu-22.04-arm / 1000049956 | success 10:01:06 to 10:06:52 | none | available | none | PASS |
| #509 | d731cf66 | 67f53c33 | 47077418916 | 1 | linux-start (ubuntu-22.04) | 144166627920 | ubuntu-22.04 / 1000049960 | success 10:04:35 to 10:14:22 | none | available | none | PASS |
| #509 | d731cf66 | 67f53c33 | 47077418916 | 1 | macos-package | 144166627873 | macos-15 label; runner_id 0, no runner name | **cancelled** 09:59:47 to 10:19:07 | none (HNMO-macos not produced) | **no log**: logs endpoint returns BlobNotFound, steps = [] (never ran) | **rerun macos-package (and its dependent macos-start)** | BLOCKED |
| #509 | d731cf66 | 67f53c33 | 47077418916 | 1 | macos-start | 144177971284 | none | skipped 10:19:07 | none | no log (skipped: needs macos-package) | reruns with macos-package | NOT RUN |
| #509 | d731cf66 | 67f53c33 | 47077418916 | 1 | release | 144177971912 | ubuntu-latest (label only) | skipped | none | no log (skipped by design) | none | NOT RUN (expected) |

## Workflow facts at each head

Blob SHAs of `.github/workflows/hnmo-package.yml`: 0f7d7ce9… at 2a5cdcd9 and d2eae27c… at d731cf66. They differ only in the windows-start readiness script. The structure below is the same at both heads.

- Triggers: `pull_request` with a path filter, `push` to main, and `workflow_dispatch`.
- `concurrency: group: hnmo-package-${{ github.ref }}`, `cancel-in-progress: true`. For a PR the ref is `refs/pull/N/merge`, so each PR has its own group.
- Dependency graph: `postgres` (4-way matrix) → `package` → {`windows-start`, `linux-start`, `macos-package`}; `macos-package` → `macos-start`; `release` needs [package, macos-package, windows-start, linux-start, macos-start].
- `release` condition: `github.event_name == 'push' && github.ref == 'refs/heads/main'`. It is always skipped on a PR.
- Timeouts: `macos-package` timeout-minutes 20 (lines 277 and 161 in the two files); windows-start 30; linux-start 20; macos-start 20; `package` none (default 360).
- Artifact flow:
  - `postgres` uploads `postgres-<rid>` ×4 and `macos-launcher` (osx-arm64 only), all with **retention-days 1**.
  - `package` downloads `pattern: postgres-*` and uploads `HNMO` (HNMO.zip + HNMO-linux.deb, retention 14).
  - `windows-start` and `linux-start` download `HNMO`.
  - `macos-package` downloads `HNMO` **and `macos-launcher`**, and uploads `HNMO-macos` (retention 14).
  - `macos-start` downloads `HNMO-macos`.
  - `release` downloads `HNMO` and `HNMO-macos`.
- npm in `package`: `actions/setup-node@v4` with `node-version: '22'` and **no `cache:` input**. In the #508 log, Node 22.23.5 came from the runner tool cache. Then `npm ci --prefix client/web`. `client/web/package-lock.json` exists at both heads, with the same blob `b2987c4f859bcd555ec3cb22579dd7f5a1357096` (41,044 B). There is no root package-lock.json.

## #509 macos-package cancellation: what explains it

**Proven:**
- The job never got a runner: `runner_id` 0, empty runner name, `steps: []`, and no log blob.
- The check-run annotations on job 144166627873 say:
  - failure: "The job was not acquired by Runner of type hosted even after multiple attempts"
  - notice: "Due to capacity constraints, jobs targeting macOS arm64 runners may experience longer queue times."
- So the cause is a GitHub-hosted macos-15 (arm64) runner acquisition failure after about 19m20s in queue.

**Ruled out:**
- Concurrency cancel. No other run on antigravity/desktop-client was created after 09:34:46. The only HNMO package run on d731cf66 is 47077418916, and the #508 run uses a different group (`refs/pull/508/merge`).
- timeout-minutes. The 20-minute limit counts from when a runner starts the job. This job never started, and the cancel came at 19m20s, not 20m.

**Unknown:** why GitHub's hosted pool could not provide the runner. This is internal to GitHub (the capacity notice is the only hint). It is not related to the PR content.

## #508 package failure

**Proven:** npm `EIDLETIMEOUT` reaching registry.npmjs.org:443 during `npm ci`. That step took about 6 min (10:08:26 to 10:14:36).

**Unknown:** whether it was a registry or network blip on the runner. The npm debug log stayed on the runner. The same lockfile installed fine in #509's `package` job 25 min earlier, which points to a transient network issue rather than the lockfile.

## Minimal rerun scope and deadlines

A rerun job can download artifacts the earlier attempt uploaded, as long as they have not expired. The retention-1-day artifacts set the deadlines. The downstream jobs (not just the rerun job) must download them before they expire. Allow for macOS queue time.

- **#508**: rerun `package` (144171450791). That also reruns its dependents windows-start, linux-start, macos-package and macos-start; release stays skipped. `package` needs all four postgres-* artifacts, and macos-package needs `macos-launcher`.
  - **Deadline:** `package` must reach its download step before **2026-12-04 09:52:24 UTC** (postgres-linux-arm64), and macos-package must download macos-launcher before **2026-12-04 10:07:52 UTC**. Starting the rerun several hours before that is safe.
  - **After the deadline:** rerun the whole run (`gh run rerun 47080009004 -R nguyentuanphu/HNMO`). That rebuilds postgres too.
- **#509**: rerun `macos-package` (144166627873). That also reruns macos-start. It needs `HNMO` (expires 2026-12-17) and **`macos-launcher` (expires 2026-12-04 09:37:41 UTC)**.
  - **Deadline:** macos-package must download it before then.
  - **After the deadline:** a single-job rerun will fail at the download, so rerun the whole run instead.
  - `--failed` would pick the same scope (failed + cancelled jobs and their dependents) while the artifacts are still valid.
- Any new push to either branch starts a new run in the same concurrency group, which cancels a rerun in progress. Do the reruns only while the heads stay at 2a5cdcd9 and d731cf66.

## Owner commands (owner runs these; not run by QA)

```sh
# #508: package plus dependents (before 2026-12-04 09:52 UTC)
gh run rerun 47080009004 -R nguyentuanphu/HNMO --job 144171450791

# #509: macos-package plus macos-start (before 2026-12-04 09:37 UTC)
gh run rerun 47077418916 -R nguyentuanphu/HNMO --job 144166627873

# Fallback after the retention-1 artifacts expire: full rerun
gh run rerun 47080009004 -R nguyentuanphu/HNMO
gh run rerun 47077418916 -R nguyentuanphu/HNMO
```

**UI steps:**
1. Open https://github.com/nguyentuanphu/HNMO/actions/runs/47080009004 (or …/47077418916).
2. Click the failed job (`package` or `macos-package`).
3. Use the re-run icon on that job, choose "Re-run job", and confirm.
4. For a full run, use "Re-run all jobs".

**Read-only verification afterwards:**

```sh
gh run view 47080009004 -R nguyentuanphu/HNMO --json attempt,status,conclusion,headSha,jobs
gh run view 47077418916 -R nguyentuanphu/HNMO --json attempt,status,conclusion,headSha,jobs
gh api "repos/nguyentuanphu/HNMO/actions/runs/47080009004/attempts/2/jobs" --jq '.jobs[]|[.id,.name,.conclusion,.runner_name]|@tsv'
gh api "repos/nguyentuanphu/HNMO/actions/runs/47077418916/attempts/2/jobs" --jq '.jobs[]|[.id,.name,.conclusion,.runner_name]|@tsv'
gh api repos/nguyentuanphu/HNMO/actions/runs/47080009004/artifacts --jq '.artifacts[]|[.id,.name,.expired,.expires_at,.digest]|@tsv'   # expect HNMO and HNMO-macos
gh api repos/nguyentuanphu/HNMO/actions/runs/47077418916/artifacts --jq '.artifacts[]|[.id,.name,.expired,.expires_at,.digest]|@tsv'   # expect HNMO-macos
gh pr view 508 -R nguyentuanphu/HNMO --json headRefOid ; gh pr view 509 -R nguyentuanphu/HNMO --json headRefOid   # heads unchanged
```

A run passes when attempt 2 has `package`, windows-start, both linux-start legs, macos-package and macos-start all `success` (release `skipped`), and `HNMO-macos` exists.

## npm recommendation

Do a targeted rerun first. Patch the workflow only if `EIDLETIMEOUT` (or another registry timeout) happens again. A possible patch, not written to the repo: `cache: npm` plus `cache-dependency-path: client/web/package-lock.json` on setup-node, and/or npm `fetch-retries` and `fetch-timeout` settings.

## Web game tests (status only, not analysed)

- **#509, run 47077418867** (d731cf66, attempt 1): **in_progress**. 9 e2e shards succeeded, e2e (7) and e2e (10) **failed**, e2e (9) still running.
- **#508, run 47080008923** (2a5cdcd9, attempt 1): **in_progress**. 9 shards succeeded, none failed yet; e2e (4), (7) and (9) still running.

These are separate from packaging. #508 and #509 stay **NO-GO**, and **i130 stays on HOLD** until both packaging runs and the remaining gates are green.
